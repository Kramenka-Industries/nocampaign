# NO Dynamic Campaign - Save/Load (first step)

This BepInEx 5 plugin makes a running Nuclear Option mission saveable and loadable as the first
step toward a dynamic campaign.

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

## Build and install

The plugin targets .NET Standard 2.0 with C# 7.3 and requires the installed game assemblies.

```sh
just build
just install
```

`just build` compiles against the game folder. `just install` copies `bin/NoCampaign.dll` into
`BepInEx/plugins/`. Restart the game after installing.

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
- Multiplayer clients receive baked mission state immediately. Server-only runtime details
  (e.g. partial hit points on units that have not been damaged since joining) may not be visible
  to a client joining after the load until that unit is damaged; the next campaign layer can add a
  custom network state sync message if needed.
- Saving while paused works, but mission time in singleplayer continues from the saved value after
  loading.
- Use `just inspect Type [Method]` to inspect the installed game assembly. See the
  [inspector guide](tools/AssemblyInspector/README.md).
