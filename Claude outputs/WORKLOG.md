# WORKLOG

How this file works: it holds one day's notes only. At the start of the next session, Claude reads it and tells you what happened. After that it is overwritten with the new day's notes at the end of that session.

## Standing rule (owner, 2026-12-18)
The original DOS game rules all distances and ranges: where items sit, how far they fly, which depth they are drawn at. CSBwin (C:\\Unity\\DM\\CSBWin_Code) is only a first-impression tool: it can teleport to any map tile and its source gives a quick idea, but it does not always match the original for subtiles. When CSBwin and a DOS picture or DOS data disagree, DOS wins. No invented test values.

## Day logged: 2026-12-18

Nothing below has been compiled or run in Unity by Claude except where a Console or trace line is quoted. The owner confirmed the door landing looks correct.

### Done
- Thrown-item range and decay now follow DOS: ViewportLayoutEditor.ThrowRange.cs (new). CSBwin Character.cpp DetermineThrowingDistance + Mouse.cpp ThrowByCharacter. Strength, stamina, item weight vs max load, weapon strength/class/kinetic energy, masteries. Called on release in CaptureSuspendedThrowRelease. Not modelled: wounded hand. The fixed test values 44/10 are no longer used for throws.
- APPROVED (owner, 2026-12-18 21:22): closed door: a thrown item steps INTO the door tile (as in CSBwin MissileTimer) and lands on its near subsquare. Facing west: right lane = E of 6,5, left lane = S. Door tiles are now drawn and pickable as the last tile ahead (TryProjectFloorItem, IsDoorSourceTile).
- Lane of a throw follows the floor corner the item was picked up from (MoveItemInstance remembers it); items from hands or holders follow the clicked half.
- Game view fixed to !Coder_View 490x200 (GameViewFixedSize490x200.cs).
- Light level D1 restored on recompile; Dungeon Features: stacked item icon with count badge on floor piles, Left/Right arrows step levels, items popup on the player tile; floor pickup click area y 120-136 for all F1 items.
- Dungeon Features double-click teleport: faces the item/monster/ornament shown (several floor items: facing that shows most, repeat double-click rotates); wall ornaments viewed from the open side; floor ornaments from an open neighbour. Door tiles, monster tiles and non-ornament walls are refused with Buzzer01.wav (also in ViewEdit when a pose request is refused).
- Level 1 10,-1 boundary-wall Fountain (O01111) removed from DungeonFeaturePlacements.json (DOS has none). 52 other randomBoundaryWall entries are unverified.
- Monster in front of a portcullis: draw order is now depth by depth, monsters then door panel (Ornaments.cs loop, Monsters.cs onlyDepth).
- Standing rule (owner, 2026-12-18 22:26): picking up an item or torch from the floor, an alcove or a holder ALWAYS puts it on the mouse cursor (cursor changes). Never auto-store it in any party member's inventory. (An auto-store to the leader's pack was tried and removed.)
- APPROVED (owner, 2026-12-18 22:20): monster strike/move sounds play through the editor preview player; the hidden AudioSource was silent in Edit Mode. No pan or rear muffling any more.

- Screenshot: F12 or Tools/DM/Save Viewport Screenshot (224x136) saves the viewport to C:/download (ViewportLayoutEditor.Screenshot.cs). Works (owner confirmed). The cyan frames seen in screenshots were the owner's own markings, not a render bug.
- Monsters in side lanes (APPROVED 23:26): at depth 2 and 3 (S2L/S2R/S3L/S3R) a monster is drawn only if at least 85% of its opaque pixels stay visible (viewport edge and wall occlusion counted). Depth 1 is unchanged (a clipped arm stays visible). Threshold 85% is an assumption, not a DOS value. Cause of the cases: groups with 4 mummies are drawn at all four corner positions, partly cut by the viewport or a wall.
- Floor items: pure cyan margin connected to the sprite edge is treated as transparent (StripCyanEdgeKey in Items.cs). Not seen in use.

- Two monsters on one tile (23:38, NOT yet tested by owner): shown side by side on near-left and near-right (native positions 3 and 2) in Monsters.cs, size class < 2 only. 3 or 4 monsters keep the four-corner layout. Check at Level 1, 0,19 East (mummies on 1,19).
- Teleport and pickup rules, door/monster draw order, monster attack sound, screenshot (F12) are done and approved earlier today; see the entries above.

- Dungeon Features (2026-12-19, APPROVED): holding the left mouse button on the cyan player tile reveals the tile and, if a door lies there, opens the door panel as a click on any door does.
- Evening 2026-12-19 (not compiled by me; ChampionSheet follow-up APPROVED):
  - Package Manager repaired: uGUI 2.0.0 and Input System 1.19.0 reinstalled (removal cause unknown).
  - Console messages removed: F1 FLOOR DROP REJECTED, "Projectile floor graphic DOS missile projection not verified".
  - Assets/Data/ThrowRanges.json: per-item throw behaviour (maxTiles cap, flightWidths/flightHeights per stage, landing stay|vanish). Items not listed use the CSBwin formula. Table is empty except Boulder landing stay: no measured DOS values yet. Owner's claim "max range 4 for Archmaster" is unverified.
  - Thrown items without a measured projection now fly on the Apple path (width ratios 15,13,10,8,6,6), unrotated. Not DOS-measured for the boulder; left/right mirror unconfirmed.
  - Tools > Capture Throw Frames (Alt+T): toggles a 25 fps uncompressed AVI of the 224x136 viewport to C:/download/DM_Throw_<time>.avi. Alt+T may only open the Tools menu; bind it in Edit > Shortcuts if so.
  - APPROVED: opening a champion's inventory switches the spell panel tab (previewSpellcasterName) and an open action menu to that champion.
  - APPROVED: thrown-item lane = side of the mouse at RELEASE (x >= 112 right), not the pickup corner (CaptureSuspendedThrowRelease releaseX; ChampionEquipment no longer uses TryGetPickupLane for throws). Action-menu throws unchanged.
  - APPROVED: landing corner for facing West was swapped (right lane landed left); FloorForwardVisibleCornerForFacing default now right ? "E" : "S".
  - Measured from the first AVI (boulder, facing West): flight stage 0 = 23x14 px at x144..167, y35..49 (viewport coords); stage 1 = 20x12. Landing sprite 19x12. Only the Apple ratio is used; no DOS boulder measurement yet.
  - Open: a key picked up with the mouse vanished while moving the cursor (cause unknown, console text not yet seen).
### Open
- Debug lines [PROBE], [FLOOR ITEM DRAWN], [MONSTER SOUND] and [THROW LAND] removed (2026-12-19). Still in: the screenshot Console line with alpha and cyan pixel counts, and the extra detail in the LAND row of Unity_DOS_Flight_Trace.csv.
- Untested after the last compile: two-monster layout (see above); S2/S3 side-lane monster rule uses 85% visible pixels (approved).
- Grate-type doors (portcullis) can let small items through in DOS (door type bit 2, random roll vs range, item fits in pouch, never a key). Not implemented.
- Range case: an item whose range runs out on the tile before a closed door still lands on the far corner of that tile (not checked against DOS).
- Pickup of items in a door tile and wall-depth masking of such items not tested.
- Level < > buttons in Dungeon Features do not skip invalid levels; no stairs-up icon in Dungeon Features.

## Previous day, kept for the open items: 2026-12-17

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
