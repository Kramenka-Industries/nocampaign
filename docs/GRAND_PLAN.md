# The grand plan

## Opening grace period (5 minutes)

The commander holds for the first **5 minutes of mission time** (`CommanderTuning.GraceSeconds = 300`,
config `Commander → Grace minutes`): no plan, no focus, no subtasks, no preparations, no chat line, no
sync and no AI target bias — the battlefield gets to develop first. The mission's own clock
(`MissionManager.MissionTime`) is used, so a loaded savegame (whose mission time continues) skips the wait.
`Grace minutes = 0` turns the grace off. The moment the grace ends the plan and focus appear together
(the service forces an evaluation as soon as it expires).

## The plan

At the first evaluation after the grace the commander sets one **grand plan** and sticks to it for at least
**20 minutes** (`CommanderTuning.PlanSeconds = 1200`, config `Commander → Plan minutes`), or until its target
is gone. It is what a high command would set at the start of a match: what objective is taken first, which
base the attack goes from, and which base is held.

## What the plan contains (`CommanderPlan`)

| Field | Meaning | How it is chosen |
| --- | --- | --- |
| `TargetId` / `TargetLabel` / `TargetPosition` | "what base first" | The highest-ranked **objective** candidate (a defend candidate is a reaction, not a plan; if there are no objectives, the top candidate overall) |
| `AttackFromName` / `AttackFromPosition` | "my attack line" | The launch-capable own airbase nearest the target |
| `DefendName` / `DefendPosition` | "my defense" | The own airbase under the most enemy pressure (within the alert radius); the attack base if nothing is pressured |
| `StartedAt` | when the plan was made | The evaluation clock |

`CommanderPlanModel.Choose(ranked, inputs, tuning, previous, now)` keeps the previous plan while
`now - StartedAt < PlanSeconds` and its target is still a live candidate, otherwise it makes a new one.

## When the target is reached early, the plan is replaced at once

The 20-minute hold is a maximum, not a minimum wait: if the target is reached sooner the commander replans
immediately. The plan's target is a live candidate, and a reached target stops being one:

- a `CaptureAirbase` objective completes when the base is ours (`CaptureAirbaseObjective.CheckComplete`), and
  the objective leaves the live list;
- a `DestroyUnits` objective (e.g. the TBM launcher site) completes when its last target is destroyed, and
  leaves the live list the same way.

On the next evaluation the plan's target is no longer among the candidates, so `Choose` builds a fresh plan
from what is left (`StartedAt = now`) and the focus, subtasks and map markers follow. To make that instant
rather than up to 5 s later, `CommanderService` hooks `MissionManager.onObjectiveComplete` (once per mission
manager) and forces an evaluation on the next frame; any replan from a vanished candidate (a threat that
lifted, an objective the mission removed) waits at most the normal 5 s tick. If nothing is left to plan, the
plan and the focus go null.

The new plan is announced like any plan change (`COMMAND (<faction>): plan - take … from …, hold …`).

## What it does

- **Pins the focus.** While the plan lives the focus is the plan's target, whatever else scores higher. A
  better objective does not pull it away; a base under attack does not take the focus over.
- **Threats are answered by subcommands.** The subtask layer still reacts: DCA on the pressured base or
  convoy, CAP on enemy aircraft, CAS on enemy ground, SEAD on surface air defence, plus the preparations.
  The DCA screen falls back to the **anchor base** (`Plan.DefendName`) when nothing is under pressure, so the
  screen sits on the same base for the whole plan.
- **Shown on the map.** Two small green rings (`FocusOverlay`, tier 3): `HOLD · <base>` on the anchor and
  `ATTACK · <base>` on the attack-line origin (skipped when both are the same base).
- **Announced and logged.** `plan=[<target> from <base>, hold <base>]` in the status log line, and a chat line
  once per plan change: `COMMAND (<faction>): plan - take <target> from <base>, hold <base>`.
- **Synced.** The state carries the plan (protocol 8); a spectator sees each faction's plan.

## Removed

The old per-tick hold and swap margin (`HoldSeconds`, `SwapMargin`, config `Hold seconds` / `Swap margin`)
are gone: the plan is the hold now, and it is 20 minutes rather than 60 seconds. The flip-flop it was meant
to prevent came from re-arguing the focus every 5 seconds, which the plan no longer does.
