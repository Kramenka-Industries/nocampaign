# Mod interop: NoCampaignApi

A small, read-only API in the `NoCampaign` namespace (`Source/Commander/NoCampaignApi.cs`, assembly `NoCampaign`)
that lets another mod driving the game's AI see the commander's tasking and defer to it. It is meant for
**No Pilot Plus** (`ki.nopilotplus`), which gives AI pilots better tactics and mission profiles: the commander owns
strategy (which aircraft launch, to which area, against which class of target, when to retire), the other mod owns
the piloting. See DECISIONS.md D-033, D-034.

Everything is server-side state that the commander already keeps. Nothing in the API changes the plan. Callers must
treat a missing member or a failed call as "no commander" and carry on with their own behaviour.

| Member | Returns |
| --- | --- |
| `int Version` | API version (1). Bump on an incompatible change. |
| `bool CommanderActive` | True when the commander is enabled for this mission. |
| `bool AnyFlight` | True while any commander flight is in the air (a static read). |
| `bool IsFlight(Aircraft)` | True when the commander launched this aircraft and gave it a task. |
| `bool TryGetTaskArea(Aircraft, out GlobalPosition centre, out float radius)` | The area a flight works in: the task's centre in global coordinates and its radius in metres (`flight.Center`, `flight.HoldRadius`). False for any other aircraft. |
| `bool TryGetFocusArea(Unit, out GlobalPosition centre, out float radius)` | The focus area of the aircraft's side (`CommanderService.FocusFor(hq)`): the focus point in global coordinates and its radius in metres. False while there is no focus (grace period, commander off, no mission). |

## Verified against No Pilot Plus

Checked against No Pilot Plus commit `561ae52` ("defer to NoCampaign commander tasking and weight profile picks by
its focus area"). Its `Interop.cs` resolves, by reflection, exactly these three methods, and our built
`NoCampaign.dll` carries them with the matching signatures:

| No Pilot Plus asks for | Ours |
| --- | --- |
| `static bool IsFlight(Aircraft)` | `public static bool IsFlight(Aircraft aircraft)` |
| `static bool TryGetTaskArea(Aircraft, out GlobalPosition, out float)` | `public static bool TryGetTaskArea(Aircraft aircraft, out GlobalPosition centre, out float radius)` |
| `static bool TryGetFocusArea(Unit, out GlobalPosition, out float)` | `public static bool TryGetFocusArea(Unit unit, out GlobalPosition centre, out float radius)` |

`CommanderActive`, `AnyFlight` and `Version` are ours alone (No Pilot Plus does not read them). The
`GlobalPosition` No Pilot Plus receives is converted by it with `+ Datum.originPosition`, the same
`ToLocalPosition` conversion we use, so the focus centre and radius land on the right spot in its local-space
distance test.

## How No Pilot Plus uses it

`Interop.cs` resolves `NoCampaign.NoCampaignApi` once by reflection (delegates; no compile-time dependency, nothing
breaks if the assembly is absent or the API moved). With `[Tactics] RespectExternalTasking` on (default):

- A commander flight keeps its target, steering and retirement: No Pilot Plus skips its profile target pick and
  steering for it, starts fights only against an immediate threat to it, does not crank or fire offensive post-stall
  manoeuvres at anything but its air-to-air task target, limits riposte missiles on a ground task to self-defence
  range and only leaves on emergency fuel.
- Aircraft the commander did not task have their No Pilot Plus profile target pick weighted towards the faction's
  focus area (x2 inside, x0.5 outside), so the plan still steers skilled AI.
- The commander's own flight hooks (task targets, area clamp, hold point) keep running; No Pilot Plus does not skip
  the stock attack methods while a target is assigned.

## Design rules for the API

- Add members, never change existing ones; bump `Version` if an incompatible change is unavoidable.
- Members must be cheap (no scanning, no allocation) and must never throw: every member catches and returns a default.
- The API is read-only: callers cannot change the plan, task a flight or release a flight.
