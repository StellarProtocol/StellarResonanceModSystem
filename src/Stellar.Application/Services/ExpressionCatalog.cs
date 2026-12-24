using System;
using System.Collections.Generic;
using System.Globalization;
using Stellar.Abstractions.Domain;
namespace Stellar.Application.Services;

/// <summary><see cref="Abstractions.Services.IExpressionCatalog.AllExpressions"/>: the Lua chunk that reads the raw emote-table
/// rows of the two id ranges, and the pure rules that keep the faces (KB Emote-Action-Catalog.md, release_4.7: 25 player +
/// 121 NPC rows statically). The sibling of <see cref="EmoteCatalog"/> (body poses): the Lua side only reads; every decision
/// is here so it can be unit-tested.</summary>
internal static class ExpressionCatalog
{
    // Id ranges (KB): player expressions 1001-1025; photo-partner faces 2001-2148 (27 of them hidden).
    internal const int PlayerFirst = 1001, PlayerLast = 1025, NpcFirst = 2001, NpcLast = 2148;

    // E.ExpressionType.Emote (enum_define.lua:136).
    private const int TypeFace = 2;

    /// <summary>One line per emote-table row in the two ranges, in id order: id TAB Type TAB IsShow TAB male face TAB female
    /// face TAB name. The faces are the row's own <c>FaceDataId</c> ([1] male, [2] female; 0 when absent) — never
    /// <c>FacialLibraryTable</c> ids, an overlapping but different id space. <c>GetRow(id, true)</c> = no error log for the
    /// ids a range skips.</summary>
    internal static string Chunk { get; } = @"
local et = Z.TableMgr.GetTable('EmoteTableMgr')
if not et then return '' end
local out = {}
local function add(id)
  local r = et.GetRow(id, true)
  if not r then return end
  local f = r.FaceDataId
  local name = (string.gsub(tostring(r.Name or ''), '[\t\r\n]', ' '))
  out[#out + 1] = tostring(id) .. '\t' .. tostring(r.Type) .. '\t' .. tostring(r.IsShow or '') .. '\t' ..
    tostring(f and f[1] or 0) .. '\t' .. tostring(f and f[2] or 0) .. '\t' .. name
end
for id = " + Num(PlayerFirst) + ", " + Num(PlayerLast) + @" do add(id) end
for id = " + Num(NpcFirst) + ", " + Num(NpcLast) + @" do add(id) end
return table.concat(out, '\n')";

    /// <summary>Whose face a raw row is, or null when it is not one for <c>AllExpressions</c>: Type Emote (face), not hidden
    /// (<c>IsShow "0"</c>, the wheel's own filter, expression_vm.lua:464), has a face for at least one gender, and in one of
    /// the two ranges.</summary>
    internal static EmoteKind? Classify(int id, int type, string isShow, int maleFace, int femaleFace)
    {
        if (type != TypeFace || isShow == "0" || (maleFace <= 0 && femaleFace <= 0)) return null;
        if (id is >= PlayerFirst and <= PlayerLast) return EmoteKind.Player;
        if (id is >= NpcFirst and <= NpcLast) return EmoteKind.Npc;
        return null;
    }

    /// <summary>Parses <see cref="Chunk"/>'s answer (without the "ok " prefix), keeps what <see cref="Classify"/> accepts,
    /// and orders players before NPCs, each by id. A gender without a face of its own uses the other's, as
    /// <see cref="PosingLua.ParseExpressions"/> does.</summary>
    internal static List<ExpressionInfo> Parse(string text)
    {
        var players = new List<ExpressionInfo>();
        var npcs = new List<ExpressionInfo>();
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var f = line.Split('\t');
            if (f.Length < 6 || !Int(f[0], out var id) || !Int(f[1], out var type) || !Int(f[3], out var male) || !Int(f[4], out var female)) continue;
            if (Classify(id, type, f[2], male, female) is not { } kind) continue;
            var e = new ExpressionInfo(id, f[5], male > 0 ? male : female, female > 0 ? female : male) { Kind = kind };
            (kind == EmoteKind.Npc ? npcs : players).Add(e);
        }
        players.Sort(ById);
        npcs.Sort(ById);
        players.AddRange(npcs);
        return players;
    }

    private static int ById(ExpressionInfo a, ExpressionInfo b) => a.Id.CompareTo(b.Id);
    private static bool Int(string s, out int v) => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out v);
    private static string Num(int v) => v.ToString(CultureInfo.InvariantCulture);
}
