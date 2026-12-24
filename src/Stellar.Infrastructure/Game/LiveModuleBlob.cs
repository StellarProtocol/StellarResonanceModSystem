using System;
using System.Collections.Generic;
using Stellar.Abstractions.Domain.Inventory;

namespace Stellar.Infrastructure.Game;

/// <summary>Outcome of parsing the live module blob the Lua walk parks in a global.</summary>
internal enum LiveModuleBlobStatus
{
    /// <summary>"OK" header: the module list parsed (possibly empty).</summary>
    Ok,
    /// <summary>"NOPKG": the Lua mirror has no module package (yet) — not a module count of 0.</summary>
    NoPackage,
    /// <summary>"ERR\t…": the walk's pcall failed.</summary>
    LuaError,
    /// <summary>Null, empty, or an unknown header.</summary>
    Malformed,
}

/// <summary>
/// Pure parser for the live module blob (<see cref="PandaLiveModuleReader"/>'s Lua walk output).
/// Format, one row per line after the header:
/// <code>
/// OK
/// uuid,configId,quality,attrId:value,attrId:value,…
/// </code>
/// The parts are emitted in <c>modNewAttr.modParts</c> order with the value looked up in
/// <c>modPartLevel.levels[attrId]</c> (0 when absent) — the SAME pairing and order
/// <c>PandaInventoryPullReader.BuildModulePartsFromLevels</c> produces from the captured proto, so the
/// two sources serve identical <see cref="ModulePart"/> lists. Values are not filtered (a 0 is kept),
/// matching that reader. A row that does not parse, or has no parts (not a module), is skipped —
/// never the whole blob. No string splitting: one forward scan over the text.
/// </summary>
internal static class LiveModuleBlob
{
    internal const string OkHeader = "OK";
    internal const string NoPackageHeader = "NOPKG";
    internal const string ErrorPrefix = "ERR";

    /// <summary>Parses <paramref name="blob"/>. <paramref name="modules"/> is non-null only for
    /// <see cref="LiveModuleBlobStatus.Ok"/>; <paramref name="skippedRows"/> counts rejected rows.</summary>
    internal static LiveModuleBlobStatus Parse(
        string? blob, Func<int, ModuleCategory> categoryOf,
        out List<ModuleInfo>? modules, out int skippedRows)
    {
        modules = null;
        skippedRows = 0;
        if (string.IsNullOrEmpty(blob)) return LiveModuleBlobStatus.Malformed;

        var text = blob.AsSpan();
        var nl = text.IndexOf('\n');
        var header = nl < 0 ? text : text.Slice(0, nl);
        if (header.EndsWith("\r".AsSpan())) header = header.Slice(0, header.Length - 1);

        if (header.SequenceEqual(NoPackageHeader.AsSpan())) return LiveModuleBlobStatus.NoPackage;
        if (header.StartsWith(ErrorPrefix.AsSpan())) return LiveModuleBlobStatus.LuaError;
        if (!header.SequenceEqual(OkHeader.AsSpan())) return LiveModuleBlobStatus.Malformed;

        // Rough capacity: rows average ~45 chars, so this avoids most List regrowth on a big bag.
        var result = new List<ModuleInfo>(Math.Max(4, text.Length / 40));
        var rest = nl < 0 ? ReadOnlySpan<char>.Empty : text.Slice(nl + 1);
        while (!rest.IsEmpty)
        {
            var end = rest.IndexOf('\n');
            var line = end < 0 ? rest : rest.Slice(0, end);
            rest = end < 0 ? ReadOnlySpan<char>.Empty : rest.Slice(end + 1);
            if (!line.IsEmpty && line[line.Length - 1] == '\r') line = line.Slice(0, line.Length - 1);
            if (line.IsEmpty) continue;

            var info = ParseRow(line, categoryOf);
            if (info is null) skippedRows++;
            else result.Add(info);
        }

        modules = result;
        return LiveModuleBlobStatus.Ok;
    }

