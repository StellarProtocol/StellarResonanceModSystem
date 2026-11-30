using System.Reflection;
using Il2CppInterop.Runtime.InteropTypes;
using Stellar.Infrastructure.Hooks;
namespace Stellar.Infrastructure.Game;

/// <summary>The HarmonyX prefixes of the freeze's game-UI clock (<see cref="GameUiClock"/>). Both take NO game argument —
/// only <c>__instance</c> or nothing — so they fit every overload of the patched names unchanged (no by-position argument
/// that a game patch could shift) and box nothing: outside a freeze a call costs one field check.
/// <list type="bullet">
/// <item><see cref="TweenPlayed"/> on <c>Panda.ZUi.ZDoTweenProviderContainer</c> <c>Restart</c> / <c>Play</c> /
/// <c>PlayForward</c> / <c>PlayBackwards</c> / <c>CoroPlay</c>: marks a playing-tween sweep for the next paused frame (the
/// tweens it starts are swept there, after the call — so a prefix serves as well as a postfix, and N plays in one frame
/// cost one sweep).</item>
/// <item><see cref="UiAnimPlaying"/> on <c>Panda.ZUi.ZUIAnim</c> <c>PlayOnce</c> / <c>PlayLoop</c> / <c>PlayByTime</c> /
/// <c>CoroPlayOnce</c>: switches that component's own Animator to unscaled time before it plays.</item>
/// </list>
/// <para><b>Static state — the HarmonyX exception</b> (as <see cref="TimeScalePatch"/>): a patch method is called
/// statically, so the clock is reached through this one field, written once at install on the main thread.</para></summary>
internal static class UiClockPatch
{
    private static GameUiClock? s_clock;

    internal static MethodInfo TweenPrefix =>
        typeof(UiClockPatch).GetMethod(nameof(TweenPlayed), BindingFlags.Static | BindingFlags.NonPublic)!;

    internal static MethodInfo AnimPrefix =>
        typeof(UiClockPatch).GetMethod(nameof(UiAnimPlaying), BindingFlags.Static | BindingFlags.NonPublic)!;

    internal static void Bind(GameUiClock clock) => s_clock = clock;

    // Void prefixes: the game's call always runs. Each never throws into the native caller.
    private static void TweenPlayed()
    {
        try { s_clock?.OnTweenPlayed(); }
        catch { /* trust boundary */ }
    }

    private static void UiAnimPlaying(Il2CppObjectBase __instance)
    {
        try { s_clock?.OnUiAnimPlaying(__instance); }
        catch { /* trust boundary: an animator we could not switch just plays on scaled time */ }
    }

    /// <summary>Prefixes every instance overload named in <paramref name="names"/> on <paramref name="type"/> (the hooker
    /// refuses any signature the IL2CPP trampoline mis-marshals). Returns how many are live.</summary>
    internal static int PatchAll(HarmonyGameMethodHooker hooker, System.Type type, string[] names, MethodInfo prefix)
    {
        var live = 0;
        foreach (var m in type.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly))
        {
            if (m.ReturnType != typeof(void) || System.Array.IndexOf(names, m.Name) < 0) continue;
            if (hooker.PrefixWith(m, prefix)) live++;
        }
        return live;
    }
}
