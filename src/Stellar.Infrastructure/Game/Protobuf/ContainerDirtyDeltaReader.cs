using System;
using System.Collections.Generic;

namespace Stellar.Infrastructure.Game.Protobuf;

/// <summary>
/// Outcome of parsing a WorldNtf <c>SyncContainerDirtyData</c> (method 22)
/// delta for the equipped-module set. <see cref="Touched"/> is true when the
/// delta carried a <c>Mod.mod_slots</c> (field 57 → field 1) entry — only then
/// should the caller mutate its equipped-set snapshot.
/// </summary>
internal readonly record struct ModSlotDelta(
    bool Touched,
    IReadOnlyDictionary<int, long> AddsAndUpdates,
    IReadOnlyList<int> Removes)
{
    internal static ModSlotDelta None { get; } =
        new(false, new Dictionary<int, long>(0), Array.Empty<int>());
}

/// <summary>
/// Pure (IL2CPP-free, allocation-light) parser for the game's custom binary
/// container-delta format carried by WorldNtf <c>SyncContainerDirtyData</c>
/// (method 22). Mirrors the proven BPSR-B <c>BlobReader</c>
/// (<c>world_notify_sync_container_dirty_data.py</c>) — same little-endian
/// layout, same BEGIN/END/skip sentinels — but targets the
/// <c>CharSerialize.mod</c> (field 57) → <c>Mod.mod_slots</c> (field 1)
/// path instead of the currency map.
///
/// <para><b>Binary format (little-endian i32/i64):</b></para>
/// <list type="bullet">
///   <item>Container = <c>tag</c> (i32, BEGIN = -2), <c>size</c> (i32), then
///         field entries until <c>tag</c> (i32, END = -3). <c>size == END</c>
///         denotes an empty container.</item>
///   <item>Field entry = <c>index</c> (i32, &gt; 0 = a proto field number),
///         then field-specific data.</item>
///   <item>Nested MESSAGE field (e.g. <c>mod</c>, field 57) = its own
///         BEGIN/size/inner-fields/END container — descend into it. The
///         <c>size</c> word EXCLUDES the trailing END tag (see
///         <c>TrySkipUnknownField</c> for the char_serialize.lua proof); an
///         empty nested container is BEGIN/END with no trailing tag.</item>
///   <item>MAP field data = <c>addCount</c> (i32). Sentinels: <c>-4</c> = skip
///         (no change to this map), <c>-1</c> = add-only (re-read the real
///         addCount next). Otherwise <c>addCount</c>, then <c>removeCount</c>
///         (i32), then <c>updateCount</c> (i32), then that many add / remove /
///         update entries.</item>
/// </list>
///
/// <para><b>Scalar-valued map (<c>mod_slots</c>, <c>map&lt;int32, int64&gt;</c>):</b>
/// because the value is a scalar (not a nested message like the currency map),
/// an add/update entry is <c>key</c> (i32) + <c>value</c> (i64 read directly),
/// and a remove entry is <c>key</c> (i32). BPSR-B only demonstrates the
/// message-valued currency map, so the scalar case here is verified against the
/// live wire via the diagnostic dump in the sibling
/// <c>ContainerDirtyDeltaReader.Diagnostics.cs</c>.</para>
///
/// <para>Never throws: every malformed-input path returns
/// <see cref="ModSlotDelta.None"/> after logging the offset + surrounding i32s
/// through the diagnostic sink, so a bad delta on the network thread can never
/// crash the game or corrupt the caller's snapshot.</para>
/// </summary>
internal static partial class ContainerDirtyDeltaReader
{
    private const int FieldMod = 57;        // CharSerialize.mod
    private const int FieldModSlots = 1;    // Mod.mod_slots (map<int32,int64>)

