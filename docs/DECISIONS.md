# Decisions

Numbered log of choices that shape the campaign mod. Each entry keeps its context so a later change knows what
it would be reversing. New entries go at the bottom.

---

## D-001 Commander scope: a per-faction commander inside NoCampaign

**Date:** 2026-12-22

**Context.** The game has no commander. AI air activity is `FactionHQ.DeployAIAircraft`, which spends the
faction's AI slots on random airframes from the first airbase `SortAirbases` favours, and `CombatAI.ChooseHQTarget`,
which picks whoever scores best on opportunity for that AI unit. "Priorities" exist only as a distance-weighted
average over every objective and every known enemy, identical for all objectives (`FactionHQ.SortAirbases`),
and nothing about any of it reaches players. A separate project (High Command) already exists outside this repo.

**Decision.** The AI commander is built in NoCampaign as a per-faction, server-side brain that picks one
priority focus at a time, biases the game's own AI toward it, and tells players what it is. It does not
replace the game's AI; it steers it. High Command's flight-order layer stays its own project.

**Consequences.** We own focus selection, AI bias, player communication, and the multiplayer sync of focus.
Existing behaviour with the commander off stays byte-identical.

---

## D-002 Player-facing intent is drawn by NoCampaign itself

**Date:** 2026-12-22

**Context.** NO Map Overhaul (installed alongside this mod) already has map and 3D HUD drawing primitives,
Steam sharing, labels and hit-testing. Using it would save the overlay work but would add a cross-mod
dependency, change another repo, and tie our protocol to its `MapShape` model and channel configuration.

**Decision.** The commander's focus is rendered inside NoCampaign. No compile-time or run-time dependency on
NO Map Overhaul; no changes to it. We borrow the techniques it has already proven in game (a nested canvas
parented under `DynamicMap.iconLayer`, positions as global x/z times `DynamicMap.mapDisplayFactor`, sizing by
`1 / mapImage.localScale.x`, refresh on `DynamicMap.onMapChanged` at 10 Hz, and reading a `TextMeshProUGUI`
font from an existing game text instead of loading one) but not its code or assembly.

**Consequences.** We implement a small overlay (one ring, one label) plus our own tiny sync message. If the
two mods should ever exchange data (focus as a drawing on a channel, say), that becomes a separate opt-in
bridge rather than a dependency.

---

## D-003 The server computes focus; clients only display it

**Date:** 2026-12-22

**Context.** Save/load is already server-authoritative. A client's `FactionHQ.trackingDatabase` holds only
what its own side observed, so the same inputs are not available on every machine, and the AI the focus
steers runs on the server alone.

**Decision.** `CommanderService` runs on the server only (player-host or dedicated). Clients never compute
or override focus; they receive a small focus state and draw it. Singleplayer is the same code path (the
player is the server).

**Consequences.** Clients with the mod but a vanilla server see no commander overlay; the design makes that
explicit rather than failing silently.

---

## D-004 Multiplayer from the start: own Steam Messages channel plus a chat line

**Date:** 2026-12-22

**Context.** Options for server-to-client delivery:

- *Mirage custom message.* Decompiled `Mirage.MessageHandler.InvokeHandler` calls `player.SetError(...)` for an
  unregistered message ID, so a modded server sending a custom Mirage message disconnects unmodded clients.
  Rejected (the same finding NO Map Overhaul recorded).
- *Reuse a synced game object.* No existing sync field can carry a focus without corrupting objective data,
  and mods cannot add a `SyncVar` to the game's own behaviours.
- *`ServerChat.SendToAll` only.* Works for every client including vanilla, but carries no geometry and is
  easy to miss.
- *Steam Networking Messages on our own channel.* Proven by NO Map Overhaul in this game; ignores vanilla
  clients entirely.

**Decision.** Do both:

1. **Chat line** through `NuclearOption.ModdingApi.ServerChat.SendToAll` on every focus change. Every
   player, modded or not, hears the commander's intent in words.
2. **Focus state** over our own `SteamNetworkingMessages` channel (own channel id, same-faction checks,
   hello/ack handshake, heartbeat, bounded payload) for same-faction clients that also run NoCampaign, so
   their map shows the same ring and label.

Include the Steam connection-callback ownership guard (as NO Map Overhaul does) and one
`SteamNetworkingUtils.InitRelayNetworkAccess` call at startup; without the guard our sessions can be
accepted by the game's Mirage socket.

**Consequences.** The transport is the most expensive part of slice 1 and needs a two-PC check. The
dedicated-server case (game-server Steam account sending to client accounts) must be verified early; see
[SLICE-01-FOCUS.md](SLICE-01-FOCUS.md) risk R1 for the fallback.

