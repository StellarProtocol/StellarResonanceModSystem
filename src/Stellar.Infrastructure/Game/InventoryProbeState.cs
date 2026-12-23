using System.Collections.Generic;
using System.Threading;

namespace Stellar.Infrastructure.Game;

/// <summary>
/// Holds the small set of mutable fields that the two
/// <see cref="PandaInventoryProbe"/> concerns — the reflection pull-reader and
/// the WorldNtf stub-capture decoder — share across threads. Introduced as the
/// first step of the C-14 split so the bidirectional coupling lives behind one
/// owner with an explicit, preserved thread-visibility contract; both concerns
/// will later receive the SAME instance.
///
/// <para><b>Thread model (preserved verbatim from the in-place fields):</b>
/// the stub-capture writes run on the network receive thread; the pull-read /
/// 1Hz-refresh reads run on the game thread. The two reference-typed fields are
/// <c>volatile</c> and published immutable-after-write (copy-on-write for the
/// equipped snapshot), so the swaps are lock-free. <see cref="CaptureHookActive"/>
/// is a set-once-to-true latch and is intentionally NOT volatile — it matches
/// the original field exactly (a stale <c>false</c> read merely defers the
/// capture-only fast path by one poll, which is benign).</para>
/// </summary>
internal sealed class InventoryProbeState
{
    // The maintained equipped set (slot → module uuid). Reseeded from a full
    // method-21 sync and mutated copy-on-write by method-22 dirty deltas.
    // Written on the network receive thread, read on the game thread at 1Hz;
    // the volatile reference + immutable-after-publish dict make the swap
    // lock-free. Null until the first full sync seeds it.
    private volatile IReadOnlyDictionary<int, long>? _equippedSnapshot;

    // The live CharSerialize, latched by the OnCallStub postfix. Written on the
    // network receive thread, read on the game thread — reference assignment is
    // atomic, no lock needed.
    private volatile object? _capturedCharSerialize;

    // True once the capture postfix is installed on WorldNtfStub.OnCallStub.
    // Set-once-to-true; matches the original non-volatile field exactly.
    private bool _captureHookActive;

    // Monotonic counter bumped on every write that publishes NEW inventory data — a new latched
    // CharSerialize (method-21 full sync: covers modules + resonance) or a republished equipped
    // snapshot (method-21 reseed / method-22 dirty delta: covers equipped). Bumped on the network
    // receive thread, read on the game thread. Lets the probe skip rebuilding an identical snapshot
    // on every 1Hz poll: that rebuild is the framework's dominant steady-state allocation and,
    // re-run unchanged, is the GC fuel behind the periodic in-dungeon frame hitch.
    private long _generation;

    /// <summary>Monotonic version of the latched inventory data; changes only when a sync lands.</summary>
    public long Generation => Volatile.Read(ref _generation);

    /// <summary>
    /// The maintained equipped set (slot → uuid), or <c>null</c> before the
    /// first full sync seeds it. Volatile read — see the type-level thread model.
    /// </summary>
    public IReadOnlyDictionary<int, long>? EquippedSnapshot => _equippedSnapshot;

    /// <summary>
    /// Publishes a new equipped snapshot copy-on-write (whole-dictionary
    /// replace, never an in-place mutation of the previously published dict).
    /// The caller is responsible for building <paramref name="next"/> as an
    /// immutable-after-publish dictionary, exactly as the original
    /// <c>ApplyModSlotDelta</c> / <c>ReseedEquippedFromSync</c> code did.
    /// </summary>
    public void PublishEquippedSnapshot(IReadOnlyDictionary<int, long>? next)
    {
        _equippedSnapshot = next;
        Interlocked.Increment(ref _generation);
    }

    /// <summary>
    /// The latched CharSerialize captured from the WorldNtf method-21 full sync,
    /// or <c>null</c> before any capture. Volatile read.
    /// </summary>
    public object? CapturedCharSerialize
    {
        get => _capturedCharSerialize;
        set { _capturedCharSerialize = value; Interlocked.Increment(ref _generation); }
    }

    /// <summary>
    /// True once the capture postfix is installed. Set-once-to-true latch.
    /// </summary>
    public bool CaptureHookActive
    {
        get => _captureHookActive;
        set => _captureHookActive = value;
    }

    /// <summary>Bumps <see cref="Generation"/> without publishing new captured data. Used by the
    /// main-thread live module read (<see cref="PandaLiveModuleReader"/>) when the module set it SERVES
    /// changed — the captured CharSerialize is login-stale, so a mid-session change never bumps it.</summary>
    public void BumpGeneration() => Interlocked.Increment(ref _generation);

    // ── Live-module signals (network thread → main thread) ──
    // Set on the network receive thread (flag write only — never a game/Lua read there), consumed on
    // the game thread by the 1 Hz module poll. Ints + Interlocked.Exchange so a set that lands between
    // the consumer's read and its clear is never lost. Items-dirty starts SET so the first resolved
    // poll checks the live Lua mirror without waiting for a delta.
    private int _moduleItemsDirty = 1;
    private int _moduleFullSync;

    /// <summary>A method-22 delta touched <c>CharSerialize.itemPackage</c> (field 7), so the module
    /// package MAY have changed. Network thread; O(1).</summary>
    public void SignalModuleItemsMaybeChanged() => Interlocked.Exchange(ref _moduleItemsDirty, 1);

    /// <summary>A method-21 full sync landed: the game rebuilds its Lua containers (new package
    /// objects), so any live module list read before it belongs to the previous sync. Network thread.</summary>
    public void SignalModuleFullSync()
    {
        Interlocked.Exchange(ref _moduleFullSync, 1);
        Interlocked.Exchange(ref _moduleItemsDirty, 1);
    }

    /// <summary>Consumes the items-dirty signal (game thread). True once per signal.</summary>
    public bool ConsumeModuleItemsDirty() => Interlocked.Exchange(ref _moduleItemsDirty, 0) != 0;

    /// <summary>Consumes the full-sync signal (game thread). True once per signal.</summary>
    public bool ConsumeModuleFullSync() => Interlocked.Exchange(ref _moduleFullSync, 0) != 0;
}
