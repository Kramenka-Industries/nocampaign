# Flight tasking (slice 2, first increment)

The commander launches one AI aircraft for the top actionable task on its focus and keeps it on that
task. Tasks: **Scout**, **TBM hunt**, **ABL hunt**, **SEAD**, **Strike** (OCA/SEIZE/STRIKE), **CAP** and
**DCA**. Server only, like the rest of the commander. Decisions: [DECISIONS.md](DECISIONS.md) D-026, D-027,
D-028.

## Which tasks launch flights

Taken from the focus's tasks (see [SUBTASKS.md](SUBTASKS.md) and [ESCALATION.md](ESCALATION.md)), highest
score first:

| Task | Comes from | Aircraft needed | What the flight does |
| --- | --- | --- | --- |
| `Scout` | the `SCOUT` subtask or the `SCOUT` preparation | carries **recon/scanner missiles** (Eyeball Mk.II) | takes a stand-off picture from 20 km first, then overflies the square to pre-spot it (see below) |
| `HuntTbm` | the `TBM` preparation | ground-attack weapons | flies to the launcher's area and attacks enemy TBM launchers there |
| `HuntAbl` | the `ABL` preparation | both **short- and long-range A2A** missiles | flies to the laser aircraft's area and attacks enemy airborne-laser aircraft there |
| `Sead` | the `SEAD` subtask or the `DEAD` preparation | **anti-radar** missiles (ARAD) **and** an active/offensive jammer pod | attacks enemy surface air-defence units in its area; the jammer blinds the emitter while the ARAD kills it |
| `Strike` | the `OCA`, `SEIZE` or `STRIKE` subtask | **strike ordnance** (bombs, anti-surface missiles) | attacks ground/surface units at the objective |
| `Cap` | the `CAP` subtask | **air-to-air** missiles (longer reach preferred) | holds over the area and intercepts enemy aircraft |
| `Dca` | the `DCA` subtask | **air-to-air** missiles | holds over the screened base/force and intercepts enemy aircraft near it |

### A scout's two phases

The Eyeball Mk.II reaches about **20 km** (`ScoutStandOffMeters`), so a scout does not fly into the area blind:

1. **Stand-off phase.** It flies to the stand-off point — on the line out from the area centre at 20 km
   (`StandOffPoint`), holding there. When it is at that range (within ±2 km, `StandOffMargin`) it fires
   **one** recon missile at the centre of the area.
2. **Settle wait.** It keeps station at the stand-off point for 30 s (`ScoutStandOffSettleSeconds`) while the
   picture is taken and the faction's contacts come in.
3. **Overpass.** It then commits to the overpass: flies over the area and fires its remaining recon missiles
   one every 12 s (centre first, then a ring at half the area radius) to pre-spot whatever is there.

While it is in the stand-off phase the area destination clamp is off (it is deliberately 20 km out); after
the overpass starts the clamp holds it over the area. It returns once its recon rounds are gone.

## Which aircraft and loadout (`CommanderAirModel`)

The model is pure (game-free, unit-tested). The glue builds one `AircraftOption` per aircraft from
`Encyclopedia.i.aircraft` and its `AircraftParameters.StandardLoadouts`, counting each loadout's mounts:
scanner rounds, ground-attack rounds (anti-surface), short-range A2A (not over-the-horizon) and long-range
A2A (over-the-horizon or ≥ 15 km).

Rules — **lowest marginal cost first**: an airframe the faction already holds above its player reserve is
free to use (`AircraftOption.InStock`) and always beats a purchase; otherwise the cheapest fitting airframe is
bought. Within one group the loadout strength breaks the tie, then the aircraft id (see
[DECISIONS.md](DECISIONS.md) D-036):

