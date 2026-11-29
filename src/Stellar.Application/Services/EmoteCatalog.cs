using System;
using System.Collections.Generic;
using System.Globalization;
using Stellar.Abstractions.Domain;
namespace Stellar.Application.Services;

/// <summary><see cref="Abstractions.Services.IEmotes.All"/>: the Lua chunk that reads the raw emote-table rows of the two
/// id ranges, and the pure rules that keep the body poses (KB Emote-Action-Catalog.md, release_4.7: 177 player + 75 NPC
/// rows statically). The Lua side only reads; every decision is here so it can be unit-tested.</summary>
internal static class EmoteCatalog
{
    // Id ranges (KB): player emotes 9001-9214 (+ two-person 9900-9902, excluded); photo-partner body actions 10001-10083.
    // Deliberately NOT EmoteGroupTable group 1: its EmoteId list is empty in the extracted table (likely an extraction loss).
    internal const int PlayerFirst = 9001, PlayerLast = 9214, NpcFirst = 10001, NpcLast = 10083;

    // E.ExpressionType.Action / E.DisplayExpressionType.CommonAction + LoopAction (enum_define.lua:136,142).
    private const int TypeAction = 1, CommonAction = 1, LoopAction = 2;

    /// <summary>One line per emote-table row in the two ranges, in id order:
    /// id TAB Type TAB EmoteType TAB IsShow TAB hasActionRow(1/0) TAB name TAB icon. <c>GetRow(id, true)</c> = no error log
    /// for the ids a range skips; the action table is only asked for Type 1 rows.</summary>
    internal static string Chunk { get; } = @"
local et = Z.TableMgr.GetTable('EmoteTableMgr')
local at = Z.TableMgr.GetTable('ActionTableMgr')
if not et or not at then return '' end
local out = {}
local function add(id)
  local r = et.GetRow(id, true)
  if not r then return end
  local act = (r.Type == 1 and at.GetRow(id, true)) and '1' or '0'
  local name = (string.gsub(tostring(r.Name or ''), '[\t\r\n]', ' '))
  out[#out + 1] = tostring(id) .. '\t' .. tostring(r.Type) .. '\t' .. tostring(r.EmoteType) .. '\t' ..
    tostring(r.IsShow or '') .. '\t' .. act .. '\t' .. name .. '\t' .. tostring(r.Icon or '')
end
for id = " + Num(PlayerFirst) + ", " + Num(PlayerLast) + @" do add(id) end
for id = " + Num(NpcFirst) + ", " + Num(NpcLast) + @" do add(id) end
return table.concat(out, '\n')";

    /// <summary>The kind of pose a raw row is, or null when it is not a body pose for <c>All</c>: Type Action, wheel tab
    /// CommonAction or LoopAction (so no two-person, prop, combination or face rows), not hidden (<c>IsShow "0"</c>, the
    /// wheel's own filter, expression_vm.lua:464), has an action-table row (the animation), and in one of the two ranges.</summary>
    internal static EmoteKind? Classify(int id, int type, int emoteType, string isShow, bool hasAction)
    {
        if (type != TypeAction || emoteType is not (CommonAction or LoopAction) || isShow == "0" || !hasAction) return null;
        if (id is >= PlayerFirst and <= PlayerLast) return EmoteKind.Player;
        if (id is >= NpcFirst and <= NpcLast) return EmoteKind.Npc;
        return null;
    }

    /// <summary>Parses <see cref="Chunk"/>'s answer (without the "ok " prefix), keeps what <see cref="Classify"/> accepts,
    /// and orders players before NPCs, each by id.</summary>
    internal static List<EmoteInfo> Parse(string text)
    {
        var players = new List<EmoteInfo>();
        var npcs = new List<EmoteInfo>();
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var f = line.Split('\t');
            if (f.Length < 7 || !Int(f[0], out var id) || !Int(f[1], out var type) || !Int(f[2], out var emoteType)) continue;
            if (Classify(id, type, emoteType, f[3], f[4] == "1") is not { } kind) continue;
            var e = new EmoteInfo(id, f[5], f[6], emoteType == LoopAction) { Kind = kind };
            (kind == EmoteKind.Npc ? npcs : players).Add(e);
        }
        players.Sort(ById);
        npcs.Sort(ById);
        players.AddRange(npcs);
        return players;
    }

    private static int ById(EmoteInfo a, EmoteInfo b) => a.Id.CompareTo(b.Id);
    private static bool Int(string s, out int v) => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out v);
    private static string Num(int v) => v.ToString(CultureInfo.InvariantCulture);
}
