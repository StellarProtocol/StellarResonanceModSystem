using System.Collections.Generic;
namespace Stellar.Infrastructure.Game;

/// <summary>The book of the scene freeze's GAME-UI clock (<see cref="GameUiClock"/>): while the freeze holds
/// <c>Time.timeScale = 0</c>, the game's own UI animations — <c>Panda.ZUi</c> DOTween tweens and <c>ZUIAnim</c> Animators —
/// are switched to real time so its windows (Camera Mode's side drawers, every Open/Close tween) finish instead of stalling
/// halfway; the world stays frozen. This book says WHAT to switch and keeps what to put back; the adapter does the IL2CPP
/// reads and writes. Pure (unit-tested: <c>UiClockLedgerTests</c>); main thread.
/// <para><b>Animators</b>: one switched to <see cref="UnscaledMode"/> is recorded once with the mode it had, so the restore
/// puts back the game's own value even when the game played it again (and the prefix saw it already unscaled).</para>
/// <para><b>Tweens</b>: one found on scaled time is flipped to independent (unscaled) and recorded once (by its native
/// pointer) with its target, so the restore can tell the same tween from a recycled one (DOTween pools tween objects: a
/// pooled tween handed to a new owner gets a new target and its own update settings, which must not be overwritten). The
/// adapter keeps the GC pin of each recorded tween in the same order (<see cref="TweenNote.New"/>).</para>
/// <para><b>Polls</b>: while paused, the playing tweens are swept on the first paused frame, then every
/// <see cref="PollEvery"/> paused frames, and on the frame after a game UI play (<see cref="RequestSweep"/>) — so a tween
/// the game starts by any path is found within a few frames, not only after a patched entry point.</para>
/// <para>At most <see cref="Cap"/> of each are recorded per freeze; past that nothing more is switched (a switch the book
/// cannot put back is never made).</para></summary>
internal sealed class UiClockLedger<T> where T : class
{
    /// <summary><c>UnityEngine.AnimatorUpdateMode.UnscaledTime</c>.</summary>
    internal const int UnscaledMode = 2;

    /// <summary>Records kept per kind per freeze.</summary>
    internal const int Cap = 512;

    /// <summary>Paused frames between two polls of the playing tweens.</summary>
    internal const int PollEvery = 5;

    private readonly List<(T Handle, int Original)> _animators = new(32);
    private readonly HashSet<nint> _animatorKeys = new();
    private readonly List<(nint Key, nint Target)> _tweens = new(64);
    private readonly HashSet<nint> _tweenKeys = new();
    private bool _sweepWanted;
    private int _framesToPoll;

    /// <summary>True between <see cref="Begin"/> and <see cref="End"/> (the clock pause holds).</summary>
    public bool Active { get; private set; }

    /// <summary>Animators switched this freeze (distinct).</summary>
    public int AnimatorsSwitched => _animators.Count;

    /// <summary>Tweens switched this freeze (distinct).</summary>
    public int TweensSwitched => _tweens.Count;

    /// <summary>Playing-tween polls run this freeze.</summary>
    public int Sweeps { get; private set; }

    /// <summary>Switches refused because <see cref="Cap"/> was reached.</summary>
    public int Overflow { get; private set; }

    /// <summary>The switched animators with the update mode each had (the restore list).</summary>
    public IReadOnlyList<(T Handle, int Original)> Animators => _animators;

    /// <summary>The switched tweens (native pointer) with the target each had when switched (the restore list).</summary>
    public IReadOnlyList<(nint Key, nint Target)> Tweens => _tweens;

    /// <summary>The pause started: a fresh book, and the first paused frame sweeps the tweens already playing.</summary>
    public void Begin()
    {
        Clear();
        Active = true;
        _sweepWanted = true;
    }

    /// <summary>The pause ended: nothing more is switched. The caller restores from <see cref="Animators"/> /
    /// <see cref="Tweens"/>; the next <see cref="Begin"/> clears them.</summary>
    public void End()
    {
        Active = false;
        _sweepWanted = false;
    }

    /// <summary>A game UI tween container just played (the patch): poll on the next paused frame. O(1).</summary>
    public void RequestSweep()
    {
        if (Active) _sweepWanted = true;
    }

    /// <summary>The paused frame's question (asked once per paused frame): true when a poll is due — the first paused
    /// frame, every <see cref="PollEvery"/>-th one after, and the frame after a request (coalesced).</summary>
    public bool TakeSweep()
    {
        if (!Active) return false;
        if (!_sweepWanted && --_framesToPoll > 0) return false;
        _sweepWanted = false;
        _framesToPoll = PollEvery;
        Sweeps++;
        return true;
    }

    /// <summary>A <c>ZUIAnim</c>'s Animator (<paramref name="key"/> = its native pointer) is about to play while in
    /// <paramref name="mode"/>: true = switch it to <see cref="UnscaledMode"/>. Already unscaled → false. The first switch of
    /// an Animator records its mode; a later one (the game put it back) switches again without re-recording.</summary>
    public bool NoteAnimator(T handle, nint key, int mode)
    {
        if (!Active || key == 0 || mode == UnscaledMode) return false;
        if (_animatorKeys.Contains(key)) return true;
        if (_animators.Count >= Cap) { Overflow++; return false; }
        _animatorKeys.Add(key);
        _animators.Add((handle, mode));
        return true;
    }

    /// <summary>A playing UI tween (<paramref name="key"/> = its native pointer, <paramref name="target"/> = its target's, 0
    /// when it has none) is on scaled time: <see cref="TweenNote.Refused"/> = leave it; <see cref="TweenNote.Again"/> = flip
    /// it (already recorded); <see cref="TweenNote.New"/> = flip it — recorded now, the caller pins it.</summary>
    public TweenNote NoteTween(nint key, nint target)
    {
        if (!Active || key == 0) return TweenNote.Refused;
        if (_tweenKeys.Contains(key)) return TweenNote.Again;
        if (_tweens.Count >= Cap) { Overflow++; return TweenNote.Refused; }
        _tweenKeys.Add(key);
        _tweens.Add((key, target));
        return TweenNote.New;
    }

    /// <summary>The restore of one recorded Animator, now in <paramref name="current"/>: put its mode back only while it is
    /// still the unscaled mode the freeze gave it (a mode the game set since is the game's).</summary>
    internal static bool RestoresAnimator(int current) => current == UnscaledMode;

    /// <summary>The restore of one recorded tween: only while it is still independent AND still has the target it had when
    /// switched (<paramref name="recorded"/>; 0 = none, the game's own provider tweens) — a recycled tween serving a new
    /// owner keeps its own settings (a despawn resets the flag, so a recycled target-less tween reads as not independent).</summary>
    internal static bool RestoresTween(bool independent, nint target, nint recorded) =>
        independent && target == recorded;

    private void Clear()
    {
        _sweepWanted = false;
        _framesToPoll = 0;
        _animators.Clear();
        _animatorKeys.Clear();
        _tweens.Clear();
        _tweenKeys.Clear();
        Sweeps = Overflow = 0;
    }
}

/// <summary>The ledger's answer for one tween (<see cref="UiClockLedger{T}.NoteTween"/>).</summary>
internal enum TweenNote
{
    Refused,
    Again,
    New,
}
