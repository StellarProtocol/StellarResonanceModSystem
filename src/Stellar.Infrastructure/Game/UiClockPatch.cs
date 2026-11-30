using System.Reflection;
using Il2CppInterop.Runtime.InteropTypes;
using Stellar.Infrastructure.Hooks;
namespace Stellar.Infrastructure.Game;

/// <summary>The HarmonyX patches of the freeze's game-UI clock (<see cref="GameUiClock"/>). None takes a game argument —
/// only <c>__instance</c> or nothing — so each fits every overload of its name unchanged (no by-position argument that a
/// game patch could shift) and boxes nothing: outside a freeze a call costs a counter and one field check.
/// <list type="bullet">
/// <item>On <c>Panda.ZUi.ZDoTweenProviderContainer</c> <c>Restart</c> / <c>Play</c> / <c>PlayForward</c> /
/// <c>PlayBackwards</c> / <c>CoroPlay</c>: a PREFIX (one per name, so the diagnostics can count each) that snapshots the
/// tween table, and the shared <see cref="ContainerPlayed"/> POSTFIX that switches what the play changed
/// (<see cref="UiTweenScan.Diff"/>). These are what the game's Lua reaches: the tolua wrappers
/// (<c>Panda_ZUi_ZDoTweenProviderContainerWrap.Restart(IntPtr L)</c> …) CALL the real methods — release_4.7 machine
/// code, not inlined — so a detour on the real method sees every Lua play.</item>
/// <item>On <c>Panda.ZUi.ZUIAnim</c> <c>PlayOnce</c> / <c>PlayLoop</c> / <c>PlayByTime</c> / <c>CoroPlayOnce</c>: a prefix
/// that switches that component's own Animator to unscaled time before it plays (wrappers call these directly too).</item>
/// </list>
/// <para><b>Static state — the HarmonyX exception</b> (as <see cref="TimeScalePatch"/>): a patch method is called
/// statically, so the clock is reached through this one field, written once at install on the main thread.</para></summary>
internal static class UiClockPatch
{
    private static GameUiClock? s_clock;

    /// <summary>Calls per patched name (index: <see cref="GameUiClock.ContainerMethods"/>, then
    /// <see cref="GameUiClock.UiAnimMethods"/>); read by the diagnostics. Main thread.</summary>
    internal static readonly int[] Hits = new int[GameUiClock.ContainerMethods.Length + GameUiClock.UiAnimMethods.Length];

    internal static void Bind(GameUiClock clock) => s_clock = clock;

    // One prefix per name (same order as GameUiClock.ContainerMethods / UiAnimMethods).
    private static readonly string[] ContainerPrefixes =
        { nameof(EnterRestart), nameof(EnterPlay), nameof(EnterPlayForward), nameof(EnterPlayBackwards), nameof(EnterCoroPlay) };
    private static readonly string[] AnimPrefixes =
        { nameof(AnimPlayOnce), nameof(AnimPlayLoop), nameof(AnimPlayByTime), nameof(AnimCoroPlayOnce) };

    private static void EnterRestart() => Enter(0);
    private static void EnterPlay() => Enter(1);
    private static void EnterPlayForward() => Enter(2);
    private static void EnterPlayBackwards() => Enter(3);
    private static void EnterCoroPlay() => Enter(4);
    private static void AnimPlayOnce(Il2CppObjectBase __instance) => Anim(0, __instance);
    private static void AnimPlayLoop(Il2CppObjectBase __instance) => Anim(1, __instance);
    private static void AnimPlayByTime(Il2CppObjectBase __instance) => Anim(2, __instance);
    private static void AnimCoroPlayOnce(Il2CppObjectBase __instance) => Anim(3, __instance);

    // Void patches: the game's call always runs. Each never throws into the native caller.
    private static void Enter(int i)
    {
        Hits[i]++;
        try { s_clock?.OnContainerEnter(); }
        catch { /* trust boundary */ }
    }

    private static void ContainerPlayed()
    {
        try { s_clock?.OnContainerExit(); }
        catch { /* trust boundary: an unswitched tween just plays on scaled time (the poll still finds UI-target ones) */ }
    }

    private static void Anim(int i, Il2CppObjectBase instance)
    {
        Hits[GameUiClock.ContainerMethods.Length + i]++;
        try { s_clock?.OnUiAnimPlaying(instance); }
        catch { /* trust boundary: an animator we could not switch just plays on scaled time */ }
    }

    /// <summary>Patches every instance overload of the container names (prefix + postfix); returns how many are live.</summary>
    internal static int PatchContainer(HarmonyGameMethodHooker hooker, System.Type type) =>
        PatchAll(hooker, type, GameUiClock.ContainerMethods, ContainerPrefixes, Method(nameof(ContainerPlayed)));

    /// <summary>Patches every instance overload of the <c>ZUIAnim</c> names (prefix); returns how many are live.</summary>
    internal static int PatchUiAnim(HarmonyGameMethodHooker hooker, System.Type type) =>
        PatchAll(hooker, type, GameUiClock.UiAnimMethods, AnimPrefixes, null);

    // The hooker refuses any signature the IL2CPP trampoline mis-marshals.
    private static int PatchAll(HarmonyGameMethodHooker hooker, System.Type type, string[] names, string[] prefixes, MethodInfo? postfix)
    {
        var live = 0;
        foreach (var m in type.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly))
        {
            var i = System.Array.IndexOf(names, m.Name);
            if (m.ReturnType != typeof(void) || i < 0) continue;
            if (hooker.PatchWith(m, Method(prefixes[i]), postfix)) live++;
        }
        return live;
    }

    private static MethodInfo Method(string name) =>
        typeof(UiClockPatch).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic)!;
}
