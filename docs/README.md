# NoCampaign docs

Design and planning notes for NO Dynamic Campaign, the BepInEx plugin in this repo.

| File | What it holds |
| --- | --- |
| [PLAN.md](PLAN.md) | Where the mod is, the slice roadmap, architecture, and the game facts we build on |
| [DECISIONS.md](DECISIONS.md) | Numbered decision log (context, decision, consequences), newest last |
| [SLICE-01-FOCUS.md](SLICE-01-FOCUS.md) | Implementation plan for the first commander slice: focus, map display, AI bias, multiplayer sync |
| [SUBTASKS.md](SUBTASKS.md) | How a focus is split into tasks (OCA, STRIKE, SEAD, CAS, DCA) and where they show |
| [ESCALATION.md](ESCALATION.md) | Escalation thresholds and the five pre-strategic preparations (AD, DEAD, SCOUT, ABL, TBM) |
| [GRAND_PLAN.md](GRAND_PLAN.md) | The grand plan: target, attack line, anchor base, held 20 minutes |
| [FLIGHT_TASKING.md](FLIGHT_TASKING.md) | Slice 2: launching AI flights for Scout, TBM hunt and ABL hunt |

Code lives under `Source/`. Save/load is the only finished feature; see the top-level [README](../README.md).