**Part 2 is superseded by [D-009](#d-009-sync-rides-the-games-own-mirage-connection).** Part 1 (the chat line)
stands. The Steam side channel was chosen before checking how the game's own mod network messages are used in
this ecosystem; it is not needed and adds a transport, a guard patch and a handshake for nothing.

---

## D-005 Pure focus model, thin Unity glue, game-free tests

**Date:** 2026-12-22

**Context.** Everything the commander decides is arithmetic over a handful of numbers. Most mod bugs in this
ecosystem come from game glue, not from scoring.

**Decision.** `CommanderFocusModel` takes plain inputs (positions in metres on a two-axis struct, times,
weights) and returns a decision plus the ranked candidates and factor breakdown. No Unity types in the model,
the tuning, or the wire DTO. Game glue only gathers inputs and applies the result. A Unity-free test project
(`tests/NoCampaign.Tests`, console runner linking those files, `just test`) covers the model and the message
validation.

**Consequences.** New `just test` recipe and a second csproj; the plugin csproj must exclude `tests/**`.
Scoring can be tuned and tested without launching the game.

---

## D-006 The only AI change in slice 1 is a target-selection bias

**Date:** 2026-12-22

**Context.** Ways to make AI obey the focus, cheapest first: bias target selection; bias which airbase and
airframe the HQ deploys; give flights their own tasking. Spawn weighting doesn't stop an AI aircraft from
chasing a stray truck across the map, and explicit tasking is a separate project.

**Decision.** One Harmony postfix on the static `CombatAI.ChooseHQTarget(Unit, float, List<WeaponStation>)`.
If the game's pick is inside the focus radius, it stands. Otherwise, candidates inside the focus radius are
scored with the game's own public `CombatAI.AnalyzeTarget` and the best one replaces the pick only when it
reaches a configurable fraction of the game's score. Any exception leaves the game's answer untouched.

**Consequences.** A mod-side rework of target scoring is duplicated logic; a game update to `ChooseHQTarget`
or `AnalyzeTarget` must be re-checked with `just inspect`. The swap decisions are logged so a bad focus is
visible. Spawn weighting is deferred to slice 2.

---

## D-007 Focus is derived state, not saved state

**Date:** 2026-12-22

**Context.** Save/load already restores objectives, units, airbases and factions. A focus saved alongside
them could point at an objective or unit that the restored mission no longer has.

**Decision.** Focus is not written to `savegame_state.json`. After a load the commander resets and evaluates
again within one tick (5 s), and the revision counter starts over. Clients clear their copy on mission change.

**Consequences.** No savegame format bump; nothing in restore code changes.

---

## D-008 Commander graphics are display only

**Date:** 2026-12-22

**Context.** The overlay could be built as an editable drawing (moving, erasing, keeping after mission end).

**Decision.** Focus graphics are read-only and never enter a drawing store or history: no erase, no move, no
recolour, no channel dimming. They are hidden when the commander is off, when there is no focus, and outside a
running mission. Their colour is fixed (amber) and identifies them as command graphics.

**Consequences.** The overlay sits outside the map tools' state entirely; the only shared concern is staying
under the game's unit icons in `DynamicMap.iconLayer`.

---

## D-009 Sync rides the game's own Mirage connection

**Date:** 2026-12-22

**Context.** How NO Map Overhaul shares drawings, checked in its source (`Sharing/`): it opens its *own* Steam
Networking Messages sessions between the players' own Steam accounts on its own channel (`0x4E4D4F`), with a
versioned hello handshake, a wire epoch (mission network id, mission start time, faction id), per-peer nonces and
sequence numbers, snapshots at most twice a second plus a 5 s heartbeat, 15 s silence timeout, quarantine and
receive budgets, and one Harmony patch (`SteamConnectionOwnershipPatch`) that keeps those Steam sessions'
callbacks out of the game's Mirage socket. It does not use the game's connection for drawings at all, and its
design notes say why: the installed Mirage decoder charges an error for a message id it has no handler for.

Checking that penalty: `Mirage.MessageHandler.InvokeHandler` calls `player.SetError(20|60, …)` for an unknown
message id, and `Mirage.NetworkPlayer.SetError` burns tokens from an error bucket; when the bucket is empty
`NetworkServer.ErrorRateLimitReached` **disconnects the player**. So a Mirage message must never reach a peer
that cannot handle it — but to a peer that can, it is the cheapest path there is.

The game's modding ecosystem already does this: NoJettison (`JettisonNet.cs`) and Nooplaser (`Gx5Net.cs`) both
register their own Mirage messages and send them over the game's connection. The mechanics, from the installed
`Mirage.dll`:

- `MessagePacker.GetId<T>()` is `StringHash.GetStableHashCode(typeof(T).FullName) & 0xFFFF` — a 16-bit id derived
  from the type name, not from registration order, so independently built mods agree on it.
- `MessagePacker.RegisterMessage<T>()` is public and throws `ArgumentException` if a *different* type already
  holds that id, which doubles as a collision check.
- `MessageHandler.RegisterHandler<T>(handler, allowUnauthenticated)` is public and installs the handler for that id.
- The wire format is set by assigning the static delegates `Writer<T>.Write` and `Reader<T>.Read` (their setters
  are internal; the two mods set them by reflection). `NetworkWriter.WriteString(value, maxLength)` /
  `NetworkReader.ReadString(maxLength)` bound strings.
- Sending is `INetworkPlayer.Send<T>(message, Channel.Reliable)` (`INetworkPlayer : IMessageSender`), and
  `NetworkServer.SendToAll<T>(msg, authenticatedOnly, excludeLocalPlayer, channel)` for broadcasts.

**Decision.** The commander's focus state travels as a **custom Mirage message on the game's own connection**,
registered and sent exactly as above, addressed only to peers that announced they run the mod (D-010). No Steam
side channel, no connection-ownership patch, no relay warm-up, no separate handshake, nonce, epoch, timeout or
quarantine machinery: the game's session already provides the authenticated, ordered, reliable, connection-bound
channel, and it closes with the connection. The chat line (D-004 part 1) stays. Harmony is used for the AI bias
(D-006) and the overlay hooks, not for the transport.

**Consequences.** Works unchanged on a player host and on a dedicated server (the server sends on its own
connection; no Steam account of ours involved), so risk R1 of the earlier plan disappears. Message ids are
16-bit hashes: a collision with another mod's message type is possible in principle, is detected when
`RegisterMessage<T>` throws, and disables sync for that session rather than corrupting anything. Peers that never
announce themselves get nothing, so unmodified clients never see an unknown id.

---

## D-010 Modded clients announce themselves with a server chat command

**Date:** 2026-12-22

**Context.** A server may only send the focus message (D-009) to peers that can decode it. Options looked at:

- *Nooplaser's `Gx5Hello`*: every modded client sends an unconditional hello message on joining. On a vanilla
  server that is an unknown message id: a log line and error points against the client.
- *Game's chat command API* (`NuclearOption.ModdingApi.ChatCommands`): a server mod registers a command with
  `RegisterServerCommand`; `ChatCommandCollections.RegisterModServerCommand` adds its descriptor to
  `ChatCommandManager.modServerCommandDescriptors`, a `SyncList` that is synced to every client, so clients can
  see which mod server commands the server offers. A client runs one with
  `ChatCommandManager.i.ExecuteCommandLocal(name, args)`, which resolves the command **locally** and only sends
  the `CmdExecuteCommand` ServerRpc when the server actually advertised it; otherwise it just shows "Unknown
  command" on that client. The handler receives `ChatCommandRequest.Sender` (`PlayerHandle`, whose
  `GetInternalPlayer().Owner` is the `INetworkPlayer`). `ChatCommandResult.Ok(null)` shows nothing in chat.

**Decision.** The modded server registers a server chat command (working name `/nocampaign`) when the plugin
loads — before any session starts, so the descriptor is in the synced list when a mission begins. A modded
client, in a mission, sees the descriptor and calls `ExecuteCommandLocal("nocampaign", "<protocol>")` once per
mission. The handler records the `INetworkPlayer` in a peer set together with the protocol the client sent,
returns an empty `Ok`, and the server sends the focus message to those peers only, dropping peers that are no
longer connected. The command is documented in the user guide; a vanilla server never receives anything from
this path.

**Consequences.** No stray message ever reaches a vanilla server or client, and a modded client on a vanilla
server stays quiet. The command appears in every client's `/` autocomplete on a modded server, the only visible
artefact; a distinctive name keeps it clear. The peer set lives in memory for the session and is cleared on
session/mission change.

---

## D-011 Focus coordinates are GlobalPosition, never Unity world positions

**Date:** 2026-12-22

**Context.** Nooplaser's network note: Unity positions are relative to `Datum.origin`, a floating origin each
machine shifts to follow its own camera, so a raw `transform.position` sent from the host lands somewhere else
entirely on a client. The game therefore carries planet-relative `GlobalPosition` (x, y, z floats) over the wire
(`Missile.RpcDetonate`, `GlobalPosition` serializers in `GeneratedNetworkCode`, `Transform.GlobalPosition()`).

**Decision.** Every position the commander computes, stores, sends in the focus message and draws is a
`GlobalPosition`. The message carries its three floats. `FocusOverlay` converts to map space with the global x
and z, the way the map does (`MapPoint` takes east and north in metres).

**Consequences.** Host and clients draw the ring at the same spot regardless of where each machine has moved its
floating origin. A world-space position must never be put on the wire.


---

## D-012 One objective candidate, at its position nearest a friendly launch base

**Date:** 2026-12-22

**Context.** `MissionPosition.GetAllPositionsResults` returns one `PositionResult` per objective *position*, and an
objective can hold several (for example one per target airbase), while the focus model keys candidates by id so the
incumbent can be recognised on the next tick.

**Decision.** The glue keeps one `ObjectiveInput` per objective id, choosing the position nearest our own
launch-capable airbase, and drops the rest before scoring. Airbases are gathered before objectives so that choice
can be made.

**Consequences.** A multi-position objective is one candidate with one ring, and its id is stable across ticks.
If an objective's nearest position changes, the focus point moves but the id stays, so the hold keeps it.

---

## D-013 The chat announcement is a server broadcast with the faction name

**Date:** 2026-12-22

