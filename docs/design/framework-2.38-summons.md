# Framework 2.38.0 — `ISummons` (summon an absent player)

Status: **built + unit-tested, NOT in-game validated** (2026-12-02).

## Why

Photo Studio's Pose section and Motion Studio both need "a player who is not nearby, standing here". Motion Studio
already had a proven plugin-side chain ("Clone player", in-game validated 2026-11-18); Photo Studio's Pose section would
have needed a second copy. The chain moves into the framework once, with per-call rules, and a summon becomes a normal
posing target.

## Shape

```
ISummons (IPluginServices.Summons, per-plugin facade PluginSummons)
  IsAvailable · SearchCooldown · Search(text) → ISummonSearch · Summon(charId, SummonOptions?) → ISummoned
  Summoned (this plugin's) · Find(EntityId) · ReleaseAll() · Changed
SummonOptions { Unique, HideReal, SceneBound, At, Yaw }      MaxSummons = 20 (all plugins)
ISummoned : ISummonedInfo { Id, CharId, Name, State, FailReason } + { Model, PlayIdle(), MoveTo(), Release(), StateChanged }
```

| Rule | Decision |
|---|---|
| `Unique` | Scoped to the **calling plugin** (its owner key): a second Unique summon of the same player returns the live handle. Photo Studio keeps one Qeno; Motion Studio (no Unique) may have several; two plugins never share a handle. |
| `HideReal` | Refcount per character id (`SummonHideCounts`), counted from **Ready** (not while loading: the real player must not vanish before the summon shows). The uuids (`charId << 16 \| 640`) are merged into the per-person hide request as **forced** hides (`PersonHideRequest.forced`) — hidden in both modes, re-hidden on walk-in by the existing backend, never shown in `IPersonVisibility.Hidden`, not cleared by its `ResetAll`. |
| Lifetime | Scene end (`FreeCameraReleaser` funnel): `SceneBound` summons on every scene-ending reason; **all** summons on SceneChanged / Disconnected / PluginUnloaded (the game rebuilds every model). **2026-12-17 (user decision):** `GamePhotoMode` no longer ends the scene (`FreeCameraReleaser.EndsScene`) — it releases no summon, `SceneBound` or not; the game's camera mode recycles only its own member models (`CameraMemberData.ClearMemberModel` → `ZAnimActionPlayMgr.RecyclePhotoModel`). In-game validated 2026-12-23. Plugin unload: `FreeCameraScope.ReleaseAll` → `PluginSummons.Unload` (after posing). |
| Ids | `SummonIds.FromSerial(n)` = bit 62 + serial << 16 + type marker `0x5EED`. Never a game uuid, not `IsPlayer` / `IsMonster`. |
| Failure | A failed build leaves the registry at once (state Failed, reason kept on the handle, nothing listed, nothing to release). |

## Posing integration

- `PersonKind.Summoned` (appended). `GamePosingBackend.KindOf` answers it for a **ready** summon id
  (`ISummonPoseSource.PoseInfo`), `Open` wraps the summon's own model in `SummonPoseModel` (a `ModelPoser`, no copy, no
  hide; `Close` undoes only what was touched — the summon service owns and recycles the model).
- `HasRoomFor` → always true (no photo-member slot).
- `PosedModel(id)` returns the summon's model (the backend's `_posed` map, like copies).
- Release order: `SummonService.Release` raises `Releasing(id)` → `PosingService.ReleasePerson(id)` (closes the target
  while the model lives) → hide count → `Recycle`.
- `NearbyPeople` never lists summons; pickers list `ISummons.Summoned`.

## Game side (`Stellar.Infrastructure/Game/Summons`)

`SummonLua` (find / keyed fetch / portrait chunk) · `SummonLuaBridge` (compile once, DoString, parked-answer take,
model readback via `LuaState.mainState.get_Item`) · `SummonBuild` (Fetch → Helper → Clone → Ready, 15 s per wait) ·
`SummonModelCalls` (TryCast to ZModel, Loaded/LoadErr, CloneModel(…, ECS), uid + mesh + Hip_J, RecycleModel /
RecycleModelByLua) · `SummonVisibility` (bound delegates, 0.4 s re-assert) · `SummonIdleClips` (held base idles,
PlayClip on L0) · `SummonSearchJob` + `SummonPortraits` · `GameSummonBackend` (spot, drains, idle tick).

## Deviations from the plugin implementation

- **`PlayIdle` uses the gendered base idle** (`as_m_base_idle` / `as_f_base_idle`, held for the session), not the
  per-model landing snapshot of Motion Studio take 2–4: that snapshot needs the raw ECS chunk reader
  (`MotionStudio.EcsRaw.cs`), which the framework does not have. For a player body the two are the same game blob.
  No verify-after-release (take 4) either — a plugin that needs it reads L0 itself.
- No action/emote clear at landing (a social-data helper inherits none).
- One search in flight framework-wide (the shared game cooldown already guarantees it).

## Needs in-game verification

Search (name, UID, cooldown with the friend window), portraits (built-in, default, custom photo), summon visible with
weapon hidden, helper recycled, `Unique`, `HideReal` (nearby, walk-in, release), posing a summon (action, hold,
expression, look, yaw, reset), `PosedModel`, `PlayIdle` after a laid clip, `MoveTo`, scene end (cutscene vs zone
change), logout, plugin unload, 20-summon cap.
