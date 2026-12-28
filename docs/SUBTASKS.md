# Commander subtasks

A focus says *what matters most*; the subtasks say *how to get it done*, the way a high command splits an
objective into tasks. They are derived from the same inputs the focus is scored from, at most three per focus,
and drawn on the map next to the focus ring. Decision record: [DECISIONS.md](DECISIONS.md) D-015. Focus model:
[SLICE-01-FOCUS.md](SLICE-01-FOCUS.md).

## What the tasks are

| Code | Kind | Tasked when | Position | Radius |
| --- | --- | --- | --- | --- |
| `OCA` | Offensive counter-air | The focus is a `CaptureAirbase` objective whose airbase is owned by another faction | The objective | The objective's radius, halved and clamped 1.2–5 km |
| `SEIZE` | Airfield seizure | The focus is a `CaptureAirbase` objective whose airbase is neutral | The objective | Same |
| `STRIKE` | Strike | Any other objective focus | The objective | Same |
| `SEAD` | Suppress air defence | A **surface** air-defence contact (a ground vehicle or building with an anti-air role) within 12 km of the focus; never an aircraft | That contact | 1.2–5 km |
| `CAP` | Combat air patrol | An enemy aircraft within 12 km of the focus; heavy bombers (high strategic value: SFB-81 Darkreach, AB-4 Alkyon) are priority targets | That aircraft | 1.2–5 km |
| `CAS` | Close air support | Enemy ground within 12 km of the focus, or within 12 km of one of our ground vehicles or ships | That contact | 1.2–5 km |
| `DCA` | Defensive counter-air (air screen) | Where a shield is needed: the friendly airbase, ground vehicle or ship with the highest enemy pressure near it; otherwise the launch-capable airbase nearest the focus. A defend focus leads with a screen over that base | That asset | 6 km |
| `SCOUT` | Scout a grid square | Whenever the focus has no intel fresh enough to attack on (see below) | The focus point | 1.5 km |

- **Enemy classes** come from the unit's type first, then its own data: an aircraft is always `Air` (never air
  defence); a ground vehicle or building with `roleIdentity.antiAir >= 0.2` is surface air defence; other ground
  vehicles are `Ground`; ships are `Ship`. So a SAM is a `SEAD` target, not a `CAS` target, and an enemy fighter
  is a `CAP` target, never `SEAD`. An aircraft is only an airborne-laser target (`ABL`, in the preparations)
  when it actually carries a `<c>Laser</c>` weapon: the EW-25 Medusa or the laser-fitted C-75 Mercator. A
  power-hungry weapon is not enough — jamming pods also draw on the power supply, and bombers such as the
  Darkreach or the Alkyon are ordinary `Air` targets, chosen first by CAP for their strategic value
  (`AirPriorityWeight` 2 in the CAP pick, and a larger strategic-priority term in its task score).
- **Which contact** of a class: highest strategic priority plus proximity to the focus (for CAS, also proximity
  to our own troops when nothing is near the focus). Ties break on the unit id, so the pick is stable.
- **Neutral airbases are not OCA targets.** Only an enemy-owned airbase gets an `OCA` (offensive counter-air)
  task; a neutral one is an airfield seizure (`SEIZE`), and one we already own gets no primary task at all
  (ownership comes from `Airbase.CurrentHQ` on the server). A capture objective on an airbase we already own is
  not a focus, plan target, scout or attack task either: attacks are only ordered on enemy territory. When a
  capture objective lists several airbases, our own are skipped before one is picked as its point.
- **Defend focus** (our airbase threatened): the screen over that base comes first, then `SEAD`, `CAP` and `CAS`
  on the threats near it.
- **Order and limit:** tasks are sorted by a fixed weight (`STRIKE`/`OCA` 0.9, `SEAD` 0.75, `CAP` 0.7, `CAS` 0.6,
  `DCA` 0.45 when attacking; `DCA` 0.95 first and `CAP` 0.8 when defending, plus a small bonus for a target's
  strategic priority) and cut to at most three. A task's id (`strike:<focus>`, `sead:<unit>`, `cap:<unit>`,
  `cas:<unit>`, `dca:<base>`) is stable while the same target stays picked.

## Intel: no blind attacks

The commander knows how much it knows per map grid square. The glue builds one `GridIntelInput` per grid
square from the faction's tracking database: the freshest contact age and the number of contacts there, using
the game's own grid label (`GridLabels.GetGridPosition`, e.g. `Aa12`).

- **Focus score:** each candidate is multiplied by an intel factor — 1 when the square was seen within 5
  minutes (`FreshIntelSeconds`), sliding down to 0.5 by 30 minutes (`MaxIntelAgeSeconds`). A square with no
  contact reads 0.5. So an objective the faction has eyes on outranks one it does not.
- **Tasking:** if the focus has no intel fresh enough (no contact in the focus square or within the 12 km task
  search radius seen in the last 30 minutes), the commander does **not** issue OCA/SEIZE/STRIKE/SEAD/CAP/CAS.
  It issues a single `SCOUT` task on the focus's grid square instead (reason `no intel` or `stale intel`), plus
  the defensive screen. A contact older than 30 minutes is never used as a target, even when some other
  contact nearby is fresh.

## Where they show

- **Map and minimap** (`FocusOverlay`): each subtask is a smaller ring in a lighter amber with a short label
  `SEAD · enemy AD` above it (no second line). The focus keeps its larger ring and the objective's name. A
  spectator sees the same markers for each side; a player in a faction sees only their own.
- **Chat** (once per focus change, to that faction and spectators): the existing priority line, followed by
  `COMMAND (<faction>): tasks OCA Feldspar; SEAD enemy AD; CAS enemy ground`.
- **Log**: `tasks=[…]` appended to the focus line, and a subtask change inside the same focus is logged too.
- **Network**: protocol 6 carries the subtask list in each focus message (kind, code, label, position, radius,
  unit id). A subtask change inside an unchanged focus bumps the revision and is resent, so remote maps update
  without a new focus.
- **AI:** not yet — the AI bias in this slice still follows the focus area only; tasking individual flights by
  subtask is slice 2.

## Limits

- Three subtasks per focus, each with a `Code` ≤ 8 and `Label` ≤ 24 printable ASCII characters, a finite
  position and a radius clamped 100 m – 200 km. A payload outside those bounds is rejected on arrival.
- Positions travel as `GlobalPosition` (global x and z), never a Unity world position.
- Subtasks are recomputed every evaluation (5 s) from the current picture; they are not saved.