**Context.** Each faction has its own focus, but the public chat API cannot address one faction without holding a
`PlayerHandle`: `ServerChat.SendToPlayer` takes a `PlayerHandle`, whose constructor is internal. `ServerChat.SendToAll`
is the supported entry point and turns into `ChatManager.RpcServerMessage` (a ClientRpc to every client, vanilla ones
included).

**Decision.** Announce with `ServerChat.SendToAll("COMMAND (<faction>): priority <name> - <reason>", false)`, naming
the faction, once per focus change. The reliable, per-faction channel remains the Mirage message, which only reaches
modded clients of that faction.

**Consequences.** Both factions' announcements appear in the same chat scroll; the faction name disambiguates them.
If a per-faction server chat line is wanted later, `ChatManager.RpcTargetServerMessage(player.Owner, …)` can be called
directly per player of the faction instead.

---

## D-014 Display and chat follow the local player: own faction, or every faction for a spectator

**Date:** 2026-12-22

**Context.** In spectator mode the first build showed one faction's ring (whichever HQ happened to be first) while
the chat line went to everyone via `ServerChat.SendToAll`, so a spectator heard both factions and saw one ring.
A spectator in the game is a `SpectatorPlayer` (`BasePlayer`, not `Player`) and `GameManager.GetLocalHQ` is false
for them; a `Player` who has not joined a faction yet has `HQ == null` and behaves the same way for our purposes.

**Decision.**
- **Map:** `CommanderService` keeps a list of displayed states. A player in a faction sees only that faction's
  state; a spectator (no local HQ) sees every faction's state, each labelled with its faction name. The state
  carries the faction name (protocol 2) so a spectator holds one per side.
- **Network:** a peer in a faction receives only its own faction's focus; a spectator peer receives every
  faction's. The faction is read from the connection at send time, so a spectator who joins a faction mid-mission
  stops receiving the other side's without needing a new hello.
- **Chat:** one line per focus change, sent per player with `ChatManager.RpcTargetServerMessage` to that
  faction's players and to spectators; players of another faction do not see it. `ServerChat.SendToAll` is no
  longer used.
- **Announcement:** the client's hello is now a custom `CommanderHelloMessage`, not the chat command. The chat
  command (`/nocampaign`) stays registered only as the synced availability signal: the game's `CmdExecuteCommand`
  disconnects any sender without a normal `Player`, so a spectator running it would be dropped. The hello message
  is safe for spectators because our own server handler reads the faction with `TryGetPlayer<Player>`, which
  simply fails for them.

**Consequences.** A spectator sees both rings (faction-prefixed) and both chat lines; joining a faction narrows
both to that faction. Protocol version is now 2, so a mixed-version pair sends nothing rather than mis-decoding.

---

## D-015 A focus carries up to three subtasks, derived from the same inputs

**Date:** 2026-12-22

**Context.** A focus alone ("priority Feldspar") says nothing about what to do about it. A real high command
splits an objective into tasks: strike the target, suppress the air defence around it, support the troops,
screen the base. The game has no such vocabulary; `FactionHQ` only sorts airbases and spawns aircraft, and
`ObjectiveType` names mission conditions, not tasks.

**Decision.** A pure `CommanderSubtaskModel` derives at most three tasks per focus from the same inputs the
focus is scored from: a strike (`OCA` for a `CaptureAirbase` objective, `STRIKE` otherwise), `SEAD` on the
highest-value air-defence contact within 12 km, `CAS` on enemy ground near the focus or near our own ground
units and ships, and a `DCA` air screen over the nearest launch-capable airbase. A defend focus leads with the
screen. Tasks are ordered by a fixed weight (plus a small strategic-priority bonus), cut to three, and given a
stable id (`sead:<unit>`, `cas:<unit>`, `dca:<base>`, `strike:<focus>`). Enemy contacts are classified from
the game's own data (`definition.roleIdentity.antiAir >= 0.2` is air defence, then ship, ground, air).

Subtasks travel with the focus state (protocol 3), are drawn as smaller rings with a short code label on the
map, are named in the second chat line of a focus change, and are logged. A subtask change inside an unchanged
focus bumps the revision and is republished without a chat line; the focus hold is not reset by it.

**Consequences.** Subtasks change meaning for the AI only once slice 2 tasks flights by them; until then they
are the commander's stated plan and the players' instructions. The weights and 12 km search radius are tuning
defaults (`CommanderTuning`), not yet config keys. A mission with no objectives and no threatened base still
has no focus and so no subtasks.

---

## D-016 SEAD/DEAD targets only surface air defence; enemy aircraft get a CAP task

**Date:** 2026-12-22

**Context.** The first subtask build classified any contact with `roleIdentity.antiAir >= 0.2` as air defence,
and a fighter's air-to-air role is well above that, so an enemy aircraft was labelled "enemy AD" and given a
`SEAD` ring. SEAD/DEAD is a surface mission: it is flown against SAMs, AAA and radar sites, never against
fighters.

**Decision.** Classify by unit type first, role data second: an aircraft is always `Air`; a ground vehicle or
building with `antiAir >= 0.2` is surface air defence; other ground vehicles are `Ground`; ships stay `Ship`.
Enemy aircraft are not dropped: a new `CAP` subtask (combat air patrol, code `CAP`, label "enemy air") is
tasked on the highest-priority enemy aircraft within 12 km of the focus, weighted 0.7 when attacking and 0.8
when defending. Protocol bumps to 4 because a new subtask kind value travels on the wire.

**Consequences.** SEAD rings only ever sit on surface air-defence sites; a fighter contact becomes a CAP ring on
the aircraft. The 3-subtask cap now competes strike, SEAD, CAP, CAS, DCA against each other: with enemies of
every kind around a focus, the strike, SEAD and CAP win.

---

## D-017 OCA only on an enemy airbase, SEIZE on a neutral one; the DCA screen sits where the pressure is

**Date:** 2026-12-22

**Context.** The subtask layer marked any `CaptureAirbase` objective as OCA, so a neutral airbase got an
offensive counter-air task. OCA is flown against a hostile airbase; a neutral field is seized or a landing is
made, not struck. Separately the DCA screen always sat over the launch base nearest the focus, even when the
place needing cover was one of our own convoys or a base further away.

**Decision.**
- The glue reads the capture target's owner from `Airbase.CurrentHQ` (`CaptureAirbaseObjective.Saved.targetAirbases`
  → `FactionRegistry.airbaseLookup`) relative to the scored headquarters and carries it as
  `ObjectiveInput.CaptureTargetOwner` (`Enemy`, `Neutral`, `Own`). `OCA` is tasked only for an enemy airbase;
  a neutral one gets `SEIZE`; one we already own gets no primary task.
- The DCA screen is placed on the friendly asset (airbase, ground vehicle or ship) with the highest enemy
  pressure within the alert radius; only when nothing is under pressure does it fall back to the launch base
  nearest the focus. Its label names that asset.
- Protocol bumps to 5 for the new `SEIZE` subtask kind.

**Consequences.** A capture objective on a neutral field shows `SEIZE Feldspar` instead of `OCA Feldspar`; a
defended objective still shows the strike, and the screen ring can now appear over a convoy or a threatened
base away from the focus. Ownership is read at evaluation time (5 s), so capturing a base changes the task as
soon as `CurrentHQ` syncs.

---

## D-018 Intel per grid square: scout before you strike

**Date:** 2026-12-22

