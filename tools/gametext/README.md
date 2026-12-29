# English game text (`IGameText` data)

`build_gametext.py` builds `src/Stellar.Application/Resources/GameText.en.tsv.zst`, the table behind
`IPluginServices.GameText`. It is embedded in `Stellar.Application.dll` (LogicalName
`Stellar.Application.GameText.en.tsv.zst`), so there is no extra file to deploy.

## Sources

The inputs live in the mod workspace, not in this repo (paths relative to the workspace `Mod/` folder):

| Input | Path | Gives |
|---|---|---|
| `--buff-en` | `Knowledge Base/Resources/release_3.7/Translated/BuffTable.json` (same file as `StellarCooldownBarPlugin/Resources/BuffTable.json`) | community English BuffTable dump (the file CooldownBar/TargetLens embed): English `NameDesign` + `Note` (last-resort fallback) |
| `--buff-table` | `Knowledge Base/Resources/<build>/tables/BuffTable.json` | the current build's extracted table: English `Name`/`Desc` for real rows, Chinese `NameDesign`, current id set |
| `--skill-table` | `Knowledge Base/Resources/<build>/tables/SkillTable.json` | same for skills |
| `--talent-table` | `Knowledge Base/Resources/<build>/tables/TalentTable.json` | Chinese `Des` → official `TalentName` (official terms only, e.g. 钢制喙 → "Steel Beak") |
| `--season-talent-table` | `Knowledge Base/Resources/<build>/tables/SeasonTalentEffectOrdinaryTable.json` (optional) | Psychoscope effects: official effect `Name` ↔ the Chinese `NameDesign` of the buff it grants (`Effect` `[3, buffId, n]`), e.g. 虚妄裁定 → "Shattered Illusion". A buff id reused by two seasons' effects with different names is a tie and dropped |
| `--design-tsv` | `StellarRaidManagerPlugin/Data/DeathRecapDesignNames.en.tsv` (RaidManager `main`; the old Experiment copy is a strict subset) | `<chinese design label>\t<english>` for 13.5k labels (1,854 of them Season 4) — skills and buffs the community dump lacks |
| `--design-supplement` | `design_supplement_s4.en.tsv` and `design_supplement_imagine_transform.en.tsv` **in this folder** (repeatable) | `<chinese design label>\t<english>` for labels nothing above can translate (470 Season 4 labels; also Psychoscope labels the official terms can't reach, e.g. the 【梦幻箭雨】 "Dreamlike Arrow Rain" family). An exact entry wins over the whole chain; never used as a fragment. Lines without a tab are comments. The imagine-transform file names the Lucy/Natsu transformation skills (2501-2507, 2601-2606) and buffs from the imagine's `Desc` text (`露西SKILL_02` → "Celestial Guardian (Lucy)") |

`<build>` = the folder matching the installed game binary (`release_4.7_v1.0.46838.0` = Season 4 when this was generated,
2026-12-25).

### Adding a supplement

After a game update, regenerate and read the `unnamed (no name, no design name)` line. For every still-untranslated
label, add `<chinese label>\t<english>` to a supplement file here (a new `design_supplement_<season>.en.tsv` per season,
passed with another `--design-supplement`). House wording: official in-game terms where the game has one (Muku,
Arachnocrab, Ridge Fang, Nappo), short Title Case, the label's own structure kept (`Storm Dragon Veldora Basic Attack
(2.66s)`, `(8s Check)` for 秒判定, `Dummy` for 虚拟体, `Target Mark` for 点名, `Break Lock` for 锁BK, `(Unused)` for
废弃). Rows with an EMPTY design label cannot be named here; `ResolveDisplayName` shows them as `Buff <id>` /
`Skill <id>`.

Merge rules and the file format are in the script's docstring. In short: extraction fillers (`气刃突刺计数`,
`Spirit Blade Thrust count`, `场地标记01`) become empty; Name/Desc prefer the current build (real names are never
rewritten); anything still containing CJK text is dropped.

## Design labels: official first, then Death Recap

`NameDesign` (and `Note`) are Chinese design labels. Each one goes through this chain:

1. **Official terms.** A Chinese → official English dictionary from every SkillTable / BuffTable row (`NameDesign` →
   `Name`) and TalentTable row (`Des` → `TalentName`) and Psychoscope effect (buff `NameDesign` → effect `Name`) that has a real English
   name. Only term-sized keys: pure Chinese,
   2–8 characters, not a generic word (`OFFICIAL_STOP`: 伤害, 减速, 标记, 援护, 调谐, …), and not a long label whose row got a
   one-word summary name (织梦师眩晕超级加长版 → "Stun"). Same Chinese with different names → the most common name
   (ties between equal-priority sources are dropped). Terms are replaced longest-match-first:
   聚能射击附加钢制喙 → **Radiance Barrage** 附加 **Steel Beak**.
2. **Death Recap for what is left.** Each remaining Chinese piece: the Death Recap file's exact entry, else a
   decomposition into Death Recap short entries and the connector `GLOSSARY` in the script (子BUFF → "Sub-Buff",
   叠层 → "Stacks", 附加 → "adds", 不消耗 → "doesn't consume", …). Label separators (`-`, `_`, `：`) become `" - "`.
   → "Radiance Barrage adds Steel Beak". A label with no official term is just its Death Recap exact entry.
3. **Fallbacks, whole label** (only when 1+2 leave Chinese): the Death Recap translation of the whole label, then
   the community dump's English design name — both with the official name swapped in where their own wording of a
   contained term appears ("Charged Shot" → "Radiance Barrage").
4. Nothing usable → empty (`GetDesignName` returns null).

Stats when generated (2026-12-25, `release_4.7_v1.0.46838.0`, 17,113 design/note labels): Death Recap exact 7,882 ·
Death Recap whole-label fallback 5,788 · official 1,565 · community fallback 1,176 · none 845 · supplement 477 ·
Death Recap fragments 435. 1,238 official terms (7 ambiguous). The Psychoscope source + its supplement lines renamed 79
buff labels to the in-game wording (Illusory Verdict → Shattered Illusion, Dream Arrow Rain → Dreamlike Arrow Rain). 12,009 buff + 5,524 skill rows, 1,054 KB raw →
217 KB zstd. Hidden rows (no real name) still without an English name: buffs 68, skills 15 — all with an empty design
label. Before this rebuild (the 2026-11-17 Season 3 table against Season 4 data): buffs 1,816, skills 637; the Season 4
tables with the old Experiment Death Recap file and no supplement: 1,774 / 621; with RaidManager's file: 331 / 222.

Previous build (2026-11-17, `release_3.7_2`, 15,931 labels): official 1,447 · Death Recap exact 7,160 · fragments 353 ·
whole-label 4,661 · community 1,171 · none 1,139; 185 KB.

## Regenerate

Needs Python 3 with `zstandard` (on this workspace: conda — `C:\ProgramData\anaconda3\python.exe` works directly). From the `Mod/` folder:

```
python -X utf8 tools-path/build_gametext.py \
  --buff-en     "Knowledge Base/Resources/release_3.7/Translated/BuffTable.json" \
  --buff-table  "Knowledge Base/Resources/release_4.7_v1.0.46838.0/tables/BuffTable.json" \
  --skill-table "Knowledge Base/Resources/release_4.7_v1.0.46838.0/tables/SkillTable.json" \
  --talent-table "Knowledge Base/Resources/release_4.7_v1.0.46838.0/tables/TalentTable.json" \
  --season-talent-table "Knowledge Base/Resources/release_4.7_v1.0.46838.0/tables/SeasonTalentEffectOrdinaryTable.json" \
  --design-tsv  StellarRaidManagerPlugin/Data/DeathRecapDesignNames.en.tsv \
  --design-supplement tools-path/design_supplement_s4.en.tsv \
  --design-supplement tools-path/design_supplement_imagine_transform.en.tsv \
  --out         StellarResonanceModSystem/src/Stellar.Application/Resources/GameText.en.tsv.zst
```

(`tools-path` = this folder.) It prints the term count, the per-source label stats above, row counts and sizes
(`--samples 2203650,S:2234,...` also prints before/after for those ids). Then run the `GameTextServiceTests` — they
check real rows (2203291, 2203521, 55240, 2203650, 2203660, 4501, skill 2234; Season 4: 10104, 44902, 3002410–3002412,
3003210/3003211, 7003201, skill 2701) against the embedded file.