    // CharSerialize's only two top-level RAW-SCALAR members (measured census of
    // char_serialize.lua mergeDataFuncs, 2026-08-23: charId (1) and saveSerial (104), both
    // br.ReadInt64 — every other field is a nested container). They carry NO BEGIN container,
    // so the generic container-skip fails on them and kills the walk — owner log (run
    // sea/pNhmVQvVmV, 4x in one session): "parse failure at CharSerialize.skip nextI32=[0,-3]",
    // which made every field AFTER 104 invisible to the Touches* scans and Read().
    private const int FieldCharId = 1;      // CharSerialize.charId (raw i64)
    private const int FieldSaveSerial = 104; // CharSerialize.saveSerial (raw i64)
    private const int FieldEquip = 12;      // CharSerialize.equip (EquipList) — the equipped-gear mapping
    private const int FieldResonance = 28;  // CharSerialize.resonance — equipped Battle Imagines
    private const int FieldProfessionList = 61;       // CharSerialize.professionList (talents)
    private const int FieldSeasonCultivate = 101;     // CharSerialize.seasonCultivateLineData (Deep-Slumber)
    private const int FieldItemPackage = 7;           // CharSerialize.itemPackage (every bag incl. modules)

    private const int TagBegin = -2;
    private const int TagEnd = -3;
    private const int MapSkip = -4;
    private const int MapAddOnly = -1;

    /// <summary>
    /// Parses the CharSerialize-level delta <paramref name="buffer"/> and, if it
    /// touches <c>Mod.mod_slots</c>, returns the slot adds/updates and removes.
    /// Returns <see cref="ModSlotDelta.None"/> (Touched = false) when the delta
    /// carries no mod-slot change or when the buffer is malformed.
    /// </summary>
    public static ModSlotDelta Read(byte[]? buffer)
    {
        if (buffer is null || buffer.Length < 8)
        {
            return ModSlotDelta.None;
        }

        DiagBufferLength(buffer.Length);

        var reader = new BlobReader(buffer);
        if (!TryEnterContainer(ref reader, "CharSerialize"))
        {
            return ModSlotDelta.None;
        }

        return WalkCharSerializeFields(ref reader);
    }

    /// <summary>
    /// True when the delta touches the equip container (CharSerialize field 12 = <c>EquipList</c>) — i.e.
    /// a gear equip / refine / class-swap re-equip (confirmed on the live wire 2026-08-03: gear edits carry
    /// field 12). A read-only top-level field scan, DELIBERATELY separate from <see cref="Read"/> so the
    /// mod-slot decode path is untouched. Never throws — any malformed input returns false.
    /// </summary>
    public static bool TouchesEquip(byte[]? buffer) => TouchesField(buffer, FieldEquip);

    /// <summary>True when the delta touches the talent container (CharSerialize field 61 =
    /// <c>professionList</c>) — a talent respec / stage switch.</summary>
    public static bool TouchesTalents(byte[]? buffer) => TouchesField(buffer, FieldProfessionList);

    /// <summary>True when the delta touches the Deep-Slumber season-cultivate container
    /// (CharSerialize field 101 = <c>seasonCultivateLineData</c>) — a psychoscope node/card edit.</summary>
    public static bool TouchesSeasonCultivate(byte[]? buffer) => TouchesField(buffer, FieldSeasonCultivate);

    /// <summary>True when the delta touches the resonance container (CharSerialize field 28 =
    /// <c>resonance</c>) — a Battle Imagine install/swap. NO LONGER a trigger gate (see
    /// <see cref="IsMergeSignal"/>); kept as tested wire-fact API + diagnostics, because field 28 is
    /// provably NOT re-serialized mid-session (owner run <c>sea/pNhmVQvVmV</c>: an imagine swap's
    /// delta carried fields 2/55/96/104).</summary>
    public static bool TouchesResonance(byte[]? buffer) => TouchesField(buffer, FieldResonance);

    /// <summary>True when the delta touches the item-package container (CharSerialize field 7 =
    /// <c>itemPackage</c>, every bag incl. the module package 5). The live module read's cheap trigger:
    /// it only says "some bag changed" (potions and loot too), so it opens a Lua revision check, never a
    /// walk by itself. Never throws.</summary>
    public static bool TouchesItemPackage(byte[]? buffer) => TouchesField(buffer, FieldItemPackage);