**Context.** The commander ordered a capture of the enemy main base on no current information about what sat
there: the focus model scored objectives by value, pressure, feasibility and distance only, and the subtask
model tasked attacks whether or not the faction had actually seen anything in the target area. The game keeps
a per-faction tracking database (`FactionHQ.trackingDatabase`) with a last-spotted time per contact, and the
map's grid labels (`GridLabels.GetGridPosition`) name 1 km squares; neither was used.

**Decision.**
- The glue summarises the tracking database into one `GridIntelInput` per grid square (freshest contact age,
  contact count) and gives every objective and airbase its grid square label. Contacts carry their own age.
- The focus score gains an `intel` factor: 1 for intel fresher than 5 minutes, sliding to a floor of 0.5 at 30
  minutes; a square with no contact reads the floor. The factor is logged with the other factors, and the
  focus's own intel age is logged (`intel=12s` / `intel=none`).
- Before tasking, the subtask model asks whether there is intel fresh within 30 minutes in the focus square or
  within the 12 km search radius. If not, it tasks one `SCOUT` on the focus's grid square (reason `no intel`
  or `stale intel`), keeps only the defensive screen, and issues no attack task. Contacts older than 30
  minutes are never picked as a SEAD/CAP/CAS target.
- Protocol bumps to 6 for the new `SCOUT` kind.

**Consequences.** An unscouted objective shows `SCOUT Aa12` instead of a strike; once a contact is seen in or
near the area, the normal tasks appear. Thresholds (`FreshIntelSeconds` 300, `MaxIntelAgeSeconds` 1800,
`ScoutRadius` 1500, `IntelFloor` 0.5) are tuning defaults, not config keys yet. The scout itself is stated
intent only in this slice: no AI flight is yet told to go and look (slice 2).

---

## D-019 Escalation awareness and the five pre-strategic preparations

**Date:** 2026-12-22

**Context.** The game escalates by faction score against `MissionManager.tacticalThreshold` and
`strategicThreshold`; crossing strategic clears strategic nuclear weapons and the enemy's TBM launchers
("HLT TBM Launcher", "HLT Nuclear TBM Launcher") open fire automatically. The commander had no idea of any of
this: it scored objectives and enemies with no notion of the war's escalation state, and its subtasks were
always the same three focus tasks.

**Decision.**
- The glue reads the escalation score and both thresholds into `CommanderInputs.Escalation`; the focus logs the
  phase (`escalation=tactical(50/100)`) and the state sent to clients carries `StrategicReached`.
- A pure `CommanderPrepModel` builds up to five **preparations** before the strategic threshold, one per kind,
  ordered by a fixed weight scaled by `1 + 0.5 × progress`: `AD` (cover a key location with our own surface
  air defence — Boltstrike, StratoLance), `DEAD` (kill fresh enemy air defence near the focus), `SCOUT` (scout
  an objective square with no fresh intel), `ABL` (kill enemy airborne-laser aircraft) and `TBM` (kill enemy
  TBM launchers). At or past the strategic threshold the list is cleared and one chat line announces nuclear
  release.
- Enemy classification grows two kinds: an aircraft with an energy weapon is `LaserAir` (a Mercator with the
  laser fit, or a Medusa), a ground vehicle whose name or weapon mentions TBM/Piledriver is `TbmLauncher`. Own
  surface air-defence units are gathered separately (`OwnAirDefence`) so coverage can be checked: a key
  location is covered when one of ours is within 25 km.
- Preparations travel with the focus state (protocol 7), draw as cyan rings with a code label, are logged and
  announced (`prep` chat line, at most once per 60 s on a prep-only change).

**Consequences.** Before nuclear release the map shows cyan preparation markers next to the amber focus and
subtasks; after it, they disappear and the release is announced once. Everything is still stated intent:
the AI does not yet act on `AD`, `ABL` or `TBM` tasks (slice 2 tasking), and the escalation thresholds are
read per mission, so a mission with no thresholds set simply never reaches the strategic phase.

---

## D-020 Preparations continue past the strategic threshold; a spent TBM launcher drops to 0.6

**Date:** 2026-12-22

**Context.** D-019 cleared the whole preparation list the moment the strategic threshold was reached. In
practice the enemy TBM launchers fire at that threshold and are then out of missiles, while the air-defence
screen and the other preparations still matter; and the escalation boost (`1 + 0.5 × progress`) should no
longer inflate anything once the threshold is behind us.

**Decision.** The preparation list is no longer cleared at the strategic threshold. The escalation boost
applies only before it (`StrategicReached` forces boost 1). The glue remembers when the threshold was
crossed (`CommanderService.strategicSince`, reset on mission change/end) and fills
`EscalationInput.SecondsSinceStrategic`; once more than `TbmSpentAfterSeconds` (300) has passed,
`CommanderPrepModel` scores a TBM launcher preparation at `TbmSpentScore` (0.6) with the reason
`TBM spent` instead of 0.95 `kill the TBM launchers`. It remains in the list, just outranked.

**Consequences.** After nuclear release the map keeps showing cyan preparations; the TBM ring stays but
its 0.6 score puts it below the other preparations, so at the five-preparation cap it is the first to fall
off the list. The crossover time is approximate to the 5 s evaluation tick.

---

## D-021 A grand plan set at the start, held 20 minutes, pins the focus

**Date:** 2026-12-22

**Context.** In Escalation on Heartland the focus flip-flopped between two bases: the 60 s hold and 1.25
swap margin let any two candidates whose scores crossed swap places, and both were rescored every 5 s. The
commander had no memory of a plan, so every tick re-argued the same question.

**Decision.** A pure `CommanderPlanModel` chooses a **grand plan** when there is none or the previous one is
due for review: the target is the highest-ranked *objective* candidate (a defend candidate is a reaction, not
a plan); the attack line is the nearest launch-capable airbase to it; the anchor to hold is the own airbase
under the most enemy pressure, falling back to the attack base. The plan is kept for `PlanSeconds`
(20 minutes, config `Plan minutes`) while its target is still a live candidate; a finished target replaces it
at once. While a plan exists its target is **the focus** — the old hold/swap path is gone (HoldSeconds and
SwapMargin are removed, and with them the flip-flop). The plan travels with the focus state (protocol 8),
is logged (`plan=[… from …, hold …]`), announced once per plan (`COMMAND (faction): plan - take … from …,
hold …`), and drawn as small green `ATTACK`/`HOLD` rings. Threats are still answered by subtasks (DCA, CAP,
CAS) and preparations, and the DCA screen falls back to the anchor base when nothing is under pressure.

**Consequences.** The main goal is stable for the whole plan window; a base under attack no longer takes the
focus over — it gets a DCA/CAS subtask instead. A mission with no objectives plans on the top defend
candidate. `TiesPreferTheIncumbent` now holds through the plan, not the old hold timer.

---

## D-022 A reached target ends the plan at once, on the objective-complete event

**Date:** 2026-12-22

**Context.** D-021 holds the grand plan for `PlanSeconds` (20 minutes) while its target is a live candidate.
A target can be reached well inside that window: a base captured five minutes in, or a TBM launcher site's
destroy objective completed after twelve. Waiting the rest of the twenty minutes would leave the focus on a
target that no longer exists.

**Decision.** The 20 minutes are a maximum, not a minimum. `CommanderPlanModel.Choose` already replaces a plan
whose target is no longer among the ranked candidates; the service now also hooks
`MissionManager.onObjectiveComplete` (a `SafeEvent<Objective>`, re-registered whenever the mission manager is
replaced; `Reset` clears the reference) and sets the evaluation due time to now, so the replan happens on the
same or next frame instead of at the next 5 s tick. When the target disappears with nothing else to plan, the
plan and focus go null.

