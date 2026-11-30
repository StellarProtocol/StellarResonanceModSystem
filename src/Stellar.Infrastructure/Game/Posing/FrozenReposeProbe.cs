using System.Globalization;
namespace Stellar.Infrastructure.Game.Posing;

/// <summary>The bounded in-game readout of a frozen re-pose (fw 2.37.0 test round 2): for the <see cref="Ticks"/> framework
/// ticks after a pick made while the scene is frozen, one Info line each with what the model reports (action, moment),
/// its drawn speed, its ECS controller's speed, and whether the freeze's animation gate tracks that controller. It shows
/// whether the request landed and whether the held frame stays put. One probe per posed model; a new pick restarts it.
/// The tick callback is one cached delegate; the lines are built only on those ten ticks. Opt-in: off unless
/// <see cref="EnvVar"/>=1 (read once) — off, no probe is created and nothing is scheduled or logged. Main thread.</summary>
internal sealed class FrozenReposeProbe
{
    internal const int Ticks = 10;
    internal const string EnvVar = "STELLAR_FROZEN_REPOSE_DIAG";

    /// <summary>The readout is on (<see cref="EnvVar"/>=1). Callers check it before touching a probe.</summary>
    internal static readonly bool Enabled = System.Environment.GetEnvironmentVariable(EnvVar) == "1";

    private readonly PoseCalls _c;
    private readonly object _model;
    private readonly string _who;
    private readonly System.Action _tick;
    private int _left, _n, _actionId;

    public FrozenReposeProbe(PoseCalls calls, object model, bool self)
    {
        _c = calls;
        _model = model;
        _who = self ? "self" : "model";
        _tick = Tick;
    }

    public void Start(int actionId, float persistSeconds, bool logPlay = true)
    {
        if (_c.Info is not { } info || _c.NextTick is not { } next) return;
        var running = _left > 0;
        _left = Ticks;
        _n = 0;
        _actionId = actionId;
        if (logPlay) info($"[Posing] frozen re-pose play: {_who} action={actionId} persist={F(persistSeconds)}s {State()}");
        if (!running) next(_tick);
    }

    private void Tick()
    {
        if (_left <= 0 || _c.Info is not { } info) return;
        _left--;
        _n++;
        info($"[Posing] frozen re-pose diag: {_who} tick={_n} asked={_actionId} {State()}");
        if (_left > 0) _c.NextTick?.Invoke(_tick);
    }

    private string State()
    {
        var r = _c.Models.ReadAction(_model);
        var drawn = _c.Models.DrawnSpeed(_model);
        var ctl = _c.Models.ReadController(_model, out var ptr, out var ctlSpeed);
        return $"action={r.ActionId} playing={r.IsPlaying} moment={F(r.Moment)} drawnSpeed={(drawn is float d ? F(d) : "?")} " +
               $"ctlSpeed={(ctl ? F(ctlSpeed) : "?")} gateTracked={AnimGatePatch.Tracks(ptr)} gateDeferred={AnimGatePatch.Deferred}";
    }

    private static string F(float v) => v.ToString("0.00", CultureInfo.InvariantCulture);
}
