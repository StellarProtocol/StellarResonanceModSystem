using System;
using System.Collections.Generic;
using Stellar.Abstractions.Domain;
using Stellar.Application.Abstractions;
namespace Stellar.Application.Services;

/// <summary>One lazily read expression list (<see cref="PosingService.Expressions"/>, <see cref="PosingService.AllExpressions"/>):
/// kept for good once it is not empty. An empty answer or a throw is retried at most once per window, so a panel that
/// polls it never runs the Lua query (or warns) every frame. Main thread.</summary>
internal sealed class ExpressionListRead
{
    private readonly Func<IReadOnlyList<ExpressionInfo>> _read;
    private readonly Action<Exception> _failed;
    private readonly NegativeProbeCache _retry;
    private IReadOnlyList<ExpressionInfo> _list = Array.Empty<ExpressionInfo>();

    /// <param name="read">The Lua-backed query.</param>
    /// <param name="nowMs">Monotonic clock for the retry latch.</param>
    /// <param name="ttlMs">How long an empty answer or a failure stands.</param>
    /// <param name="failed">Called when <paramref name="read"/> threw, once per incident.</param>
    public ExpressionListRead(Func<IReadOnlyList<ExpressionInfo>> read, Func<long> nowMs, long ttlMs, Action<Exception> failed)
    {
        _read = read;
        _failed = failed;
        _retry = new NegativeProbeCache(nowMs, ttlMs);
    }

    public IReadOnlyList<ExpressionInfo> Get()
    {
        if (_list.Count > 0 || _retry.IsSuppressed) return _list;
        try { _list = _read(); }
        catch (Exception ex)
        {
            if (_retry.MarkNegative()) _failed(ex);
            return _list;
        }
        if (_list.Count > 0) _retry.MarkRecovered();
        else _retry.MarkNegative();
        return _list;
    }
}