**Consequences.** Reaching the target early replans immediately and announces the new plan; a target that
merely stops being a candidate for another reason (a threat that lifted) replans within the normal 5 s tick.
The objective hook is server-side only, like the evaluation.

---

## D-023 A five-minute opening grace period before the commander plans and commands

**Date:** 2026-12-22

**Context.** The commander planned and started commanding from the first tick of a mission, before units had
spawned and the front had formed: the first plan was set on an empty battlefield.

**Decision.** `CommanderTuning.GraceSeconds = 300` (config `Commander → Grace minutes`, 0 turns it off). The
service reads the mission's own clock (`MissionManager.MissionTime`) and returns early from `ServerTick` while
it is inside the grace: no evaluation, so no plan, focus, subtasks, preparations, chat line, sync message or
AI target bias. `nextEvaluate` is kept at "now" during the grace so the first evaluation fires the moment it
ends. A fallback clock (`now - missionStartedAt`) covers a manager that is not ready yet. Because a loaded
savegame continues its mission time, it skips the grace and plans at once.

**Consequences.** Nothing commander-related happens for the first five minutes of mission time; a spectator
sees no rings either. The grace only affects the commander, not the game's own AI.

---

## D-024 Save/load: repair registration and late-spawned player aircraft

**Date:** 2026-12-22

**Context.** Two savegame bugs: (1) the M12 Jackknife (a `Repairer` vehicle) did not repair damaged buildings after a
load; (2) a host spawning into a player-controlled aircraft in flight got the wrong speed, stalled and crashed.

**Causes.** (1) `FactionHQ.unitsNeedingRepair` is a server-side list the repair vehicle searches
(`Repairer.SearchForRepair` → `FactionHQ.TryGetUnitNeedingRepair`); the game fills it from
`Building.Building_OnPartDamage` → `NotifyNeedsRepair`. Our restore set `Building.needsRepair` directly and never
registered the building, so the repairer never saw it. (2) A player-controlled `SavedAircraft` is not spawned at
mission start: `Spawner` queues it (`pendingPlayerControlled`) and spawns it when a player takes it, with initial
velocity `startingSpeed × forward` (`Spawner.TrySpawnAircraft`). We never captured `startingSpeed`, and for a
built-in (mission-placed) aircraft we also skipped updating its snapshot position — the aircraft thus spawned
mid-air at zero speed and crashed. When the spawn happened after `OnMissionStarted`'s restore (a late-joining
host/player), the runtime `UnitState` (velocity, HP, ammo) was never applied to it either.

**Decision.** (1) In `ApplyUnitState`'s building branch, after restoring `needsRepair`, call
`NetworkHQ.NotifyNeedsRepair` (or `NotifyRepaired`) so the HQ list matches the restored damage, and backdate the
private `timeLastDamaged` field by 31 s so `Building.IsRepairable()` doesn't make the Jackknife wait out the 30 s
"recently damaged" grace after a load. (2) Capture `SavedAircraft.startingSpeed` from the live forward speed
(dot of `rb.linearVelocity` and `transform.forward`, clamped ≥ 0) and update the snapshot position/rotation for a
player-controlled aircraft even when it is built-in. Also: states of aircraft that were not in the scene at restore
are kept in `lateUnitStates` and applied (once, consumed) by a Harmony postfix on
`Spawner.TrySpawnPlayerControlled` (`SaveGamePatches.PlayerAircraftSpawnPatch` → `SaveGameManager.ApplyLateSpawnedUnit`).

**Consequences.** Restored damaged buildings appear on the faction's repair list at once and the Jackknife repairs
them. Player aircraft spawn at the saved place and at the saved forward speed, and (when they spawn late) get
their saved HP, ammo, flares, gear and ignition. The snapshot JSON of a player-controlled aircraft now carries its
last live position and speed, which is what the spawner uses; AI aircraft that spawn at mission start are still
repositioned by the runtime state as before. `lateUnitStates` is cleared on the next mission set.

---

## D-025 Airborne-laser (ABL) targets carry a real Laser weapon; heavy bombers are priority CAP targets

**Date:** 2026-12-22

**Context.** `EnemyClass.LaserAir` was decided by `WeaponInfo.energy`, an "energy weapon" flag. Other airborne
gear draws on the aircraft's power supply too (jamming pods, radar), so an AB-4 Alkyon — a heavy bomber with
electronic-warfare gear, no laser — was classified as an airborne laser and given an `ABL` preparation. The
Darkreach and the Alkyon are heavy bombers and belong to air (CAP) targeting.

**Decision.** `HasLaserWeapon` checks for an actual `Laser` weapon component on the spawned weapons of a station
(falling back to the weapon prefab), not the `energy` flag. Only a Medusa or a laser-fitted Mercator is
`LaserAir`; every other aircraft is `Air`. CAP now weights an air target's strategic value twice as heavily as
its distance (`AirPriorityWeight = 2`) and its task score adds `0.15 × strategic priority`, so heavy bombers such
as the Darkreach and the Alkyon are chosen first for CAP even when a fighter is nearer the focus.

**Consequences.** The Alkyon and Darkreach no longer get `ABL`; they get `CAP` and outrank fighters in it. The
`ABL` preparation remains for real airborne lasers.

---

## D-026 Flight tasking: the commander launches AI flights for Scout, TBM hunt and ABL hunt

**Date:** 2026-12-22

**Context.** Everything the commander said was still only intent: the one AI hook was the focus-area target
bias. Slice 2 is to make the AI act on its tasks. The cheapest useful increment is the three tasks that
need an aircraft with a specific loadout: scouting (recon missiles can look far beyond the aircraft), hunting
enemy TBM launchers (ground attack), and hunting enemy airborne-laser aircraft (a fighter with both short
and long range A2A).

**Decision.**
- `CommanderAirModel` (pure, unit-tested) picks the cheapest aircraft that can do the task and its loadout,
  from role counts built out of `StandardLoadouts`: scanner rounds for Scout, ground-attack rounds for
  HuntTbm, both short- and long-range A2A for HuntAbl. Loadout strength is only a tie-breaker.
- `CommanderAirService` (server) takes the best Scout/TBM/ABL task on the focus, obeys one-flight-per-kind,
  two-flights-per-faction and a 90 s per-kind cooldown, spawns the aircraft at the nearest airbase that can
  take it with the chosen loadout (reserve airframe or faction funds), and adopts it on `RegisterFactionUnit`.
  A flight works its area for 15 minutes; a scout returns when its recon missiles are gone.
- `CommanderFlightPatches` hooks `CombatAI.ChooseHQTarget` (prefix: a flight attacks only the task's own kind
  inside its area; a scout never attacks), `AIPilotCombatModes.NoTarget` (holds over the area),
  `AIPilotCombatModes.RunAttackMode` (destination clamped to the area), `FactionHQ.RegisterFactionUnit` and
  `Unit.DisableUnit`. Applied by name so a missing method only logs.
- A scout fires its recon missiles from the server with `WeaponStation.LaunchMount` around its area.

**Consequences.** The commander now sends aircraft for its three preparation tasks and the chat/log say so.
Still open for slice 2: SEAD/OCA/STRIKE/DCA/CAP flight tasking, spawn weighting (`DeployAIAircraft`), and the
map showing the flight itself. `MapPos` gained `Up` (global altitude) so a flight area can be placed at the
right height; it is server-side only and not sent on the wire (the wire keeps X/Z for display).

