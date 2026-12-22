# The grand plan

At the first evaluation of a mission the commander sets one **grand plan** and sticks to it for at least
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
`now - StartedAt < PlanSeconds` and its target is still a live candidate, otherwise it makes a new one (a
finished target replaces the plan at once).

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
