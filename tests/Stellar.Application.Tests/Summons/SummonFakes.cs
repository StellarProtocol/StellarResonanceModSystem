using System.Collections.Generic;
using Stellar.Abstractions.Domain;
using Stellar.Application.Abstractions;
using Stellar.Application.Services;

namespace Stellar.Application.Tests.Summons;

/// <summary>A scripted build: Pending until the test sets <see cref="Next"/>.</summary>
internal sealed class FakeBuild : ISummonBuild
{
    public SummonBuildStatus Next = SummonBuildStatus.Pending;
    public int Recycled, Reasserts, Idles;
    public readonly object TheModel = new();

    public SummonBuildStatus Poll() => Next;
    public string Name => "Qeno";
    public string? FailReason => Next == SummonBuildStatus.Failed ? "scripted" : null;
    public int Gender => 2;
    public object? Model => Next == SummonBuildStatus.Ready && Recycled == 0 ? TheModel : null;
    public void Reassert() => Reasserts++;
    public bool PlayIdle() { Idles++; return true; }
    public void MoveTo(Position3D at, float yaw) { }
    public object? PortraitTex;
    public object? Portrait(out UvRect uv) { uv = new UvRect(0f, 0f, 1f, 1f); return PortraitTex; }
    public void Recycle() => Recycled++;
}

internal sealed class FakeSearchJob : ISummonSearchJob
{
    public SummonSearchState Answer = SummonSearchState.Searching;
    public float Cd;
    public IReadOnlyList<SummonMatch> Matches { get; set; } = new List<SummonMatch>();
    public float Cooldown => Cd;
    public SummonSearchState Poll() => Answer;
    public object? Portrait(int index, out UvRect uv) { uv = new UvRect(0f, 0f, 1f, 1f); return null; }
}

internal sealed class FakeSummonBackend : ISummonBackend
{
    public bool IsReady = true;
    public bool Refuse;
    public readonly List<FakeBuild> Builds = new();
    public readonly List<SummonPlace> Places = new();
    public readonly List<FakeSearchJob> Searches = new();

    public bool Ready => IsReady;

    public ISummonSearchJob? StartSearch(string text)
    {
        var j = new FakeSearchJob();
        Searches.Add(j);
        return j;
    }

    public ISummonBuild? StartBuild(long charId, SummonPlace place)
    {
        Places.Add(place);
        if (Refuse) return null;
        var b = new FakeBuild();
        Builds.Add(b);
        return b;
    }
}

internal sealed class SummonRig
{
    public readonly FakeSummonBackend Backend = new();
    public readonly List<string> Warnings = new();
    public readonly List<long> PosingReleased = new();
    public readonly SummonService Svc;
    public bool Available = true;
    public long NowMs = 1_000;

    public SummonRig()
    {
        Svc = new SummonService(Backend, () => Available, Warnings.Add, () => NowMs);
        Svc.Releasing += PosingReleased.Add;
    }

    /// <summary>Makes every pending build land and ticks once.</summary>
    public void Land()
    {
        foreach (var b in Backend.Builds) if (b.Next == SummonBuildStatus.Pending) b.Next = SummonBuildStatus.Ready;
        Svc.Tick();
    }
}