---

## D-027 A scout takes a stand-off recon picture before it overflies the area

**Date:** 2026-12-22

**Context.** D-026 had the scout fly straight to the grid square and fire its recon missiles from over the
area. The Eyeball Mk.II reaches about 20 km, so there is no reason to commit the aircraft over an unknown area
before looking at it.

**Decision.** `CommanderAirModel` gained the stand-off geometry (pure, unit-tested):
`ScoutStandOffMeters = 20000`, `ScoutStandOffMargin = 2000`, `ScoutStandOffSettleSeconds = 30`,
`StandOffPoint` (on the line out from the area centre at the stand-off distance, north when the aircraft is
on the centre), `AtStandOff` (at that range ± margin) and `ShouldOverpass` (shot fired and settle elapsed). A
scout flight now runs in two phases: it holds at the stand-off point, fires one recon missile at the centre
when in range, keeps station for the settle wait, then commits to the overpass and fires the rest over the
area. The hold point is the stand-off point until the overpass starts; the area destination clamp is off in
the stand-off phase.

**Consequences.** The first picture of a square arrives before the aircraft is near anything; the overpass
only happens after that. The 20 km / 2 km / 30 s values are model constants, not config keys yet.

---

## D-028 Slice 2, second increment: SEAD, Strike, CAP and DCA flights

**Date:** 2026-12-22

**Context.** D-026 launched flights only for the three preparation tasks (Scout, TBM, ABL). The focus's
subtasks named the rest — SEAD on surface air defence, OCA/SEIZE/STRIKE on the objective, CAP on enemy
aircraft, DCA over a screened base — but nothing sent an aircraft for them.

**Decision.** `FlightTaskKind` gained `Sead`, `Strike`, `Cap`, `Dca`. `CommanderAirModel` counts
anti-radar ordnance (`effectiveness.antiRadar >= 0.3`) and fits: SEAD needs anti-radar missiles, Strike
needs ground-attack ordnance, CAP and DCA need any air-to-air missile (CAP scores long-range rounds a little
higher). `CommanderAirService.PickTask` now also maps the subtasks (SEAD, OCA/SEIZE/STRIKE -> Strike, CAP,
DCA) and the `DEAD` preparation -> SEAD; a CAP/DCA flight holds in an area of at least 8 km. Each flight
attacks only the class its task names (`WantedTarget`: air defence, aircraft, or surface units at the
objective). The focus-bias postfix (`CommanderTargetPatch`) now leaves aircraft on a commander flight alone,
so it cannot pull a flight off its task's targets. The per-faction flight cap went from 2 to 3, cooldown and
durations unchanged.

**Consequences.** Every subtask the commander shows now has an aircraft flying it, except the defensive
`DCA` which is a screen over the named base. A CAP flight's area is where its target was at launch; it does
not chase. Spawn weighting (`DeployAIAircraft`/`SortAirbases`) is still open.

---

## D-029 A SEAD flight needs both anti-radar missiles and an active/offensive jammer

**Date:** 2026-12-22

**Context.** D-028 fitted the SEAD task with any loadout that carried anti-radiation missiles. SEAD is flown
with both halves: the jammer blinds the radar while the anti-radar missile kills it, and the game's own AI
only uses its `Jammer` attack mode when `WeaponInfo.jammer` is set on the current weapon.

**Decision.** `AirLoadoutOption` gained `JammerCount`/`JammerPower`, counted in `Describe` from
`WeaponInfo.jammer` (the active/offensive jamming pod). `CommanderAirModel.Fits(FlightTaskKind.Sead, …)`
now requires `AntiRadarCount > 0 && JammerCount > 0`; the SEAD score sums both powers as its tie-breaker and
the reason names both (`anti-radar x2, jammer x1`).

**Consequences.** An aircraft with only ARAD or only a jammer no longer flies SEAD; the cheapest aircraft with
both is sent. The game's own `AttackMode.Jammer` handles the jamming once the flight is on a radar target.

---

## D-030 Spawn weighting: plan base order and task-fitting airframes for the faction's own AI deployments

**Date:** 2026-12-22

**Context.** The game's `FactionHQ.DeployAIAircraft` shuffles `Encyclopedia.i.aircraft` and spawns the first
airframe with supply above the reserve threshold, with a random standard loadout, from the first base
`SortAirbases` ranks by closeness. The commander's grand plan (attack-line base, anchor base) and its current
task had no effect on what the HQ itself puts in the air.

**Decision.** `CommanderSpawnPatch` (config `Commander → Spawn weighting`, default on):
- postfix `FactionHQ.SortAirbases`: boost the plan's attack-line base priority ×1.6 and the anchor base ×1.3
  (floor 1 when the game scored 0), re-sort;
- prefix `FactionHQ.DeployAIAircraft`: with a free AI slot (the game's own limit arithmetic, computed from the
  private `activeAIAircraft` count) and an actionable task on the focus, the commander deploys one aircraft
  itself: an in-stock airframe with a standard loadout that fits the task (`CommanderAirModel.Fits`, never a
  cargo loadout, `AllowedByHQ` respected, default loadout as a fallback), at the first base in the plan order
  that `CanSpawnAircraft`. When it spawned one it returns false to skip the game's random pick; otherwise the
  game's own deployment runs unchanged.

**Consequences.** With the commander on, the HQ's AI aircraft come from the plan's base and fit the current
task; with the weighting off, or any error, nothing changes. `DeployVehicles`, depots and factories are not
weighted. The hooks are applied by name: a renamed game method logs once and turns that part off.

---

## D-031 3D HUD callout and debug view, both per client

**Date:** 2026-12-22

**Context.** Slice 2's remaining polish: show the focus in the 3D HUD (the game's only HUD from 0.35) and give a
debug list of the commander's state and ranking. Both are display preferences a player should be able to turn
on or off for themselves, independently of the server's decisions.

**Decision.** Two per-client config entries under `Commander`:
- `HUD callout` (default on): `FocusHudCallout` clones the style of the game's 3D HUD text
  (`PhysicalAirbaseOverlay.runwayLabel`, else `PhysicalHMDCenter.targetInfo`), creates a `TextMeshPro` on
  `PhysicalHMDCenter` and each frame projects the focus to the screen
  (`Camera.WorldToScreenPoint`) and places the text with `Camera.ScreenToCollimatedLocal` at
  `PhysicalHUDRoot.CollimationDistance`. It shows the local faction's focus (a spectator: first displayed
  side, faction-prefixed), says `NUCLEAR RELEASE` after the strategic threshold, and hides off screen, behind
  the camera, on the 2D HUD or without a focus. The focus state now carries the focus's global altitude in
  `Y` (already on the wire) so the 3D label lands on the point.
- `Debug view` (default off): `CommanderDebugView` draws a small IMGUI list of the displayed state, subtasks,
  preparations and plan, plus the ranked candidates with their factors on the server (stored per faction in
  `CommanderService.RankedLines`).

The wording is in the pure, unit-tested `CommanderHudText`. Because the settings are per-client config, a
player can have the callout without the debug view, or the other way round, and a client on a vanilla/other
server simply has nothing to show.

**Consequences.** The map overlay (`Show on map`) and the HUD callout are separate switches. IMGUI needs
`UnityEngine.IMGUIModule`, now referenced by the csproj. The 2D canvas HUD gets no callout (it is hidden in
0.35); the debug view shows the server's ranking only on the server.

