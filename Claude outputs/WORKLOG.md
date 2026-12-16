# WORKLOG

How this file works: it holds one day's notes only. At the start of the next session, Claude reads it and tells you what happened. After that it is overwritten with the new day's notes at the end of that session.

## Day logged: 2026-12-15 (reconstructed on 2026-12-16 from file timestamps, not from chat memory)

Treat this as a rough guide. It may be incomplete: the listing of `Assets` was capped at 2,000 entries.

### 18:54-20:38 Editor tooling
- Edited `Assets/Editor/ViewportLayoutEditor.cs` and its partial files: ChampionEquipment, Items, ChampionStats, Hud.
- Added `ViewportLayoutEditor.WizardLevel.cs`.
- Edited `Assets/Scripts/Champions/ItemSlotRules.cs`.
- Regenerated `Unity_DOS_Flight_Trace.csv`.

### 21:41-21:43 Spell footprint art
- New PNGs in `Assets/Art/Spells/`: Footprints_F1, F2 and F3, each as a center and a side variant (6 files), plus import settings.

### 22:00-22:11 Footprints code
- New `Scripts/Magic/MagicFootprints.cs`.
- Edited `DungeonRenderer.cs`, `DungeonKeyboardInput.cs`, `ViewportLayoutEditor.Magic.cs`, `ViewportLayoutEditor.EditorUI.cs`.

### Open or unknown
- What exactly changed in each file is unknown. Check `git log` and `git diff`.
- Next steps were not recorded.

## Today: 2026-12-16
- APPROVED by user (18:29): wizard and priest spells are done.
- APPROVED by user (19:19): Dungeon Features draws a thumbnail for the red triangle lock doors (DungeonFeatureEditor.cs, ViewportLayoutEditor.Doors.cs).
- Connected `C:\Unity\DM` with write access.
- APPROVED by user (20:14): Tools > Give Key (Alt+Y), drops the key of the lock straight ahead.
- Sideways doors implemented (not yet checked by owner): open/close animation, halves drawn from CSBwin tables, locks/buttons/switches work. Files: DungeonMap.cs, ViewportLayoutEditor.Doors.cs, ViewportLayoutEditor.Monsters.cs.
- APPROVED by user (20:43): see-through doors, monsters show behind a closed portcullis (screamer 31,9 from 31,7 S). Files: ViewportLayoutEditor.Doors.cs, ViewportLayoutEditor.Monsters.cs.
- Sideways door 31,8 (level 1) opens with the Iron Key, owner says correct (other sideways doors and DOS comparison still open).
- APPROVED by user (20:51): Dungeon Features map, at 1x zoom Down arrow scrolls to the bottom, Up to the top (DungeonFeatureEditor.cs).
- Door art count: 170 doors, 84 without panel art (list in `Door_Artwork_Coverage_2026-12-16.md`). Owner checks level by level.
- Red Triangle Lock (ornament id 8, level 1: 31,8 / 18,18 / 18,20 / 25,11) registered in DosDoorArtworkRules.json and DosDoorPanelPreviewData.json. F2/F3 placement estimated, not compared with DOS; panel art not yet approved.
- APPROVED by user (21:25): Square Grid ornament on wooden door, level 2 (6,20; also 5,16 / 5,18 / 20,23). DOS Graphic_0441 -> Assets/Art/Doors/Square_Grid_30x19.png, rule + 3 views in DosDoorArtworkRules.json / DosDoorPanelPreviewData.json. Door count not yet recounted.
- APPROVED by user (21:59): Iron Bars on wooden door level 2 (27,25), Dungeon Features thumbnails for Square Grid and Iron Bars; far S3 wall / wall ornaments no longer drawn over a nearer F1 lateral door (Walls.cs, EditorUI.cs, Ornaments.cs).
- APPROVED by user (22:10): Corner Lock on portcullis, level 2 (31,25 sideways; 22,30 / 24,30 / 26,30). Graphic_0447 -> Corner_Lock_30x18.png, rule + 3 views, Dungeon Features thumbnail.
- APPROVED by user (22:21): Wooden Bars on wooden door, level 4 (15,18), rule + 3 views; Dungeon Features thumbnail for Wooden Bars doors. Level 4 ordinal 1 (Block Lock) still open.
- APPROVED earlier today: Ra door (level 6, set 3: base Graphic_0255-0257 + cyan ornament 0451) and Jewels on wooden door (level 6, 7,4) were registered but NOT yet approved by owner.
- PRIORITY FOR TOMORROW: Ra door left lane F2 is 32 px too far left vs DOS (see AGENTS.md priority task). My calibration fix (dx +32, OrnamentCalibration.json) did not solve it; owner needs to give the pose + a fresh DOS shot.