    /// <summary>
    /// FIELD-AGNOSTIC merge signal: true when <paramref name="buffer"/> is a structurally-valid,
    /// NON-EMPTY CharSerialize delta container — <b>regardless of which fields it carries</b>.
    ///
    /// <para><b>Why field-agnostic (owner ruling 2026-08-23 — capture must be event-driven at the
    /// right probe point, no polling):</b> every CharSerialize update, login full sync and dirty
    /// delta alike, funnels through ONE service (<c>Panda.ZGame.ContainerSyncService</c> → Lua
    /// <c>ContainerSyncService.OnSync</c> → <c>MergeData</c> → watcher dispatch), so the ARRIVAL of
    /// a delta — not its field list — is the correct "the game just merged fresh container data"
    /// event. The previous allowlist (<see cref="TouchesEquip"/> 12 / <see cref="TouchesResonance"/>
    /// 28 / <c>mod</c> 57 / <see cref="TouchesTalents"/> 61 / <see cref="TouchesSeasonCultivate"/>
    /// 101) MISSED real edits: the gear UI's "Replace" button and an imagine swap both emit deltas
    /// whose top-level fields are none of those five (measured 2/55/96/104), so the framework's live
    /// surfaces were never re-read and the plugin never re-captured the setup. An extra signal costs
    /// one local Lua re-read; a missed one loses the player's setup, so the asymmetry is decisive.</para>
    ///
    /// <para>An EMPTY container (<c>size == END</c>) is deliberately NOT a signal — the game merged
    /// nothing, so there is nothing to re-read. Never throws: malformed input returns false.</para>
    /// </summary>
    public static bool IsMergeSignal(byte[]? buffer)
    {
        if (buffer is null || buffer.Length < 8) return false;
        try
        {
            var reader = new BlobReader(buffer);
            return TryEnterContainer(ref reader, "CharSerialize.mergeSignal");
        }
        catch { return false; /* never throw on the network thread */ }
    }

    /// <summary>
    /// Cheap top-level field census — the proto field numbers present at the CharSerialize level,
    /// in wire order. DIAGNOSTICS ONLY (it allocates): callers must gate on
    /// <c>StellarDiagnostics.IsEnabled</c>. Exists to bank what real edits actually emit — the
    /// "Replace"-button gap above was invisible because nothing ever logged the field list of a
    /// delta the allowlist rejected. Stops after <paramref name="max"/> fields so a corrupt buffer
    /// can never drive an unbounded list. Never throws — a malformed walk returns what it read so
    /// far.
    /// </summary>
    public static List<int> TopLevelFields(byte[]? buffer, int max = 32)
    {
        var fields = new List<int>();
        if (buffer is null || buffer.Length < 8) return fields;
        try
        {
            var reader = new BlobReader(buffer);
            if (!TryEnterContainer(ref reader, "CharSerialize.census")) return fields;
            var index = reader.ReadInt32();
            while (index > 0 && fields.Count < max)
            {
                fields.Add(index);
                if (!TrySkipTopLevelField(ref reader, index)) break;
                if (reader.Remaining < 4) break;
                index = reader.ReadInt32();
            }
        }
        catch { /* never throw on the network thread — return the partial census */ }
        return fields;
    }

    /// <summary>True when the delta's top-level CharSerialize field list contains
    /// <paramref name="fieldNum"/>. Read-only scan, deliberately separate from <see cref="Read"/>
    /// so the mod-slot decode path is untouched. Never throws — malformed input returns false.</summary>
    public static bool TouchesField(byte[]? buffer, int fieldNum)
    {
        if (buffer is null || buffer.Length < 8) return false;
        try
        {
            var reader = new BlobReader(buffer);
            if (!TryEnterContainer(ref reader, "CharSerialize")) return false;
            var index = reader.ReadInt32();
            while (index > 0)
            {
                if (index == fieldNum) return true;
                if (!TrySkipTopLevelField(ref reader, index)) return false;
                if (reader.Remaining < 4) break;
                index = reader.ReadInt32();
            }
        }
        catch { /* never throw on the network thread */ }
        return false;
    }