---

## D-032 Performance pass: no per-frame allocations, no per-event IMGUI work, no reflection in per-step hooks

**Date:** 2026-12-22

**Context.** A player reported the game's own `PlayerLoopPerformanceTracker` warning (an Update/FixedUpdate/LateUpdate
pass over 100 ms) and visible lag. The commander work had several per-frame costs: the map overlay rebuilt its
label strings on every `onMapChanged` refresh (10 Hz, and every frame while the map is panned) and destroyed and
recreated markers (each creation walked every loaded object for the HUD font) whenever the task count changed;
the 3D HUD callout built its text every frame; the debug view (IMGUI, called for every event, not just once a
frame) rebuilt its whole line list on each call; the flight patches read private fields with
`FieldInfo.GetValue` for every AI aircraft on every fixed step; the spawn weighting re-walked every standard
loadout's mounts on each 5 s tick; and classifying a unit (to find lasers/TBM launchers) inspected its stations
with `GetComponent` for every contact, per flight, per target pick.

**Decision.** A focused pass, no behaviour change:
- `FocusOverlay`: specs (and their strings) are rebuilt only when `CommanderService.DisplayedVersion` changes;
  the geometry pass runs on every map refresh with no allocations; markers are pooled (shrink hides, only
  `Detach` destroys); the HUD style is cached once (its lookup uses `Resources.FindObjectsOfTypeAll`).
- `FocusHudCallout`: the callout text is rebuilt only when the shown focus (revision, faction, label, reason,
  strategic flag) changes; the borrowed 3D HUD style is cached.
- `CommanderDebugView`: lines are cached by (displayed version, ranked version, server) and drawn only on the
  IMGUI `Repaint` event with `GUI.Label` in fixed rects (no `GUILayout`). `CommanderService` only builds the
  ranked debug lines while `Debug view` is on and exposes `RankedVersion`.
- `CommanderFlightPatches`: `AccessTools.FieldRefAccess` compiled accessors instead of `FieldInfo.GetValue`,
  and the `NoTarget`/`RunAttackMode` postfixes return at once while `CommanderAirService.AnyFlights` is false.
- `CommanderAirService.DescribeCached` caches a loadout's role counts (used by the spawn weighting every tick);
  `CommanderService.ClassOf` answers from a per-evaluation cache filled while gathering enemies.

**Consequences.** Per-frame commander work is a handful of static reads and reference compares; per-map-refresh
work is transform writes only when values change. Anything that still allocates runs at the 5 s evaluation or
on a state change. The debug view is cheap enough to leave on.

---

## D-033 Interference with No Pilot Plus (ki.nopilotplus) and what we do about it

**Date:** 2026-12-23

**Context.** No Pilot Plus (NPP) gives every AI pilot better tactics and mission profiles (`cap`, `sweep`,
`intercept`, `escort`, `sead`, `strike`, `cas`, `antiship`, inferred from the loadout or set in
`NoPilotPlus/missions.txt`), server-side only. Both mods hook the stock combat AI, so we read its sources to
check the overlap.

What NPP hooks that touches the commander:
- `AIPilotCombatModes.AssessHQTargets` **postfix** (`Orders`): for skilled AI (`skill >= 0.8` by default) with a
  profile that prefers targets (all except `fighter`/`sweep`), it replaces the chosen target with its own
  profile-weighted pick. It runs **after** our `CombatAI.ChooseHQTarget` postfix (the focus bias) and after our
  commander-flight prefix, so it wins. Commander flights spawn with `skill = 1`, so they count as skilled.
- `AIPilotCombatModes.RunEvadeMode` **postfix** (`Orders`, `Defence`): steers an active profiled aircraft that has
  **no target** toward its profile's own point (CAP orbit, sweep vector, SEAD radar, …), overwriting the evade
  destination — i.e. the flight's steer target every fixed step.
- `AIPilotCombatModes.RunAttackMode` / `ChooseCombatMode` **prefix** (`FlightPatches.HoldAttackPrefix`): skips the
  stock attack while a formation is holding. Ours on `RunAttackMode` is a postfix (area clamp), so at worst the
  clamp is skipped while holding — harmless.
- `MissionManager.SetMission` postfix (resets its caches) — independent of ours.
- NPP does **not** hook `FactionHQ.SortAirbases`, `FactionHQ.DeployAIAircraft`, `CombatAI.ChooseHQTarget`,
  `Unit.DisableUnit` or `FactionHQ.RegisterFactionUnit`, so spawn weighting and flight adoption don't clash.

**Decision.**
- `CommanderFlightPatches` adds a last-priority (`Priority.Last`) postfix on `AIPilotCombatModes.AssessHQTargets`
  that re-asserts the commander flight's own target (the state's `currentTarget`, weapon info, tracking,
  `targetSearchResults` and the weapon manager's target list) after any other mod's override. For a scout that
  means no target again.
- Another last-priority postfix on `RunEvadeMode` re-points a commander flight that is in plain cruise (no
  missile alerts, evade mode None) and has no target back to its hold point (the stand-off point or the area
  centre), undoing NPP's profile steering for our flights. While the stock AI is evading, or the flight is
  attacking a target, nothing is touched, so NPP's defensive manoeuvres and the stock attack run stand.
- Everything is gated by `CommanderAirService.AnyFlights`, so with no commander flights both postfixes cost a
  static read.

**Consequences (known, accepted interactions).** *(The first bullet was superseded by D-034: NPP now weights its
profile picks by the focus area for aircraft the commander did not task.)*
- With NPP installed, **the focus-area bias no longer applies to skilled (≥0.8) AI aircraft with a target-preferring
  profile**: NPP's profile targeting wins for them. The bias still applies to unskilled AI and to `fighter`/`sweep`
  profiles.
- NPP's tactics (energy fighting, missile defence, formation, retreat) still apply to commander flights, as to
  every AI aircraft; that is complementary and intended.
- A commander flight whose mission profile NPP is told to fly (via `missions.txt`) may be steered by NPP's own
  CAP orbit when it has a target beyond its cap range (NPP's `TrySteer` for `cap`); the common inferred profiles
  do not orbit.

## D-034 Commander API for No Pilot Plus; the boundary is enforced on both sides

**Date:** 2026-12-23

**Context.** D-033 made the commander's flights safe from No Pilot Plus (NPP) with last-priority postfixes, but the
review of NPP's later phases found interference beyond those two hooks:
- NPP's mission-profile target pick ran for every skilled AI aircraft, so the focus-area bias (`ChooseHQTarget`
  postfix) no longer steered any skilled (≥0.8) aircraft with a target-preferring profile.
- NPP's hunt started air-to-air fights when the stock target was not an aircraft (a bandit merely ahead inside 4 km,
  100°), and its crank and offensive post-stall manoeuvres could pull a ground-task aircraft off its task; its
  retreat turned a Winchester flight around regardless of the commander's task; its formation hold used a skipping
  prefix on `RunAttackMode`/`ChooseCombatMode` which also skips postfixes (our area clamp) while holding.
- NPP steered profiled aircraft with no target toward inferred points too, not only `missions.txt` ones.

**Decision.**
- Add `NoCampaign.NoCampaignApi` (`Source/Commander/NoCampaignApi.cs`, docs/INTEROP.md): a public, read-only,
  versioned API — `CommanderActive`, `AnyFlight`, `IsFlight`, `TryGetTaskArea`, `TryGetFocusArea`.
