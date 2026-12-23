# NO Dynamic Campaign — plan

Status: 2026-12-22. Save/load is done (v0.1.0). Slice 1 (the AI commander's priority focus, shown to the
players) is implemented and waiting for its in-game checks. Decisions behind the plan are in [DECISIONS.md](DECISIONS.md).

## Where the mod is

| Piece | State |
| --- | --- |
| Savegame capture, restore, save/load tabs, delete button | done (`Source/SaveGame*.cs`) |
| AI commander: focus selection, AI bias, map display, chat line, sync | slice 1 implemented, in-game checks pending — [SLICE-01-FOCUS.md](SLICE-01-FOCUS.md) |
| Flight tasking: Scout, TBM hunt, ABL hunt, SEAD, Strike, CAP, DCA flights | slice 2, increments 1-2 done — [FLIGHT_TASKING.md](FLIGHT_TASKING.md) |
| Spawn weighting (base order and airframe fit for the HQ's own deployments) | slice 2, done |
| 3D HUD callout, debug view (per-client settings) | slice 2, done |
| Campaign layer: inter-mission state, objective generation, escalation | later |
| Player tasking and requests | later |

## Slice roadmap

1. **Focus, made visible.** One priority focus per faction, computed on the server from the mission's own
   objectives and the enemy picture; one small Harmony bias so AI targets concentrate on it; a read-only ring
   and label on the map in NoCampaign itself; a chat line for everyone; focus synced to same-faction modded
   clients. Multiplayer-ready from the start.
2. **Focus drives the air war.** Launch AI flights for the commander's tasks (first increment: Scout, TBM
   hunt, ABL hunt — see [FLIGHT_TASKING.md](FLIGHT_TASKING.md)), bias `FactionHQ.DeployAIAircraft`/`SortAirbases`
   (which base and airframe), a 3D HUD callout (physical HUD text), the ranked alternatives in a small
   debug/list view.
3. **Campaign layer.** Carry the campaign across missions on top of the savegame format: objective chaining,
   escalation thresholds, consequences of outcomes.
4. **Player tasking.** Players ask for support, request a change of focus, acknowledge; the commander's
   answer shows in the same overlay.

Scope of each slice is fixed when its plan is written; this table only says the order.

## Data flow

```text
server, every 5 s                         (CommanderService)
  gather inputs
      objectives with positions   MissionPosition.GetAllPositionsResults / MissionManager.Objectives
      enemy contacts              FactionHQ.trackingDatabase (TrackingInfo, GetStrategicPriority)
      own airbases                FactionHQ.GetAirbases, can they launch
  evaluate                         CommanderFocusModel.Evaluate  (pure, unit-tested)
  decision + factor breakdown
      ├─ log                       focus changes and why
      ├─ CommanderFocus.Current    read by the AI patch
      ├─ AI bias                   postfix on CombatAI.ChooseHQTarget
      ├─ chat                      ServerChat.SendToAll, all players incl. vanilla
      ├─ overlay (server/host)     FocusOverlay on DynamicMap.iconLayer
      └─ sync                      own Mirage message on the game connection, modded peers only
                                        └─ client FocusOverlay
```

Findings that shape the code (types and members checked against the installed game assembly, 0.35.3):