    // Walks the top-level CharSerialize field entries, descending into field 57
    // (Mod) when found and returning its mod_slots delta. Every other field is
    // skipped via its BEGIN/size container. Returns None if mod_slots is absent.
    private static ModSlotDelta WalkCharSerializeFields(ref BlobReader reader)
    {
        var index = reader.ReadInt32();
        while (index > 0)
        {
            DiagTopField(index, reader.Offset);
            if (index == FieldMod)
            {
                return ReadModContainer(ref reader);
            }

            if (!TrySkipTopLevelField(ref reader, index))
            {
                DiagParseFailure("CharSerialize.skip", ref reader);
                return ModSlotDelta.None;
            }

            if (reader.Remaining < 4)
            {
                break;
            }
            index = reader.ReadInt32();
        }
        return ModSlotDelta.None;
    }

    // Descends the Mod (field 57) nested container and reads its mod_slots
    // (field 1) map delta. Other inner fields (e.g. mod_infos = 2) are skipped.
    private static ModSlotDelta ReadModContainer(ref BlobReader reader)
    {
        if (!TryEnterContainer(ref reader, "Mod"))
        {
            return ModSlotDelta.None;
        }

        var index = reader.ReadInt32();
        while (index > 0)
        {
            DiagModField(index, reader.Offset);
            if (index == FieldModSlots)
            {
                return ReadModSlotsMap(ref reader);
            }

            if (!TrySkipUnknownField(ref reader))
            {
                DiagParseFailure("Mod.skip", ref reader);
                return ModSlotDelta.None;
            }

            if (reader.Remaining < 4)
            {
                break;
            }
            index = reader.ReadInt32();
        }
        return ModSlotDelta.None;
    }

    // Reads the mod_slots map delta. Scalar-valued map<int32,int64>: an
    // add/update entry is key(i32)+value(i64); a remove entry is key(i32).
    private static ModSlotDelta ReadModSlotsMap(ref BlobReader reader)
    {
        if (reader.Remaining < 4)
        {
            return ModSlotDelta.None;
        }

        var addCount = reader.ReadInt32();
        if (addCount == MapSkip)
        {
            DiagModSlotsCounts(0, 0, 0, skip: true);
            return ModSlotDelta.None;
        }

        var removeCount = 0;
        var updateCount = 0;
        if (addCount == MapAddOnly)
        {
            addCount = reader.ReadInt32();
        }
        else
        {
            removeCount = reader.ReadInt32();
            updateCount = reader.ReadInt32();
        }

        DiagModSlotsCounts(addCount, removeCount, updateCount, skip: false);

        if (!CountsAreSane(addCount, removeCount, updateCount, ref reader))
        {
            DiagParseFailure("mod_slots.counts", ref reader);
            return ModSlotDelta.None;
        }

        return ApplyModSlotEntries(ref reader, addCount, removeCount, updateCount);
    }

    // Reads addCount + updateCount key/value pairs and removeCount keys. Adds and
    // updates both write to the snapshot, so they share the same dictionary.
    private static ModSlotDelta ApplyModSlotEntries(
        ref BlobReader reader, int addCount, int removeCount, int updateCount)
    {
        var addsAndUpdates = new Dictionary<int, long>(addCount + updateCount);
        var removes = new List<int>(removeCount);

        for (var i = 0; i < addCount; i++)
        {
            if (!TryReadSlotEntry(ref reader, addsAndUpdates, "add")) return ModSlotDelta.None;
        }
        for (var i = 0; i < removeCount; i++)
        {
            if (reader.Remaining < 4) { DiagParseFailure("mod_slots.remove", ref reader); return ModSlotDelta.None; }
            var slot = reader.ReadInt32();
            removes.Add(slot);
            DiagModSlotRemove(slot);
        }
        for (var i = 0; i < updateCount; i++)
        {
            if (!TryReadSlotEntry(ref reader, addsAndUpdates, "update")) return ModSlotDelta.None;
        }

        return new ModSlotDelta(true, addsAndUpdates, removes);
    }