| Task | Fit | Examples from the stock fleet |
| --- | --- | --- |
| Scout | a loadout with a scanner missile | CI-22 Cricket, SAH-46 Chicane, A-19 Brawler |
| HuntTbm | a loadout with any ground-attack weapon | A-19 Brawler, SAH-46 Chicane |
| HuntAbl | a loadout with **both** short and long range A2A | FS-12 Revoker, FS-20 Vortex, KR-67 Ifrit |
| Sead | a loadout with **both** anti-radar missiles and an active jammer (`WeaponInfo.jammer`, e.g. the radar jamming pod) | aircraft that can carry ARAD-116 plus a jamming pod |
| Strike | a loadout with ground-attack ordnance | A-19 Brawler, SAH-46 Chicane, SFB-81 Darkreach |
| Cap / Dca | a loadout with any air-to-air missile (CAP prefers longer reach) | FS-12 Revoker, FS-20 Vortex, KR-67 Ifrit |

The choice is made from whatever aircraft the mission really has (stock and modded), never from hard-coded
names; `Loadout.AllowedByHQ` filters out restricted weapons and a type the faction cannot get (no stock above
its reserve and not enough funds) is not offered at all.

## Stock and the player reserve

The commander never flies the airframes a faction keeps for its players:
`reserve = reserveAirframes + ownPlayers × extraReservesPerPlayer` (the same arithmetic the game's
`DeployAIAircraft` uses). Stock above that reserve is used for free; a type with no stock above the reserve
is **bought** from `factionFunds` at its list price (`UnitDefinition.value`), which adds one airframe and
lets the spawn take it, so the reserve and the stock count stay as they were. With not enough funds the type
is not offered, and the launch falls through to the next task.

## Launching (`CommanderAirService`)

Per faction and 5 s evaluation, when a focus exists:

1. Prune finished/lost flights, expire stale pending spawns, fire the scouts' recon missiles.
2. List every actionable task on the focus (Scout, TBM, ABL, SEAD, Strike, CAP, DCA), highest score first
   (`CommanderAirService.PickTasks`).
3. Walk that list: skip a kind that is already in the air or still cooling down (90 s per kind), and stop when
   the faction has 3 flights in the air. A task the faction cannot fly right now — no aircraft in stock
   above the reserve and none it can afford, or no hangar for the type — **falls through to the next task**
   instead of leaving the air empty.
4. Choose aircraft + loadout (`CommanderAirModel.Choose`, in stock first, then the cheapest purchase);
   choose the launch-capable airbase nearest the task; if no hangar can take that type, try the next-best
   aircraft.
5. Use the airframe from stock above the reserve, or buy one from faction funds, and spawn it at that airbase
   with the loadout and fuel (`Airbase.TrySpawnAircraft`).
6. When the aircraft registers (`FactionHQ.RegisterFactionUnit`), adopt it and give it the task; the log and
   the faction chat say what was launched:
   `COMMAND (<faction>): scout flight CI-22 Cricket from Feldspar to Aa12`.

With `Debug logging` on, a task that cannot be flown logs why (at most once a minute per faction):
`cannot fly HuntAbl: nothing in stock above the reserve and nothing it can buy (funds 0)`.

A flight works for up to 15 minutes (`MaxFlightSeconds`), then is told to head home; a scout goes home as
soon as its recon missiles are gone.

## What the flight does (`CommanderFlightPatches`)

| Hook | Effect for a flight | For everything else |
| --- | --- | --- |
| `CombatAI.ChooseHQTarget` (prefix) | a flight's only targets are the ones its task names inside its area: TBM launchers (TBM), laser aircraft (ABL), air defence (SEAD), enemy aircraft (CAP/DCA), ground/surface units at the objective (Strike); a scout never attacks. The focus-bias postfix (slice 1) skips aircraft on a flight | unchanged (the focus bias postfix still applies) |
| `AIPilotCombatModes.NoTarget` (postfix) | destination = area centre, `timeWithoutTarget = 0`: the aircraft holds over its area instead of chasing the closest objective or going home | unchanged |
| `AIPilotCombatModes.RunAttackMode` (postfix) | destination clamped inside the area radius | unchanged |
| `FactionHQ.RegisterFactionUnit` (postfix) | adopt the newly spawned aircraft for a pending launch | — |
| `Unit.DisableUnit` (postfix) | drop the flight when its aircraft is lost | — |