| What | Where |
| --- | --- |
| Faction HQ, AI slots, tracking | `FactionHQ`: `AIAircraftLimit`, `factionPlayers`, `GetPlayers(bool)`, `GetAirbases()`, `GetActiveAircraft(bool)`, `trackingDatabase`, `SortAirbases`, `DeployAIAircraft` |
| Enemy value | `TrackingInfo.GetStrategicPriority()` (`definition.typeIdentity.strategic / (1 + attackers + missileAttacks)`), `Observed()`, `TryGetUnit`, `GetPosition()`, `lastKnownPosition` |
| Objective candidates | `MissionPosition.GetAllPositionsResults(FactionHQ, GlobalPosition, bool includeHidden, List<PositionResult>)`, `PositionResult { Objective, Position, Distance, Range }` |
| Objective state | `Objective.SavedObjective`, `.Status` (`NotStarted/Running/Complete`), `.CompletePercent`, `.FactionHQ`, `IObjectiveWithPosition.Positions` |
| Objective lifecycle events | `MissionManager.onObjectiveStarted`, `onObjectiveComplete`, `MissionManager.Objectives.AllObjectives` |
| AI target choice | `CombatAI.ChooseHQTarget(Unit, float, List<WeaponStation>)` → `TargetSearchResults { target, chosenWeaponStation, opportunity, outOfAmmo, waitingForAlliedAttacks }`; scoring `CombatAI.AnalyzeTarget(WeaponStation, Unit, TrackingInfo, out bool, float, float, float)` (public static, called by `AIPilotCombatModes.AssessHQTargets` every 5 s) |
| Map drawing surface | `DynamicMap`: `onMapChanged` (10 Hz plus per frame while panning), `iconLayer`, `mapDisplayFactor`, `mapImage.localScale`, `mapMaximized`, `mapCenter`, `HQ` |
| Positions to send | `GlobalPosition` (x, y, z floats); `Transform.GlobalPosition()`; Unity world positions are floating-origin relative (`Datum.origin`) and must not be sent |
| Chat to all players | `NuclearOption.ModdingApi.ServerChat.SendToAll(string, bool)` → `ChatManager.RpcServerMessage` (ClientRpc) |
| Modded-peer handshake | `ChatCommands.RegisterServerCommand` → `ChatCommandManager.modServerCommandDescriptors` (SyncList, synced to clients); client `ChatCommandManager.i.ExecuteCommandLocal(name, args)`; server handler gets `ChatCommandRequest.Sender` (`PlayerHandle.GetInternalPlayer().Owner` = `INetworkPlayer`) |
| Custom network message | `MessagePacker.RegisterMessage<T>()`, `MessageHandler.RegisterHandler<T>(handler, allowUnauthenticated)`, `Writer<T>.Write` / `Reader<T>.Read` (set by reflection), `INetworkPlayer.Send<T>(msg, Channel.Reliable)`, `NetworkServer.SendToAll<T>(msg, authenticatedOnly, excludeLocalPlayer, channel)`; id = `StringHash.GetStableHashCode(type.FullName) & 0xFFFF`; `NetworkWriter.WriteString(value, maxLength)` / `NetworkReader.ReadString(maxLength)` |
| Unknown message penalty | `MessageHandler.InvokeHandler` calls `player.SetError(20 or 60, …)`; `NetworkPlayer.SetError` burns an error bucket; `NetworkServer.ErrorRateLimitReached` disconnects → never send a custom message to a peer that has not registered it |
| Existing map objective markers | `ObjectiveMarkerManager` / `ObjectiveMarker` (prefab style reference only) |
| NO Map Overhaul sharing (for reference) | own Steam Networking Messages sessions, player-to-player, channel `0x4E4D4F`, plus `SteamConnectionOwnershipPatch`; its design notes record why it avoids Mirage |

## Working conventions

- Build and install: `just build`, `just install`. Inspect the game assembly: `just inspect Type [Method]`.
- Tests (from slice 1): `just test` runs the game-free console test project.
- No dependency on NO Map Overhaul; see [D-002](DECISIONS.md#d-002-player-facing-intent-is-drawn-by-nocampaign-itself).
- Server is the only authority for campaign state (save/load and commander alike).
- When a game member the plan relies on changes, re-check with `just inspect` and record the change here.
- Performance rule: nothing per frame may allocate, reflect or scan the scene. Per-frame code reads cached
  values and compares; strings, `GetComponent`, `FindObjectsOfTypeAll` and reflection belong to the 5 s
  evaluation or a state change (see DECISIONS D-032).

## Open items

- Whether focus should ever come from players (slice 4) or from a campaign-level plan (slice 3).