    // uuid,configId,quality,attr:val,… — null when any field is malformed or there are no parts.
    private static ModuleInfo? ParseRow(ReadOnlySpan<char> line, Func<int, ModuleCategory> categoryOf)
    {
        if (!NextField(ref line, out var f) || !TryParseInt64(f, out var uuid)) return null;
        if (!NextField(ref line, out f) || !TryParseInt64(f, out var configId64)) return null;
        if (!NextField(ref line, out f) || !TryParseInt64(f, out var quality64)) return null;

        var parts = new List<ModulePart>(4);
        while (NextField(ref line, out f))
        {
            var colon = f.IndexOf(':');
            if (colon <= 0) return null;
            if (!TryParseInt64(f.Slice(0, colon), out var attr)) return null;
            if (!TryParseInt64(f.Slice(colon + 1), out var value)) return null;
            parts.Add(new ModulePart(unchecked((int)attr), string.Empty, unchecked((int)value)));
        }
        if (parts.Count == 0) return null;   // same "is this a module?" rule as the captured reader

        var configId = unchecked((int)configId64);
        return new ModuleInfo(uuid, configId, string.Empty, unchecked((int)quality64),
            categoryOf(configId), parts);
    }

    // Pops the next comma-separated field off the front of `line`. False when nothing is left.
    private static bool NextField(ref ReadOnlySpan<char> line, out ReadOnlySpan<char> field)
    {
        if (line.IsEmpty) { field = default; return false; }
        var comma = line.IndexOf(',');
        if (comma < 0) { field = line; line = ReadOnlySpan<char>.Empty; }
        else { field = line.Slice(0, comma); line = line.Slice(comma + 1); }
        return true;
    }

    // Lua's tostring() of an integer is plain decimal; a float-typed number prints "12.0". Accept an
    // optional sign, digits, and a fractional part that is all zeros. Anything else is malformed.
    internal static bool TryParseInt64(ReadOnlySpan<char> s, out long value)
    {
        value = 0;
        if (s.IsEmpty) return false;
        var i = 0;
        var negative = false;
        if (s[0] == '-') { negative = true; i = 1; }
        if (i >= s.Length) return false;

        ulong acc = 0;
        var digits = 0;
        for (; i < s.Length; i++)
        {
            var c = s[i];
            if (c == '.') break;
            if (c < '0' || c > '9') return false;
            if (acc > (ulong.MaxValue - 9) / 10) return false;   // overflow guard
            acc = acc * 10 + (ulong)(c - '0');
            digits++;
        }
        if (digits == 0) return false;
        if (i < s.Length)
        {
            for (i++; i < s.Length; i++) if (s[i] != '0') return false;
        }

        if (negative)
        {
            if (acc > 9223372036854775808UL) return false;
            value = acc == 9223372036854775808UL ? long.MinValue : -(long)acc;
        }
        else
        {
            if (acc > long.MaxValue) return false;
            value = (long)acc;
        }
        return true;
    }

    /// <summary>Order-insensitive structural equality over everything the reader serves (uuid,
    /// configId, quality, category, part ids + values in order). Used so a walk that found nothing
    /// new does NOT bump the inventory generation (which would rebuild every downstream snapshot).</summary>
    internal static bool SameModules(IReadOnlyList<ModuleInfo>? a, IReadOnlyList<ModuleInfo>? b)
    {
        if (ReferenceEquals(a, b)) return true;
        if (a is null || b is null || a.Count != b.Count) return false;

        var byUuid = new Dictionary<long, ModuleInfo>(a.Count);
        for (var i = 0; i < a.Count; i++) byUuid[a[i].Uuid] = a[i];
        for (var i = 0; i < b.Count; i++)
        {
            var y = b[i];
            if (!byUuid.TryGetValue(y.Uuid, out var x)) return false;
            if (x.ConfigId != y.ConfigId || x.Quality != y.Quality || x.Category != y.Category) return false;
            if (x.Parts.Count != y.Parts.Count) return false;
            for (var p = 0; p < x.Parts.Count; p++)
            {
                if (x.Parts[p].AttrId != y.Parts[p].AttrId || x.Parts[p].Value != y.Parts[p].Value) return false;
            }
        }
        return true;
    }
}