Every hook is installed by name (`CommanderFlightPatches.Apply`), so a game update that renames a method
logs once and leaves that part of the AI alone. Recon missiles are fired from the server with
`WeaponStation.LaunchMount` (the same call `WeaponManager.Fire` uses for AI aircraft).

## Spawn weighting (the faction's own AI deployments)

The game's `FactionHQ.DeployAIAircraft` otherwise picks a random airframe and a random standard loadout from
the first base that can take it, and `SortAirbases` orders bases by closeness alone. Two guarded hooks make
those follow the commander (`CommanderSpawnPatch`, hook `Commander → Spawn weighting`, on by default):

- **`FactionHQ.SortAirbases` (postfix)**: the grand plan's **attack-line base** has its priority boosted ×1.6,
  the **anchor base** ×1.3 (0 priority gets a floor of 1 so they still lead), and the list is re-sorted, so the
  HQ's deployments go from the plan's base first.
- **`FactionHQ.DeployAIAircraft` (prefix)**: when there is a free AI slot and an actionable task on the focus,
  the commander deploys **one** aircraft itself, chosen by the same marginal-cost rule as its own flights: the
  cheapest in-stock airframe above the player reserve (with a standard loadout that fits and `AllowedByHQ`
  respected) for the best task that has one in stock, at the first base in the plan order that can take it. It
  never buys: spawn weighting only spends airframes the faction already holds, and tasks are tried best first
  so one with no fitting airframe in stock falls through to the next. If no task can be flown the tick is
  handed back to the game's own random pick unchanged.

Any error, a missing method, no focus or no plan leaves the game exactly as it was; with `Spawn weighting`
off nothing is touched.

## HUD callout and debug view (per client)

Both are **per-client** settings (each client's own config file decides; nothing is synced):

- **`Commander → HUD callout`** (default on): the focus as a text in the game's **3D HUD**, pinned over the
  focus point the way the game's own runway callout is (`FocusHudCallout`). It borrows the font and material of
  `PhysicalAirbaseOverlay.runwayLabel` (falling back to `PhysicalHMDCenter.targetInfo`), sits on the
  head-mounted layer at the camera's collimation distance (`Camera.ScreenToCollimatedLocal`), and reads
  `PRIORITY · <label>` with the reason under it (a spectator's callout names the faction; after the strategic
  threshold it reads `PRIORITY · NUCLEAR RELEASE · <label>`). It shows the local faction's focus (a spectator:
  the first displayed side), hides when the point is behind the camera or off screen, on the 2D canvas HUD, or
  when there is no focus. The focus's global altitude now travels in the state (`Y`) so the label lands on the
  point in 3D.
- **`Commander → Debug view`** (default off): a small on-screen list (`CommanderDebugView`, IMGUI) of the
  displayed focus, its subtasks and preparations and the plan. On the server it also lists the ranked
  candidates with their factors (`score id v= value u= urgency f= feasibility d= distance i= intel`); a client
  says the ranking is server-side only.

The wording of both lives in the pure, unit-tested `CommanderHudText`.

## Limits and what is next

- One flight per task kind at a time, three flights per faction, 90 s cooldown per kind; 15 min per flight.
- A CAP flight's area is where its target aircraft was when it launched; it does not follow the aircraft.
- The focus bias (slice 1) is still the only thing guiding the rest of the game's own AI. Spawn weighting
  steers the faction's own deployments toward the top task; it does not take over `DeployVehicles`, depots or
  factories.
- A flight is not shown as its own map marker; the task it works (SCOUT/TBM/ABL cyan ring) is already on the map.
- No fuel or rearm cycle beyond the game's own: the flight returns and lands when it expires.
