# Slice 1 — Commander focus, made visible

Status: implemented 2026-12-22, in-game verification pending. Decisions in [DECISIONS.md](DECISIONS.md); roadmap in [PLAN.md](PLAN.md).

Implemented in `Source/Commander/`: pure model (`CommanderFocus`, `CommanderInputs`, `CommanderTuning`,
`CommanderText`, `CommanderFocusModel`, `CommanderFocusState`), game glue (`CommanderConfig`, `CommanderService`,
`CommanderRunner`, `CommanderTargetPatch`), overlay (`FocusOverlay`, `FocusRingGraphic`) and sync
(`CommanderHandshake`, `CommanderNet`). Tests in `tests/NoCampaign.Tests` (`just test`). Steps 1–6 of section 7 are
done; the in-game checks of section 8 and the docs pass of step 8 remain.

## Goal

One priority focus per faction, picked by a server-side commander from the mission's own objectives and the
enemy picture, that

1. biases the game's AI target selection toward it,
2. is shown to the players as a read-only ring and label on the map, and
3. is announced in chat for every player and synced to modded clients over the game's own connection.

Works in singleplayer, player-hosted and dedicated sessions from the first version. Focus is derived state:
not saved, recomputed after a load.

**Not in this slice:** airbase/airframe deployment weighting (slice 2), 3D HUD callout (slice 2),
campaign-level state (slice 3), player tasking (slice 4), any change to NO Map Overhaul.

## 1. Focus model (pure, no Unity types)

New files under `Source/Commander/`.

