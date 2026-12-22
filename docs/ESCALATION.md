# Escalation and pre-strategic preparations

The mission tracks an escalation score per faction (`MissionManager.currentEscalation`) against two
thresholds: `tacticalThreshold` and `strategicThreshold` (called `nuclearEscalationThreshold` and
`strategicEscalationThreshold` in the mission settings). Crossing tactical clears tactical nuclear
weapons; crossing strategic clears the big ones (`MissionManager.AllowTactical()` / `AllowStrategic()`).
Enemy TBM launchers ("HLT TBM Launcher", "HLT Nuclear TBM Launcher") fire automatically once the
strategic threshold is met.

## What the commander reads

Each evaluation, the server glue fills `CommanderInputs.Escalation` (`Score`, `TacticalThreshold`,
`StrategicThreshold`, plus `TacticalReached`, `StrategicReached`, `ProgressToStrategic`). The focus
log line shows the phase and score (`escalation=tactical(50/100)`), and the state sent to clients
carries `StrategicReached`.

## The five preparations (before the strategic threshold)

While the strategic threshold is **not** reached, the commander keeps up to five preparation tasks,
one per kind, scored and ordered, each shown on the map as a cyan ring with a short code label, named
in the chat prep line and in the log:

| Code | Kind | Tasked when | Position | Radius |
| --- | --- | --- | --- | --- |
| `AD` | Air defence | A key location (our airbase) has no own surface air-defence unit (Boltstrike, StratoLance, any SAM) within 25 km. The most pressured uncovered base is picked | The airbase | 10 km |
| `DEAD` | Destroy enemy air defence | A fresh (≤30 min) enemy surface air-defence contact within 4× the task search radius of the focus | The contact | 1.2–5 km |
| `SCOUT` | Scout a target square | An active objective whose grid square has no intel fresher than 30 min | The objective | 1.5 km |
| `ABL` | Airborne laser | A fresh enemy aircraft that actually carries a `Laser` weapon: a `C-75 Mercator` with the laser fit, or an `EW-25 Medusa`. Other aircraft (Alkyon, Darkreach, jammers) are never `ABL`; they are `CAP` targets | The aircraft | 1.2–5 km |
| `TBM` | Tactical ballistic missile launchers | A fresh enemy ground vehicle carrying a TBM launcher (`HLT TBM Launcher`, `Truck2-TBM`, or any vehicle with a Piledriver/TBM weapon). Score 0.95 while armed; **0.6 once spent** (see below) | The launcher | 1.2–5 km |

- **Order and boost:** each preparation has a base weight (`TBM` 0.95, `ABL` 0.9, `DEAD` 0.85, `AD` 0.8,
  `SCOUT` 0.7, plus a small bonus for the target's strategic priority) that is scaled by
  `1 + EscalationBoost × ProgressToStrategic` (0.5 at 100 %): the closer the strategic threshold, the
  higher the preparation priority. The boost stops at the strategic threshold (no boost once it is
  reached). Sorted by score, ties by id.
- **Intel rules:** `DEAD`, `ABL` and `TBM` only task contacts fresher than 30 minutes; stale contacts are
  left out, as in the subtask layer.
- **Stability:** ids (`ad:<base>`, `dead:<unit>`, `scout:<objective>`, `abl:<unit>`, `tbm:<unit>`) stay
  put while the subject stays picked.

## At the strategic threshold

Once `Score >= StrategicThreshold` the game clears strategic nuclear weapons and the enemy's TBM launchers
open fire automatically. The commander announces one chat line
`COMMAND (<faction>): strategic escalation - nuclear release`. **The preparations continue** (the screen
and air-defence coverage matter as much as ever once the big warheads fly), with these changes:

- **Spent TBM launchers.** The launchers fire at the threshold and are then out of missiles. Five minutes
  (`TbmSpentAfterSeconds = 300`) after the strategic threshold is crossed, a TBM launcher preparation
  drops from its armed score of 0.95 to **0.6** (`TbmSpentScore`), with the reason `TBM spent`. It stays a
  target, just a less important one, so other preparations and subtasks outrank it.
- The escalation boost is removed (see above), so every preparation falls back to its base weight.

The crossing time is remembered by the glue (`CommanderService.ReadEscalation` keeps `strategicSince` from
the first evaluation that sees `StrategicReached`, and fills `EscalationInput.SecondsSinceStrategic`); it is
reset when the mission ends or changes.

## Announcement and sync

- The preparations are logged on every change: `prep=[TBM HLT TBM Launcher, ABL C-75 Mercator, ...]`.
- Chat: the focus-change line already carries the **tasks** line; preparations add a **prep** line
  (`COMMAND (<faction>): prep AD Feldspar; DEAD T9K41 Boltstrike; ...`). A prep-only change sends just
  that line, at most once per 60 s (`PrepChatCooldownSeconds`), to the faction's players and spectators.
- Network: protocol 7 includes the preparation list (`kind`, `code`, `label`, position, radius, unit id)
  and the `StrategicReached` flag in the focus message; both are validated and bounded on arrival
  (≤5 items, code ≤8, label ≤24, finite coordinates, radius 100 m – 200 km).

## Where it shows

Cyan rings on the full map and minimap (`FocusOverlay`, tier 2) beside the amber focus and subtask
rings. Not drawings: read-only, no eraser, no undo. A spectator sees every faction's focus, subtasks and
preparations; a player in a faction sees only their own.
