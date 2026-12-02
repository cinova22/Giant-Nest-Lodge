# Giant Nest Lodge 1.0.0

A furnished mountain player home in Tainted Grail: The Fall of Avalon. Enter the lodge at Giant Nest. The door shows **Giant Nest Lodge** outside and **Giant Nest** inside. Press Scroll Lock inside to open Lodge Tools.

## Installation

The release targets the Steam Mono game with BepInEx 5. For a fresh install, put the release DLL at `BepInEx/plugins/GiantNestLodge.dll`. For an upgrade, replace your existing plugin in its existing folder. Keep a single installed copy. Existing layouts and configuration take precedence. With no active layout file, the lodge reads the furnished arrangement directly from its DLL.

## Build and package on Windows

Close the game. Extract the GiantNestLodge source folder beside Fall of Avalon.exe and run Install.cmd, or drag the game directory onto the script. It builds against the installed game and BepInEx references, verifies both embedded resources and checks for direct UnityExplorer and UniverseLib references before replacing the DLL. It backs up the previous plugin and prints the installed path and version.

For Nexus Mods, archive only the resulting DLL under `BepInEx/plugins/GiantNestLodge.dll`. Complete VERIFICATION.md against that DLL before publishing.

## Changelog

- Embedded the furnished layout as the fresh-install default. Explicit Restore Defaults also selects this arrangement. Export continues saving personal changes to the existing layout location.
- Updated the exterior destination label and plugin and assembly versions for 1.0.0.
