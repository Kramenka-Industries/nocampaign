# NO Dynamic Campaign

This BepInEx 5 plugin makes a running Nuclear Option mission saveable and loadable, and adds an AI
commander that picks a priority focus for each faction and tells the players what it is.

## Features

- **Save Game button in the in-game pause menu** (`Esc` / Pause). Only the host/server can save.
  The plugin captures the current mission snapshot plus runtime state and writes both into the
  User missions folder as a normal mission JSON with an extra `savegame_state.json` file.
- **Load Savegame tab in the singleplayer and multiplayer level selection.** The tab lists only
  User missions that have runtime savegame state. Select a savegame and confirm to start it in
  singleplayer or to host it from the multiplayer lobby screen.
- **Delete Savegame button in the mission picker.** When a savegame is selected, the Delete
  Savegame button becomes available and asks `Are you sure you want to delete <savegame name>?`
  before removing the savegame folder. The mission list refreshes and selects the next savegame
  if one remains.
- Mission snapshot includes live unit positions/rotations/factions/loadouts/fuel, airbase
  ownership and state, faction funds/supplies/restrictions, and environment.
- Runtime state additionally restores unit velocity, damageable hit points, weapon station ammo,
  flares, vehicle/ship hold state and destinations, factory production, airbase control balance,
  objective status/progress, mission time/escalation, and player score/rank/allocation/airframes.
- Mission JSON changes (units, airbases, factions, environment, objectives) are transmitted to
  multiplayer clients by the game's normal mission sync. Runtime-only details are restored on the
  server and synced through the game's normal sync variables/RPCs where available.

## AI commander (first slice: priority focus)

- **One priority focus per faction.** The server re-scores the mission's active objectives and known
  enemy contacts every 5 seconds and picks the one thing that matters most now: the highest-value
  objective in reach, or one of our airbases with enemies close to it.
- **Opening grace period.** The commander holds for the first five minutes of mission time so the
  battlefield can develop, then sets a plan — what
  objective is taken first, which airbase the attack goes from, and which base is held — and sticks
  to it for 20 minutes before reviewing it — or replans on the spot if the target is reached sooner (a
  base captured, a launcher site destroyed). The focus is pinned to the plan's target; threats are
  answered with the subtasks below, not by changing the plan. The attack line and the held base are
  drawn as small green `ATTACK` and `HOLD` rings and announced once in chat.
- **AI targeting follows it.** The game's own AI target chooser (`CombatAI.ChooseHQTarget`) is
  postfixed so AI aircraft prefer enemies inside the focus area when that choice is close to the
  game's own pick. The game's choice stands when the focus has nothing better; with the commander
  off or the bias at 0 the game behaves exactly as before.
- **Players see it.** A read-only amber ring and a label (`PRIORITY · <name>` and the reason) appear
  on the full map and minimap for the local faction. They are not drawings: no eraser, no undo, no
  channel.
- **Subtasks say how.** Each focus is split into up to three tasks, like a high command would:
  `OCA` an enemy airbase, `SEIZE` a neutral one, `STRIKE` other objectives, `SEAD` surface air
  defence around it (never aircraft), `CAP` enemy aircraft near it, `CAS` enemy ground near the
  focus or near our own troops, and a `DCA` air screen where it is needed (a threatened base, our
  troops, or the launch base). When the faction has no intel about the target area fresher than 30
  minutes, it issues no attack: it tasks `SCOUT` on the target grid square instead.
- **Flights for its tasks.** The commander launches an AI flight for its top scout, TBM-hunt or
  anti-laser task: the cheapest aircraft that can do the job (a Cricket/Chicane/Brawler with Eyeball
  Mk.II recon missiles to scout, a ground-attack Brawler/Chicane for TBM launchers, a Revoker/Vortex/
  Ifrit with short and long range A2A for enemy airborne lasers), from the nearest airbase, and keeps
  it on that task. It flies airframes it already holds above the player reserve first and only buys one
  when it has to, and a task it cannot pay for falls through to the next. See
  [docs/FLIGHT_TASKING.md](docs/FLIGHT_TASKING.md).
- **The HQ's own spawns follow the plan.** The faction's AI aircraft are deployed from the plan's
  attack-line base first, and the airframe and loadout fit the current task (SEAD with anti-radar and a
  jammer, strike with ground-attack ordnance, air-to-air for CAP/DCA, recon for a scout).
- **Escalation aware.** The commander reads the mission's escalation score and its tactical and
  strategic thresholds. Before the strategic threshold it keeps five preparations up (cyan rings and
  codes): `AD` cover a key location with our own air defence, `DEAD` kill enemy air defence in the
  way, `SCOUT` scout an unscouted target square, `ABL` kill enemy airborne-laser aircraft
  (Mercator, Medusa), and `TBM` kill enemy tactical ballistic missile launchers. At the strategic
  threshold nuclear release is announced and the preparations carry on; five minutes later a `TBM`
  launcher counts as spent (score 0.6, still a target but outranked). See
  [docs/ESCALATION.md](docs/ESCALATION.md). Each is a smaller ring
  and a short code label on the map, named in a second chat line, and logged. See
  [docs/SUBTASKS.md](docs/SUBTASKS.md).
