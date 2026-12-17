# WORKLOG

How this file works: it holds one day's notes only. At the start of the next session, Claude reads it and tells you what happened. After that it is overwritten with the new day's notes at the end of that session.

## Day logged: 2026-12-17

Nothing below has been compiled or run in Unity by me. Items marked APPROVED were confirmed by the owner.

### Done
- Tools > Light (Alt+L), same as the D1 button (ViewportLayoutEditor.Magic.cs).
- ViewEdit "Doors" dropdown after Test Spell: changes the look of the door the player faces, also for F1L/F1R/F2L/F2R. Light brown, white font, sorted alphabetically (EditorUI.cs, Doors.cs, ViewportLayoutEditor.cs).
- APPROVED: F2 right lane for all registered doors (level 6, 3,6 north). Missing calibration keys added in OrnamentCalibration.json.
- F2 left lane = mirror of the right lane (+28 / -1). Estimate, not compared with DOS. The 1 px left/right tuning is for another day.
- APPROVED: plain Ra door (set 3), level 6, 4,4 north. The Ra door with the cyan ornament is not approved.
- Block Lock on wooden door, level 4 (4,25 west): rule + 3 views, DOS-matched at F1. Square Grid on wooden door, level 5 (17,7).
- APPROVED: iron door, plain (set 2), level 13, 22,5. F1 matches the DOS screenshot (y=17, clip 2). F2/F3 are estimates.
- Blood Scratches on iron door (set 2, ornament 11 = DOS graphic 452), level 13, 24,8 south: owner says F1 matches. F2/F3 ornament rectangles are scaled estimates. Not yet written as Approved in AGENTS.md.
- Dungeon Features: wall ornament popup like the item popup, teleporter image popup, Manacles background removed, one name per line in the multi-ornament popup, door names/thumbnails for Block Lock, plain Ra, Iron and Blood Scratches doors, floor torch icon (Torch_Unlit_16x16).

### Open
- Door coverage file Door_Artwork_Coverage_2026-12-17.md is out of date (about 40 doors still have no panel art). Groups left: L2 O1 (Arched Grid), L5 O1 (Jewels), L5 O2 (Red Triangle), L5 O4 (Wooden Bars), L6 O3, L7-L9, L10, L11, rest of L13.
- "?" icons in the wall ornament popup: no map icon for Big Switch In (art exists, not listed in GetOrnamentMapIcon) and for the Ghoul-type ornament (no art).
- Flamitt and Fury floor items have no plain 16x16 icon (only _empty/_full variants), so they show a small blue marker.
- F3 lane calibration for ornamented doors, and F2 left lane, are not checked against DOS.
- INS inscription popup still uses the old in-scroll panel.