- NPP discovers it by reflection (`Interop.cs`, soft dependency, fails open, `[Tactics] RespectExternalTasking`
  default on) and defers: a commander flight keeps its target, steering and retirement; only an immediate threat is
  fought when the assigned target is not an aircraft; crank/post-stall need an air-to-air target; riposte missiles
  on a ground task are self-defence only; retreat only on emergency fuel; the formation hold only pauses the stock
  attack with no target and breaks on assignment.
- NPP weights its profile target pick by the focus area for aircraft the commander did not task (x2 inside, x0.5
  outside), which restores the plan's influence on skilled AI.
- The D-033 last-priority postfixes stay as a safety net (they become no-ops for NPP-guided flights).

**Consequences.**
- The boundary: **the commander owns strategy** (what launches, where, against which class, when to retire);
  **NPP owns the tactics** (how the pilots fly and fight whatever they were given). NPP's tactics now apply to every
  AI aircraft, commander flights included, without changing their task.
- The focus-area bias applies again to skilled AI: NPP's pick is weighted inside the focus, not replacing the bias.
- With the NoCampaign API absent or renamed, NPP logs once and reverts to its own targeting/steering (the D-033
  postfixes still protect the commander's flights).
- `missions.txt` remains the mission author's override for AI the commander did not launch.
- Verified against No Pilot Plus commit `561ae52`: its `Interop.cs` resolves `IsFlight(Aircraft)`,
  `TryGetTaskArea(Aircraft, out GlobalPosition, out float)` and `TryGetFocusArea(Unit, out GlobalPosition, out float)`
  by reflection, and our built `NoCampaign.dll` carries them with those exact signatures (see
  [INTEROP.md](INTEROP.md)). `CommanderActive` now also requires a running mission and `TryGetTaskArea` returns false
  for a flight the commander has told to go home (its task is over).

## D-035 Never focus or task an airbase we already own

**Date:** 2026-12-28

**Context.** D-017 stopped `OCA` on our own airbase in the subtask layer, but the focus model still scored every
live objective: a `CaptureAirbase` objective whose target airbase is already ours became the focus and the plan
target (`take <own base>`), and the scout preparation could be sent to its square. A multi-airbase capture
objective could also pick our own airbase as its point because D-012 chose the position nearest our launch base.

**Decision.** An objective on an airbase we already own is never a target:
- `ObjectiveInput.TargetsOwnAirbase` is true for a `CaptureAirbase` objective whose `CaptureTargetOwner` is
  `Own`; `CommanderFocusModel.ScoreObjective` skips it and `CommanderPrepModel.AddScout` never scouts it.
- `GatherObjectives` resolves ownership per objective position and skips our own airbases before choosing the
  objective's point, so a multi-airbase capture objective points at an enemy or neutral field instead.

**Consequences.** Own airbases no longer appear as focus/plan targets or scout prep, and the attack tasks
(OCA/STRIKE) only ever point at enemy (or neutral for `SEIZE`) territory. A neutral base still gets `SEIZE`.

---

## D-036 The commander pays marginal cost, keeps the player reserve, and falls through to an affordable task

**Date:** 2026-12-28

**Context.** The commander exhausted a faction's funds early in a mission: `CommanderAirService.Launch` bought an
airframe whenever `GetUnitSupply(definition) <= 0`, `CanObtain` was only "supply or funds", and
`CommanderAirModel.Choose` ranked by list price alone, so it would **buy** the cheapest fitting type even when a
more expensive one sat free in stock. It also flew stock down to zero, taking the airframes the game keeps for
players (`reserveAirframes + players × extraReservesPerPlayer`), and when the top task could not be flown it
silently did nothing. `CommanderSpawnPatch` made it worse on the other side: for `DeployAIAircraft` it walked
`Encyclopedia.i.aircraft` in fleet order and spawned the **first** in-stock airframe with a fitting loadout, so a
premium airframe the mission supplied was thrown into the air for the first task of the match.

**Decision.**
- `AircraftOption.InStock`: true when the faction holds an airframe **above its player reserve** (the same
  arithmetic the game's `DeployAIAircraft` uses). `CommanderAirModel.Score` adds `InStockBonus = 20` to the cost
  term for it — more than the whole cost range (`2000 / (Cost + 200) ≤ 10`) — so any in-stock airframe beats any
  purchase, and among in-stock airframes the list price still orders them (cheaper airframe first) before the
  loadout tie-break.
- `CommanderAirService.BuildOptions` lists only what the faction can get: in stock above the reserve (`InStock`,
  free) or affordable with `factionFunds` (a purchase at `definition.value`). An airframe with stock at or below
  the reserve is not used from stock; it can only be bought, which adds one and lets the spawn take it, so the
  reserve and the stock count stay unchanged. `Rollback` still refunds a failed purchase.
- `PickTask` became `PickTasks` (every actionable task, highest score first, ties in gathering order). The server
  tick walks it, skipping kinds already flying or cooling down, and launches the first one that succeeds: a task
  nothing in stock or affordable can fly falls through to the next. `Launch` returns whether it spawned.
- `CommanderSpawnPatch.DeployAIAircraft` now uses the same choice over in-stock airframes only
  (`CommanderAirService.InStockFor`: the `CommanderAirModel.Choose` order, cheapest fitting airframe first) and
  tries the tasks best first, one try per kind. It still never buys and never touches the reserve.
- The launch log says `(from stock)` or `(bought)`; with `Debug logging` on, a task that cannot be flown logs why
  at most once a minute per faction (`NoteBlocked`).

**Consequences.** An in-stock airframe is always flown before any purchase, and the cheapest one that fits the
task is the one sent; player reserves are never consumed; a premium airframe the mission supplied is no longer
auto-deployed for the first task. `CommanderAirService.DescribeCached` lost its only caller and was removed;
`CommanderSpawnPatch`'s own loadout picker (`PickLoadout`/`FitScore`/`HasCargo`/`SafeAllowed`) is gone with it,
so the commander's catalogue (`StandardLoadouts`, `AllowedByHQ`) is the single place a loadout is chosen.
Not in this slice: the spendable-budget limit itself (see D-037) — funds are still only limited by what the
faction has.

---

## D-037 Budget direction for the next slice: a spending limit on the shared funds

**Date:** 2026-12-28

**Context.** D-036 stops the commander buying when stock can do the job, but a faction with empty stock and full
funds can still spend the treasury on premium airframes at the start of a mission. The intended fix is a
"spendable budget per plan" ceiling, scaled by mission time and escalation.

**Decision (recorded now, not implemented yet).**
- The budget is **only a ceiling on spending**: it never stops the commander flying airframes already in stock
  above the player reserve (the D-036 rule stands).
- It grows with **mission time and the mission-wide escalation progress** (`EscalationInput.ProgressToStrategic`,
  which is `currentEscalation / strategicThreshold`) — mission-wide rather than per faction, to keep one clock and
  one curve.
- AI spending **stays in `factionFunds`** (no separate ledger), with a **periodic influx of cash** to buffer a
  bankrupt faction, so an AI that spent everything still recovers over time.
- When the mission's `startingBalance` is missing or not positive the commander simply has no budget base; the
  periodic influx makes up for it. No special case, no purchase.

**Consequences (when built).** The allowance must not reset on a new plan (a plan is replaced at once when its
target is reached), so it is a monotonic ledger with a per-plan cap; the curve is documented with its config
keys; the periodic influx is a change to the shared economy and is to be recorded in its own decision with the
mission-load path (`SaveGameManager`) checked so a loaded savegame does not double it.