`CommanderFocus.cs`
- `enum FocusKind : byte { Objective, Defend }`
- `struct MapPos { float East, North; }` (metres; the game's global x and z — the glue copies these straight out
  of `GlobalPosition`, and never from a Unity world position: [D-011](DECISIONS.md#d-011-focus-coordinates-are-globalposition-never-unity-world-positions))
- `struct FocusCandidate { string Id, Kind, Label, Reason; MapPos Position; float Radius; uint UnitId; float Value, Urgency, Feasibility, DistanceDecay, Score; }`
- `sealed class Focus { string Id; FocusKind Kind; string Label; string Reason; MapPos Position; float Radius; uint UnitId; float Score; IReadOnlyList<FactorRow> Factors; }`

`CommanderInputs.cs` — what the glue hands the model:
- `float Now`
- objectives: `Id, Label, Type (objective enum mapped to our own byte), Progress (0..1), MapPos, Radius (objective's Range or default), FactionMatches`
- enemy contacts: `UnitId, MapPos, StrategicPriority, DistanceToNearestObjectiveOrAsset`
- own assets: friendly airbases (`MapPos`, `CanLaunch`), count of AI aircraft slots free
- `Focus Previous; float PreviousSince;`

`CommanderFocusModel.cs` — `static FocusDecision Evaluate(CommanderInputs inputs, CommanderTuning tuning)`
- `FocusDecision { Focus Focus; bool Changed; IReadOnlyList<FocusCandidate> Ranked; }`

`CommanderTuning.cs` — plain fields with defaults, filled from config:
- `PlanSeconds = 1200` (superseded the original 60 s hold / 1.25 swap margin; see DECISIONS D-021)
- objective type weights: CaptureAirbase 1.0, DestroyUnits 0.9, ReachUnits 0.7, ReachWaypoints 0.6,
  SpotUnit 0.5, others below 0.2 or excluded (no position → excluded)
- `DefaultRadius = 4000`, `AlertRadius = 8000`, `DistanceFalloff = 60000`
- `UrgencyCap = 1.5`, `FeasibilityFloor = 0.5`

Scoring (each factor is clamped so the reason is always the largest contributor):

```text
Value        = typeWeight × (1 − 0.5 × progress)
Urgency      = 1 + min(UrgencyCap, Σ enemy contacts near it: strategicPriority × (1 − d / AlertRadius))
Feasibility  = clamp(freeAiSlots / (1 + enemyContactsNearby), FeasibilityFloor, 1.5)
DistanceDecay = 1 / (1 + dNearestLaunchAirbase / DistanceFalloff)
Score        = Value × Urgency × Feasibility × DistanceDecay
```

A `Defend` candidate is a friendly airbase or depot with observed enemy contacts inside `AlertRadius`, scored
the same way with the enemy pressure as its value. `Label` comes from `SavedAirbase.DisplayName` or the
objective's name; `Reason` is built from the dominant factor ("closest live objective to Feldspar", "enemy
armour near Ignus"). Labels are clamped to 32 characters and reasons to 48, ASCII-safe.

Selection: highest score wins. The incumbent keeps its place while it still exists and either
`now − PreviousSince < HoldSeconds` or `best.Score ≤ previous.Score × SwapMargin`. If the incumbent's
objective completes or disappears, the next best is chosen immediately (the hold does not apply).

*(Superseded by the grand plan, DECISIONS D-021: the focus is pinned to the plan's target for 20 minutes
(`PlanSeconds`) and the hold/swap rule above no longer applies.)*

## 2. Service and glue

`Source/Commander/CommanderService.cs`
- Created from `CampaignPlugin.Awake`; one `CommanderRunner` `MonoBehaviour` (persistent) that ticks every 5 s.
- Resets on mission change / mission end (`MissionManager.IsRunning` false), on scene load, and after
  `SaveGameManager.ApplyState` (the save load path may leave stale objectives).
- Server only: `NetworkSceneSingleton<MissionManager>.i.IsServer`. On clients the service instead arms the
  Mirage focus handler, the chat-command handshake and the overlay (see 5).
- Subscribes `MissionManager.onObjectiveStarted` / `onObjectiveComplete` to request an immediate re-evaluation
  (bypasses the hold only when the current focus completed).
- Gathers inputs from: `MissionPosition.GetAllPositionsResults(hq, datumOrigin, false, list)`,
  `MissionManager.Objectives.AllObjectives` (status, percent, type), `FactionHQ.trackingDatabase`
  (`Observed()`, `TryGetUnit`, `GetStrategicPriority`, `GetPosition`), `FactionHQ.GetAirbases()`,
  `FactionHQ.factionPlayers`, `FactionHQ.AIAircraftLimit` and the active AI aircraft count
  (`GetActiveAircraft(playersOnly: true)`).
- On change: log kind, label, score and the factor breakdown; update `CommanderFocus.Current`; publish to
  overlay, chat and sync. On evaluate error: log once per mission and keep the previous focus.
- Exposes `CommanderFocus.Current` (immutable snapshot) for the AI patch and the overlay.

`Source/Commander/CommanderConfig.cs` — BepInEx config bindings (new config file section for this plugin):
`Enabled` (true), `AiTargetBias` (0..1, default 0.6; 0 disables the AI change), `AnnounceInChat` (true),
`SyncFocus` (true), `ShowOnMap` (true), `PlanMinutes` (20), `DebugLog` (false).
With `Enabled` off nothing ticks, no patch acts, no overlay, no chat, no sync.

## 3. AI bias

`Source/Commander/CommanderTargetPatch.cs` — Harmony postfix on
`CombatAI.ChooseHQTarget(Unit searcher, float bravery, List<WeaponStation> stationList)`.
- Guard: server, `Enabled`, `AiTargetBias > 0`, a focus exists for `searcher.NetworkHQ`, `searcher` is an
  AI-controlled combat aircraft or helicopter (not the player).
- If `__result.target` is already inside the focus radius → return.
- Otherwise iterate `searcher.NetworkHQ.trackingDatabase` for hostiles inside the focus radius, score with
  `CombatAI.AnalyzeTarget(station, searcher, trackingInfo, out _, 0f, range, 100f)` using the same station
  loop shape as the game (ammo > 0, not cargo, not energy), keep the best
  `opportunity × (1 + threat) / range`.
- Swap only when `bestBias ≥ __result.opportunity × AiTargetBias`; replace `__result` with
  `new CombatAI.TargetSearchResults(bestUnit, bestStation, bestOpportunity, __result.outOfAmmo, __result.waitingForAlliedAttacks)`.
- Log every swap at debug level and every focus change at info level. Any exception is caught and leaves
  `__result` alone.

No patch on `DeployAIAircraft` or `SortAirbases` in this slice.

## 4. Map overlay (inside NoCampaign)

`Source/Commander/FocusOverlay.cs` — one `MonoBehaviour` attached to `SceneSingleton<DynamicMap>.i`:
- Nested `Canvas` + `RectTransform` under `DynamicMap.iconLayer`, first sibling so unit icons stay on top
  (NO Map Overhaul's technique; the map's own `RectMask2D` clips it).
- Ring: `UnityEngine.UI.Image` with a 128×128 ring texture generated once in code (no shader bundle, no
  assets), radius `Focus.Radius × DynamicMap.mapDisplayFactor`, position from the focus `GlobalPosition`'s
  global x and z times `mapDisplayFactor` (never a Unity world position: each machine has its own floating
  origin, [D-011](DECISIONS.md#d-011-focus-coordinates-are-globalposition-never-unity-world-positions)).
- Label: `TextMeshProUGUI` cloned from an existing map text so it inherits the game's font asset (a cloned
  label is cleared and given our text), scaled by `1 / mapImage.localScale.x`, amber (`#FF8C1A`) with a dark
  backing plate for contrast. Text: `PRIORITY · <label>`; reason on the second line only at font size L.
- Refresh on `DynamicMap.onMapChanged` (10 Hz plus per frame while panning): rebuild text only when the focus
  changes, move/scale only when the map state changed; hide when no focus, commander off, or
  `ShowOnMap` false; destroy the layer when the map is destroyed or the mission ends.
- Shows on the full map and the minimap (the same `DynamicMap` object).
- Read-only by construction: it is not in any drawing store, no input handling, no hit test, no eraser.
- Focus from the network (client) and focus from the local server use the same class; only
  `CommanderService.Displayed` differs. One ring per displayed state: one for a player in a faction, one per
  faction for a spectator, whose label is then prefixed with the faction name.

3D HUD callout is deliberately left for slice 2.

## 5. Wording and sync

Everything goes through the game's own connection (decisions [D-009](DECISIONS.md#d-009-sync-rides-the-games-own-mirage-connection),
[D-010](DECISIONS.md#d-010-modded-clients-announce-themselves-with-a-server-chat-command),
[D-011](DECISIONS.md#d-011-focus-coordinates-are-globalposition-never-unity-world-positions)). No Steam side
channel, no connection-ownership patch, no relay warm-up.

**Chat line** (that faction's players and spectators; never the other faction): one line per focus change
(never per tick), server only, `AnnounceInChat` on, sent per player with
`ChatManager.RpcTargetServerMessage(player, "COMMAND (<faction>): priority <Label> - <Reason>", false)` over
`NetworkServer.AuthenticatedPlayers`. A connection whose `TryGetPlayer<Player>` fails (a spectator) or whose
`Player.HQ` is null (not yet in a faction) hears every faction.

**Modded-peer handshake** (`Source/Commander/CommanderHandshake.cs`)
- Server, at plugin load: `ChatCommands.RegisterServerCommand("nocampaign", "Dynamic Campaign focus sync",
  OnCommand, permission: PermissionLevel.Player)`. Registering adds the descriptor to
  `ChatCommandManager.modServerCommandDescriptors`, a `SyncList` the game syncs to every client; that synced list
  is the client's proof the server runs the mod.
- Client, once per mission, when `ChatCommandManager.i.TryGetServerCommandDescriptor("nocampaign", out _)` is
  true: send one `CommanderHelloMessage{Protocol}` to the server on the game connection with
  `manager.Client.Player.Send(hello, Channel.Reliable)` (D-014: the chat command itself is not run, because
  the game's `CmdExecuteCommand` disconnects a sender without a normal `Player`, which a spectator is).
- Server handler `OnHello(INetworkPlayer, CommanderHelloMessage)`: store the connection in the peer set with the
  protocol byte, and send it the current focus (its faction's, or every faction's for a spectator). Drop peers
  that are no longer connected before every send; clear the set on session stop.

**Focus message** (`Source/Commander/CommanderNet.cs`)
- `struct CommanderFocusMessage { byte Protocol; byte Kind; int Revision; float X, Y, Z; float Radius; uint UnitId; string Faction; string Label; string Reason; }`
  — `X, Y, Z` are the `GlobalPosition` floats; `Faction`, `Label` and `Reason` go on the wire with
  `NetworkWriter.WriteString(value, maxLength)` (32, 32 and 48) and come back with `NetworkReader.ReadString(maxLength)`.
  `Protocol = 2` (revision 0 with a faction is a clear for that faction).
- Registration mirrors the game's own messages: `MessagePacker.RegisterMessage<CommanderFocusMessage>()` (public;
  throws `ArgumentException` on an id collision, which we catch and treat as "sync off for this session") and
  `MessageHandler.RegisterHandler<CommanderFocusMessage>(OnFocus, allowUnauthenticated: false)` on the client
  handler while `manager.Client.Active`. The wire format is set by assigning the static `Writer<T>.Write` and
  `Reader<T>.Read` delegates through their internal setters by reflection (the NoJettison/Nooplaser pattern);
  the sender needs the writer, the receiver the reader.
- Server sends one message per registered peer with `player.Send(message, Channel.Reliable)` — never
  `SendToAll` — when the focus changes and as a 10 s heartbeat; `SyncFocus` off or no focus sends nothing.
  A peer in a faction is sent only that faction's message; a spectator peer (faction read from the connection
  at send time) is sent every faction's, each tagged with its `Faction`.
- Client receives only from the server's connection (Mirage authenticates it), validates (protocol equal,
  finite coordinates, radius 100..200000 m, strings within bounds), stores the state per faction name and
  rebuilds the displayed list for `FocusOverlay`: only the local faction's state when in a faction, every
  received state for a spectator. The states are cleared on leaving the mission, on a mission change, and when the
  connection drops.
- Bounds: at most one message per focus change plus one per 10 s per peer; payload under 200 bytes; 33 peers.

**Wire DTO** (`Source/Commander/CommanderFocusState.cs`) — the versioned, validated shape shared by server,
client and tests: `Protocol` (2), `Kind`, `Revision` (0 = the faction has no focus), `GlobalPosition` (x, y, z),
`Radius`, `UnitId`, `Faction` (≤32), `Label`, `Reason`.

## 6. Tests and tooling

- `tests/NoCampaign.Tests/` console runner, `net8.0`, links only the pure files — the same shape as NO Map
  Overhaul's test project: `CommanderFocusTests.cs`, `CommanderFocusStateTests.cs`, `Program.cs` harness.
  Cases: no objectives → null focus; single objective; ties keep the incumbent; hold time; swap margin;
  completed incumbent re-evaluated at once; objective without position excluded; determinism (same inputs,
  same result); reason/label length and ASCII clamps; `CommanderFocusState` validation (protocol, finite
  coordinates, radius bounds, string bounds) and rejection of bad payloads.
- The Mirage message codec itself (writer/reader delegates) is not testable without the game assembly; its
  bounds are mirrored by the `CommanderFocusState` validation the client runs on arrival, which is tested.
- `just test` recipe; plugin csproj excludes `tests/**` (`<Compile Remove="tests/**/*.cs" />`).

## 7. Order of work and checkpoints

1. **Model + tests** (`CommanderFocus*`, `CommanderTuning`, tests, `just test`). Checkpoint: green tests, no
   game code touched.
2. **Service, log only.** Hooks, tick, input gathering, focus changes in `LogOutput.log`. Checkpoint:
   Escalation and Terminal Control show a sensible focus; a free-flight mission produces none; no errors.
3. **AI bias.** Patch + config + logging of every swap. Checkpoint: log shows picks moving into the focus
   and the game's pick kept when the focus has nothing better; `AiTargetBias = 0` leaves the log clean.
4. **Overlay.** Ring and label on full map and minimap, server/host local. Checkpoint: shows and hides
   correctly, isn't interactive, costs nothing when unchanged.
5. **Chat line.** Checkpoint: one line per focus change, none per tick.
6. **Sync — message and handshake.** Register the message and handlers, the `/nocampaign` server command and
   the client's single hello; two-PC host + modded client first. Checkpoint: client draws the same ring and
   label; opposite-faction client sees nothing; vanilla client gets chat only and no unknown-message line in
   the server log; `SyncFocus` off sends nothing.
7. **Vanilla-server and dedicated-server checks.** A modded client on a vanilla server stays quiet (the
   command is not advertised, nothing is sent); a modded dedicated server reaches modded clients and leaves
   vanilla clients alone.
8. **Docs**: README feature line, settings table and the `/nocampaign` command, this file's status, new
   findings in DECISIONS/PLAN.

## 8. Verification in game

- Singleplayer: mission with objectives (Escalation), mission without (free flight).
- Objective completes while it is the focus → focus changes at once and the log says why.
- Save with a focus, load: focus is recomputed within one tick, no stale ring, revision restarts.
- Two PCs, player-hosted: host modded, client modded same faction (sees it), client modded opposite faction
  (sees nothing), client vanilla (chat only, and the server log shows no unknown message id). One of each at
  the same time if possible.
- Modded client on a vanilla host: no "Unknown command" spam, nothing sent, no unknown message on the host.
- Dedicated server with the mod installed: focus shown to modded clients, vanilla clients unaffected.
- Late join: a client joining after several focus changes gets the current focus on hello (and from the
  heartbeat).
- Ring position matches on host and client (floating origin: fly the client far from the host's camera before
  checking the ring is still on the objective).
- Frame cost: nothing per frame when the focus and map are unchanged; evaluate tick under a millisecond.
- Save/load regression: save, delete, load, delete-savegame flows still work with the commander enabled.
- Commander disabled: no patch effect, no overlay, no chat, no sync, logs quiet.

## 9. Risks

| Id | Risk | Mitigation |
| --- | --- | --- |
| R1 | A focus message reaches a peer that has not registered it: Mirage charges error points and disconnects the player when the bucket runs dry | Server only ever sends to peers recorded by the `/nocampaign` handshake, never `SendToAll`; the peer set is wiped on session/mission change and pruned of disconnected players before each send. Verified by a vanilla-client check |
| R2 | `CombatAI.ChooseHQTarget` or `AnalyzeTarget` changes in a game update, or the static scoring races with the game's own candidate cache | Patch is a guarded postfix that never mutates `CombatAI`'s static candidate list and always falls back to the game's answer; re-check with `just inspect` after game updates |
| R3 | Focus flapping makes the AI oscillate and the map flicker | The grand plan (D-021): the focus is pinned to the plan's target for 20 minutes, a finished target replaced at once |
| R4 | Overlay text needs a game font asset; loading TMP fonts from mods breaks | Clone an existing `TextMeshProUGUI` on the map and clear it; never load a font asset from disk |
| R5 | Message id collision: the id is a 16-bit hash of the message type's full name, so another mod could register the same id | `MessagePacker.RegisterMessage<T>()` throws `ArgumentException` on a collision between different types; catch it, log it and leave sync off for that session. Serializer delegates are installed before registration so a throw leaves nothing half-installed |
| R6 | Reading the tracking database while the game edits it (same frame on the server) | Gather inputs on the main thread inside the tick only; copy the few values out; never hold `TrackingInfo` across ticks |
| R7 | Objective without a position, dialogue/wait objectives, or missions with no objectives | Filtered out; a focus needs a position; no candidates → no focus, overlay hidden, patch does nothing |
| R8 | The chat-command name `/nocampaign` collides with another mod's command | `ChatCommands.RegisterServerCommand` refuses a taken name (`CheckNamingCollision`) and returns false; log it and disable the handshake (chat line and local overlay still work) |
| R9 | Mirage's internal message API (`Writer<T>`/`Reader<T>` setters, `MessagePacker`, `MessageHandler`) changes in a game update | The same three calls NoJettison and Nooplaser make; if any throws, log once and leave sync off; re-check with `just inspect Mirage.dll` after game updates |

## 10. Settings added

| Section | Key | Default | Meaning |
| --- | --- | --- | --- |
| Commander | `Enabled` | true | Master switch for the commander slice |
| Commander | `AI target bias` | 0.6 | How strongly AI targets prefer the focus area (0 turns the AI change off) |
| Commander | `Announce in chat` | true | Server chat line on focus change |
| Commander | `Sync focus` | true | Send the focus to modded clients over the game connection |
| Commander | `Show on map` | true | Draw the ring and label |
| Commander | `Plan minutes` | 20 | How long the grand plan is kept before review |
| Commander | `Debug logging` | false | Log candidate scoring and AI swaps |
