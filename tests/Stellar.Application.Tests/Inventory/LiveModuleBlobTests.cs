using System;
using System.Collections.Generic;
using Stellar.Abstractions.Domain.Inventory;
using Stellar.Infrastructure.Game;
using Xunit;

namespace Stellar.Application.Tests.Inventory;

/// <summary>
/// The live module blob parser (the string the Lua walk parks in <c>__StellarModBlob</c>). Pins the
/// format, the "skip a bad row, never the whole blob" rule, and that parts keep the captured reader's
/// semantics (modParts order, value as-is incl. 0, no filtering).
/// </summary>
public sealed class LiveModuleBlobTests
{
    private static ModuleCategory Cat(int configId) => configId == 2 ? ModuleCategory.Assistant : ModuleCategory.Attack;

    [Fact]
    public void Parse_ReadsRows_InPartOrder()
    {
        var status = LiveModuleBlob.Parse(
            "OK\n101,2,4,1110:6,2204:3\n102,1,3,1405:9",
            Cat, out var mods, out var skipped);

        Assert.Equal(LiveModuleBlobStatus.Ok, status);
        Assert.Equal(0, skipped);
        Assert.Equal(2, mods!.Count);

        var a = mods[0];
        Assert.Equal(101L, a.Uuid);
        Assert.Equal(2, a.ConfigId);
        Assert.Equal(4, a.Quality);
        Assert.Equal(ModuleCategory.Assistant, a.Category);
        Assert.Equal(string.Empty, a.Name);
        Assert.Equal(new[] { 1110, 2204 }, new[] { a.Parts[0].AttrId, a.Parts[1].AttrId });
        Assert.Equal(new[] { 6, 3 }, new[] { a.Parts[0].Value, a.Parts[1].Value });
        Assert.Equal(ModuleCategory.Attack, mods[1].Category);
    }

    [Fact]
    public void Parse_EmptyOkBlob_IsAnEmptyList_NotAFailure()
    {
        Assert.Equal(LiveModuleBlobStatus.Ok, LiveModuleBlob.Parse("OK", Cat, out var mods, out _));
        Assert.Empty(mods!);
    }

    [Theory]
    [InlineData(null, (int)LiveModuleBlobStatus.Malformed)]
    [InlineData("", (int)LiveModuleBlobStatus.Malformed)]
    [InlineData("garbage\n1,2,3,4:5", (int)LiveModuleBlobStatus.Malformed)]
    [InlineData("NOPKG", (int)LiveModuleBlobStatus.NoPackage)]
    [InlineData("ERR\tattempt to index a nil value", (int)LiveModuleBlobStatus.LuaError)]
    public void Parse_NonOkHeaders_ReturnNoList(string? blob, int expected)
    {
        Assert.Equal((LiveModuleBlobStatus)expected, LiveModuleBlob.Parse(blob, Cat, out var mods, out _));
        Assert.Null(mods);
    }

    [Fact]
    public void Parse_SkipsMalformedRows_KeepsTheRest()
    {
        var status = LiveModuleBlob.Parse(
            "OK\n" +
            "1,1,1,1110:5\n" +
            "x,1,1,1110:5\n" +       // bad uuid
            "2,1,1\n" +              // no parts → not a module
            "3,1,1,1110\n" +         // part without value
            "4,1,1,1110:abc\n" +     // bad value
            "\n" +                   // blank line ignored, not counted
            "5,1,1,1110:7",
            Cat, out var mods, out var skipped);

        Assert.Equal(LiveModuleBlobStatus.Ok, status);
        Assert.Equal(4, skipped);
        Assert.Equal(new[] { 1L, 5L }, new[] { mods![0].Uuid, mods[1].Uuid });
    }

    [Fact]
    public void Parse_KeepsZeroAndNegativeValues_AsTheCapturedReaderDoes()
    {
        LiveModuleBlob.Parse("OK\n9,1,1,1110:0,1111:-2", Cat, out var mods, out _);
        Assert.Equal(0, mods![0].Parts[0].Value);
        Assert.Equal(-2, mods[0].Parts[1].Value);
    }

    [Fact]
    public void Parse_LargeUuids_AndLuaFloatFormatting()
    {
        LiveModuleBlob.Parse("OK\n9223372036854775807,1,1,1110:12.0\r\n-9223372036854775808,1,1,1110:3",
            Cat, out var mods, out var skipped);

        Assert.Equal(0, skipped);
        Assert.Equal(long.MaxValue, mods![0].Uuid);
        Assert.Equal(12, mods[0].Parts[0].Value);   // "12.0" (float-typed Lua number) parses
        Assert.Equal(long.MinValue, mods[1].Uuid);
    }

    [Theory]
    [InlineData("9223372036854775808")]   // > long.MaxValue
    [InlineData("12.5")]                  // real fraction
    [InlineData("-")]
    [InlineData("1e5")]
    public void TryParseInt64_RejectsUnrepresentable(string s)
    {
        Assert.False(LiveModuleBlob.TryParseInt64(s.AsSpan(), out _));
    }

    [Fact]
    public void SameModules_IsOrderInsensitive_ButSeesValueChanges()
    {
        LiveModuleBlob.Parse("OK\n1,1,1,1110:5\n2,1,1,1111:6", Cat, out var a, out _);
        LiveModuleBlob.Parse("OK\n2,1,1,1111:6\n1,1,1,1110:5", Cat, out var b, out _);
        LiveModuleBlob.Parse("OK\n2,1,1,1111:7\n1,1,1,1110:5", Cat, out var levelled, out _);
        LiveModuleBlob.Parse("OK\n1,1,1,1110:5", Cat, out var fewer, out _);

        Assert.True(LiveModuleBlob.SameModules(a, b));
        Assert.False(LiveModuleBlob.SameModules(a, levelled));
        Assert.False(LiveModuleBlob.SameModules(a, fewer));
        Assert.False(LiveModuleBlob.SameModules(null, a));
        Assert.True(LiveModuleBlob.SameModules(new List<ModuleInfo>(), new List<ModuleInfo>()));
    }
}