- **Players hear their own side.** Each focus change is announced in server chat as
  `COMMAND (<faction>): priority <name> - <reason>` to that faction's players and to spectators;
  a player in the other faction never sees it. Unmodified clients get the line too.
- **Spectators see both sides.** A spectator sees one ring per faction, labelled with the faction
  name. As soon as you join a faction you see only your own faction's ring and chat line.
- **Modded clients see the same focus.** The server sends the focus state as its own Mirage message
  on the game's own connection, only to same-session clients that announced themselves (a client on a
  vanilla server sends nothing). Chat and the AI bias stay server-side only.

Commander settings live in the plugin's config file under `Commander`:

| Key | Default | Meaning |
| --- | --- | --- |
| `Enabled` | true | Run the commander |
| `AI target bias` | 0.6 | How strongly AI targets prefer the focus area (0 turns the change off) |
| `Announce in chat` | true | Server chat line on focus change |
| `Sync focus` | true | Send the focus to modded clients |
| `Show on map` | true | Draw the ring and label |
| `Plan minutes` | 20 | How long the grand plan is kept before review |
| `Grace minutes` | 5 | Mission time before the commander first plans and commands (0 = off) |
| `Spawn weighting` | true | Steer the faction's AI aircraft deployments by the plan (base order, airframe fit) |
| `HUD callout` | true | Show the focus in the 3D HUD over the focus point (per client) |
| `Debug view` | false | Show an on-screen list of the commander's state and ranking (per client) |
| `Debug logging` | false | Log candidate scoring and AI target swaps |

The design and its limits are in [docs/SLICE-01-FOCUS.md](docs/SLICE-01-FOCUS.md); the decision
record is in [docs/DECISIONS.md](docs/DECISIONS.md).

## Build and install

The plugin targets .NET Standard 2.0 with C# 7.3 and requires the installed game assemblies.

```sh
just build
just test
just install
```

`just build` compiles against the game folder. `just test` runs the game-free tests of the pure
commander logic (`tests/NoCampaign.Tests`, no game install needed). `just install` copies
`bin/NoCampaign.dll` into `BepInEx/plugins/`. Restart the game after installing.

The default game path is
`~/.steam/debian-installation/steamapps/common/Nuclear Option`. Set
`NUCLEAR_OPTION_GAME='/path/to/Nuclear Option'` for another installation.

## Savegame files

Savegames are stored as User missions under the game's persistent data directory:

```
<persistentDataPath>/Missions/Savegame - <Mission Name> - <timestamp>/
    Savegame - <Mission Name> - <timestamp>.json   # mission snapshot
    meta.json                                      # game User mission metadata
    savegame_state.json                            # runtime state
```

Because they are ordinary User missions, they also appear under the normal **User** mission tab.
The **Load Savegame** tab filters the User list to folders containing `savegame_state.json`.

## Notes and limits

- Saving is host/server authoritative; clients see the Save Game button disabled.
- Built-in map units are restored by unique name on the server; custom spawned units are baked
  into the mission snapshot so they spawn at the saved positions on all clients.
- A player-controlled aircraft is not spawned until a player takes it: the snapshot carries its saved
  position, heading and forward speed (the spawner's `startingSpeed`), and its runtime state (velocity,
  hit points, ammo, flares) is applied the moment it spawns, so it does not stall mid-air.
- Restored damaged buildings are put back on the faction's "needs repair" list, and counted as damaged
  long enough ago, so a repair vehicle (M12 Jackknife) repairs them again.
- Multiplayer clients receive baked mission state immediately. Server-only runtime details
  (e.g. partial hit points on units that have not been damaged since joining) may not be visible
  to a client joining after the load until that unit is damaged; the next campaign layer can add a
  custom network state sync message if needed.
- Saving while paused works, but mission time in singleplayer continues from the saved value after
  loading.
- **No Pilot Plus**: the commander's flights keep their own targets, task areas and retirement; No Pilot Plus flies
  the tactics for every AI aircraft, and its target picks for aircraft the commander did not task are weighted
  towards the focus area. The contract is the read-only `NoCampaign.NoCampaignApi` class
  ([docs/INTEROP.md](docs/INTEROP.md)); the last-priority postfixes on `AssessHQTargets` and `RunEvadeMode` stay as a
  safety net. See [docs/DECISIONS.md](docs/DECISIONS.md) D-033, D-034.
- Use `just inspect Type [Method]` to inspect the installed game assembly. See the
  [inspector guide](tools/AssemblyInspector/README.md).

## Docs

Design notes and the plan for the next feature live in [docs/](docs/README.md): the
[plan](docs/PLAN.md), the [decision log](docs/DECISIONS.md), and the
[first commander slice](docs/SLICE-01-FOCUS.md).
