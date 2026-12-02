# Standalone release verification

1. Build on Windows with Install.cmd. Confirm the installer verifies the native index and furnished layout resources and reports installed version 1.0.0.0.
2. In a separate clean BepInEx 5 profile, install only the release DLL. Leave out UnityExplorer, UniverseLib and the entire lodge configuration folder. Start directly at Giant Nest. Confirm the exterior door says Giant Nest Lodge and opens the furnished interior. Compare the arrangement and finishes with the final export. Run Layout → Diagnose and check for unresolved additions.
3. Open Lodge Tools standalone, move one decoration, export, quit fully and reload. Confirm the edit persists. Check the dining table, shared stash, crafting stations and the return trip through the Giant Nest exit.
4. In a separate upgrade profile, start with a copy of an existing customized active.json. Verify its saved arrangement, including removed defaults, takes precedence. Confirm its bytes are unchanged before any explicit export. An existing valid zero-override layout should also take precedence.
5. On a disposable profile, use Restore Defaults. Verify it returns to the furnished arrangement and archives the prior active layout. Check the final Nexus ZIP contains exactly BepInEx/plugins/GiantNestLodge.dll.