    private static bool TryReadSlotEntry(
        ref BlobReader reader, Dictionary<int, long> sink, string kind)
    {
        if (reader.Remaining < 12)
        {
            DiagParseFailure($"mod_slots.{kind}", ref reader);
            return false;
        }
        var slot = reader.ReadInt32();
        var uuid = reader.ReadInt64();
        sink[slot] = uuid;
        DiagModSlotEntry(kind, slot, uuid);
        return true;
    }

    // Reads BEGIN + size and confirms BEGIN. size is consumed but the caller
    // walks inner fields directly (it does not jump). Returns false on a missing
    // or empty container so the caller bails cleanly.
    private static bool TryEnterContainer(ref BlobReader reader, string label)
    {
        if (reader.Remaining < 8)
        {
            DiagParseFailure($"{label}.enter", ref reader);
            return false;
        }
        var tag = reader.ReadInt32();
        if (tag != TagBegin)
        {
            DiagBadBeginTag(label, tag);
            return false;
        }
        var size = reader.ReadInt32();
        // size == END marks an empty container — nothing to walk.
        return size != TagEnd;
    }

    // Skips one top-level CharSerialize field of any kind: the two known raw i64 scalars
    // (fields 1 / 104 — see the consts above) are consumed via ReadInt64, which also eats the
    // value's single SEA-wire guard canary; every other field is a nested container skipped via
    // TrySkipUnknownField. Used by BOTH top-level walks (TouchesField + WalkCharSerializeFields);
    // the inner Mod walk keeps the plain container skip (Mod has no known raw-scalar members).
    private static bool TrySkipTopLevelField(ref BlobReader reader, int index)
    {
        if (index == FieldCharId || index == FieldSaveSerial)
        {
            if (reader.Remaining < 8) return false;
            reader.ReadInt64();
            return true;
        }
        return TrySkipUnknownField(ref reader);
    }

    // Skips an unknown container field. Wire shape (authoritative decoder:
    // StarResonanceData lua/zcontainer/char_serialize.lua `mergeData`, ~line 1966):
    // a NON-EMPTY nested field blob is [BEGIN][size][body][END] where `size`
    // EXCLUDES the trailing END tag — proof: the game's unknown-field bail does
    // SetOffset(offset + size) and then REQUIRES the next ReadInt32 to be -3
    // ("Invalid end tag"), and each sub-container's own merge loop consumes its
    // trailing -3. An EMPTY container is [BEGIN][END] with NO trailing tag.
    // Skipping `size` without consuming the trailing END left the cursor ON the
    // -3, so the next field-index read exited the walk — any field AFTER the
    // first skipped non-empty field was invisible (TouchesResonance/TouchesEquip/
    // etc. only matched a first-position field; Read's mod walk had the same
    // defect). Production trigger: owner run sea/pNhmVQvVmV — an imagine swap
    // whose field-28 delta sat behind another dirty field never re-fired the
    // refresh. Returns false on malformed input, never throws.
    private static bool TrySkipUnknownField(ref BlobReader reader)
    {
        if (reader.Remaining < 8) return false;
        var tag = reader.ReadInt32();
        if (tag != TagBegin) return false;
        var size = reader.ReadInt32();
        if (size == TagEnd) return true;   // empty container: [BEGIN][END], no trailing tag
        if (size < 0 || size > reader.Remaining) return false;
        reader.Skip(size);
        // Consume the trailing END tag the size word excludes (ReadInt32 also eats
        // its guard canary on the SEA wire). Anything else is malformed.
        if (reader.Remaining < 4) return false;
        return reader.ReadInt32() == TagEnd;
    }

    // Bounds sanity: each add/update entry is 12 bytes (i32 key + i64 value) and
    // each remove entry is 4 bytes (i32 key). Reject obviously-bad counts before
    // allocating so a corrupt header can't drive a huge allocation or OOR read.
    private static bool CountsAreSane(int add, int remove, int update, ref BlobReader reader)
    {
        if (add < 0 || remove < 0 || update < 0) return false;
        long needed = (long)add * 12 + (long)remove * 4 + (long)update * 12;
        return needed <= reader.Remaining;
    }
}
