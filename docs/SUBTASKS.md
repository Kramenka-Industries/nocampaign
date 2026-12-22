# Commander subtasks

A focus says *what matters most*; the subtasks say *how to get it done*, the way a high command splits an
objective into tasks. They are derived from the same inputs the focus is scored from, at most three per focus,
and drawn on the map next to the focus ring. Decision record: [DECISIONS.md](DECISIONS.md) D-015. Focus model:
[SLICE-01-FOCUS.md](SLICE-01-FOCUS.md).

## What the tasks are

| Code | Kind | Tasked when | Position | Radius |
| --- | --- | --- | --- | --- |
| `OCA` | Offensive counter-air | The focus is a `CaptureAirbase` objective | The objective | The objective's radius, halved and clamped 1.2–5 km |
| `STRIKE` | Strike | Any other objective focus | The objective | Same |
| `SEAD` | Suppress air defence | An enemy contact of the air-defence class is within 12 km of the focus | That contact | 1.2–5 km |
| `CAS` | Close air support | Enemy ground within 12 km of the focus, or within 12 km of one of our ground vehicles or ships | That contact | 1.2–5 km |
| `DCA` | Defensive counter-air (air screen) | Always, when we have a launch-capable airbase near the focus | The nearest launch-capable airbase | 6 km |

- **Enemy classes** come from the unit's own data: `roleIdentity.antiAir >= 0.2` is air defence (a SAM, AAA or an
  AA ship), then a ship, a ground vehicle, an aircraft, else other. So an air-defence vehicle is a `SEAD` target,
  not a `CAS` target.
- **Which contact** of a class: highest strategic priority plus proximity to the focus (for CAS, also proximity
  to our own troops when nothing is near the focus). Ties break on the unit id, so the pick is stable.
- **Defend focus** (our airbase threatened): the screen over that base comes first, then `SEAD` and `CAS` on the
  threats near it.
- **Order and limit:** tasks are sorted by a fixed weight (`STRIKE`/`OCA` 0.9, `SEAD` 0.75, `CAS` 0.6, `DCA` 0.45
  when attacking; `DCA` 0.95 first when defending, plus a small bonus for a target's strategic priority) and cut
  to at most three. A task's id (`strike:<focus>`, `sead:<unit>`, `cas:<unit>`, `dca:<base>`) is stable while the
  same target stays picked.

## Where they show

- **Map and minimap** (`FocusOverlay`): each subtask is a smaller ring in a lighter amber with a short label
  `SEAD · enemy AD` above it (no second line). The focus keeps its larger ring and the objective's name. A
  spectator sees the same markers for each side; a player in a faction sees only their own.
- **Chat** (once per focus change, to that faction and spectators): the existing priority line, followed by
  `COMMAND (<faction>): tasks OCA Feldspar; SEAD enemy AD; CAS enemy ground`.
- **Log**: `tasks=[…]` appended to the focus line, and a subtask change inside the same focus is logged too.
- **Network**: protocol 3 carries the subtask list in each focus message (kind, code, label, position, radius,
  unit id). A subtask change inside an unchanged focus bumps the revision and is resent, so remote maps update
  without a new focus.
- **AI:** not yet — the AI bias in this slice still follows the focus area only; tasking individual flights by
  subtask is slice 2.

## Limits

- Three subtasks per focus, each with a `Code` ≤ 8 and `Label` ≤ 24 printable ASCII characters, a finite
  position and a radius clamped 100 m – 200 km. A payload outside those bounds is rejected on arrival.
- Positions travel as `GlobalPosition` (global x and z), never a Unity world position.
- Subtasks are recomputed every evaluation (5 s) from the current picture; they are not saved.
