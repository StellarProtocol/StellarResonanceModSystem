using System;
using Il2CppInterop.Runtime;
namespace Stellar.Infrastructure.Game;

/// <summary>Allocation-free reader of DOTween's live tween table for the freeze's game-UI clock (<see cref="GameUiClock"/>):
/// <c>DG.Tweening.Core.TweenManager._activeTweens</c> (a <c>Tween[]</c>, slots 0..<c>_maxActiveLookupId</c>, holes = null)
/// and the few <c>Tween</c> fields the clock reads or writes, at native offsets resolved ONCE at bind through the IL2CPP
/// runtime (never hard-coded: a game patch that moves a field moves the offset with it). Reading native memory directly
/// is the point — <c>DOTween.PlayingTweens(list)</c> + <c>list[i]</c> builds one managed wrapper (a GC handle + finalizer)
/// per tween per poll, which the clock's every-few-frames poll cannot afford (KB Plugin-Performance-Rules §7).
/// <para><b>Call attribution</b> (<see cref="Snapshot"/> / <see cref="Diff"/>): the game's own provider tweens are built
/// by <c>DOTween.To(getter, setter, …)</c> with NO target (release_4.7 <c>ZTweenDataBase&lt;…&gt;.CreateTween</c>), so no
/// target filter can tell them from world tweens. But while the clock is paused NO scaled tween moves, so whatever a
/// <c>ZDoTweenProviderContainer</c> play changes between its prefix and its postfix — a tween newly playing, or
/// restarted / reversed — is a tween that play started: a UI tween, whatever its target.</para>
/// <para>A pointer read here is only safe while DOTween owns the tween (it is in the table, read on this frame) or while
/// the clock holds a GC pin on it (the switched ones, until the restore). Main thread.</para></summary>
internal sealed unsafe class UiTweenScan
{
    private static readonly int Elements = 4 * IntPtr.Size;   // Il2CppArray header: klass, monitor, bounds, max_length

    private readonly IntPtr _activeField, _maxIdField, _timeScaleField;
    private readonly int _independent, _target, _updateType, _backwards, _playing, _position, _loops, _elapsedDelay;
    private nint[] _snapPtr = new nint[256];
    private float[] _snapPos = new float[256], _snapDelay = new float[256];
    private int[] _snapLoops = new int[256];
    private byte[] _snapState = new byte[256];
    private int _snapN;

    /// <summary>The tweens the last <see cref="Diff"/> found changed (first <c>n</c> entries; reused).</summary>
    public nint[] Changed { get; private set; } = new nint[32];

    private UiTweenScan(IntPtr active, IntPtr maxId, IntPtr timeScale, int[] o)
    {
        _activeField = active;
        _maxIdField = maxId;
        _timeScaleField = timeScale;
        (_independent, _target, _updateType, _backwards, _playing, _position, _loops, _elapsedDelay) =
            (o[0], o[1], o[2], o[3], o[4], o[5], o[6], o[7]);
    }

    /// <summary>Field offsets for the diagnostics line (compare with dump.cs: isIndependentUpdate 0x54, target 0x48, …).</summary>
    public string Describe() =>
        $"isIndependentUpdate=0x{_independent:X} target=0x{_target:X} updateType=0x{_updateType:X} isPlaying=0x{_playing:X} " +
        $"position=0x{_position:X}";

    /// <summary>Resolves the table and the offsets; null (with <paramref name="why"/>) when anything is missing.</summary>
    public static UiTweenScan? TryBind(Type tween, Type manager, Type dotween, out string? why)
    {
        why = null;
        var tk = Il2CppClassPointerStore.GetNativeClassPointer(tween);
        var mk = Il2CppClassPointerStore.GetNativeClassPointer(manager);
        var dk = Il2CppClassPointerStore.GetNativeClassPointer(dotween);
        if (tk == IntPtr.Zero || mk == IntPtr.Zero || dk == IntPtr.Zero) { why = "DOTween class pointers not found"; return null; }
        var active = IL2CPP.il2cpp_class_get_field_from_name(mk, "_activeTweens");
        var maxId = IL2CPP.il2cpp_class_get_field_from_name(mk, "_maxActiveLookupId");
        var timeScale = IL2CPP.il2cpp_class_get_field_from_name(dk, "timeScale");
        string[] names = { "isIndependentUpdate", "target", "updateType", "isBackwards", "isPlaying",
                           "<position>k__BackingField", "completedLoops", "elapsedDelay" };
        var o = new int[names.Length];
        for (var i = 0; i < names.Length; i++)
        {
            var f = IL2CPP.il2cpp_class_get_field_from_name(tk, names[i]);
            if (f == IntPtr.Zero) { why = "Tween." + names[i] + " not found"; return null; }
            o[i] = (int)IL2CPP.il2cpp_field_get_offset(f);
        }
        if (active == IntPtr.Zero || maxId == IntPtr.Zero || timeScale == IntPtr.Zero) { why = "TweenManager table not found"; return null; }
        return new UiTweenScan(active, maxId, timeScale, o);
    }

    /// <summary>The live table: its array and how many slots to read (0 when DOTween holds no tween).</summary>
    public int Open(out nint array)
    {
        nint a = 0;
        int max = -1;
        IL2CPP.il2cpp_field_static_get_value(_activeField, &a);
        IL2CPP.il2cpp_field_static_get_value(_maxIdField, &max);
        array = a;
        if (a == 0 || max < 0) return 0;
        return Math.Min(max + 1, (int)IL2CPP.il2cpp_array_length(a));
    }

    public static nint At(nint array, int i) => *(nint*)(array + Elements + i * IntPtr.Size);

    public bool Playing(nint t) => *(byte*)(t + _playing) != 0;
    public bool Independent(nint t) => *(byte*)(t + _independent) != 0;
    public void SetIndependent(nint t, bool on) => *(byte*)(t + _independent) = on ? (byte)1 : (byte)0;   // a bool: no write barrier
    public nint Target(nint t) => *(nint*)(t + _target);
    public int UpdateType(nint t) => *(int*)(t + _updateType);

    /// <summary><c>DOTween.timeScale</c> (the global multiplier on BOTH deltas; diagnostics).</summary>
    public float GlobalTimeScale()
    {
        float v = 0;
        IL2CPP.il2cpp_field_static_get_value(_timeScaleField, &v);
        return v;
    }

    /// <summary>Records every slot's state (a container play is about to run).</summary>
    public void Snapshot()
    {
        var n = Open(out var arr);
        if (n > _snapPtr.Length) Grow(n);
        for (var i = 0; i < n; i++)
        {
            var p = At(arr, i);
            _snapPtr[i] = p;
            if (p == 0) continue;
            _snapPos[i] = *(float*)(p + _position);
            _snapDelay[i] = *(float*)(p + _elapsedDelay);
            _snapLoops[i] = *(int*)(p + _loops);
            _snapState[i] = (byte)((Playing(p) ? 1 : 0) | (*(byte*)(p + _backwards) != 0 ? 2 : 0));
        }
        _snapN = n;
    }

    /// <summary>The playing, not-yet-independent tweens whose state differs from the <see cref="Snapshot"/> (a new slot, a
    /// new tween in a slot, newly playing, restarted, reversed): their count, into <see cref="Changed"/>.</summary>
    public int Diff()
    {
        var n = Open(out var arr);
        var c = 0;
        for (var i = 0; i < n; i++)
        {
            var p = At(arr, i);
            if (p == 0 || !Playing(p) || Independent(p)) continue;
            var same = i < _snapN && _snapPtr[i] == p && (_snapState[i] & 1) != 0
                       && ((_snapState[i] & 2) != 0) == (*(byte*)(p + _backwards) != 0)
                       && _snapPos[i] == *(float*)(p + _position) && _snapDelay[i] == *(float*)(p + _elapsedDelay)
                       && _snapLoops[i] == *(int*)(p + _loops);
            if (same) continue;
            if (c == Changed.Length) Changed = Resized(Changed, c * 2);
            Changed[c++] = p;
        }
        return c;
    }

    private void Grow(int n)
    {
        var size = Math.Max(n, _snapPtr.Length * 2);
        _snapPtr = Resized(_snapPtr, size);
        _snapPos = Resized(_snapPos, size);
        _snapDelay = Resized(_snapDelay, size);
        _snapLoops = Resized(_snapLoops, size);
        _snapState = Resized(_snapState, size);
    }

    private static TItem[] Resized<TItem>(TItem[] a, int size)
    {
        Array.Resize(ref a, size);
        return a;
    }
}
