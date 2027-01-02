# Dungeon Master Unity – AGENTS.md

Read this file first. It replaces reading the full Progression.json at session start.
State as of 2026-12-29 (end of day 22:40). Newest notes: HANDOFF.md.

## Next chat (handoff 2026-12-25)
All work below is syntax-checked only unless the owner confirmed it. Newer than the 2026-12-14 section.
Built: weapon actions and melee damage on monsters (values from DOS files); "Can't reach" / damage burst; monster spawn in the item list; monster drops (Screamer slices side by side); "Need ammo".
Built: Window (Conduit, 60 s, unlimited: owner keeps it), Invoke, Fuse, Fluxcage; Firestaff and other items add maximum mana (`ItemManaRules.cs`; Moonstone value unconfirmed); frozen game unfreezes on a click.
Fluxcage drawn: own square, both sides, F2 front and diagonals, F3 and F4 front and side (`PaintFluxcage`, art `Assets/Art/Spells/Fluxcage_*`). Some views are mirrored (no DOS recording); wall hiding of the F3/F4 side views is assumed. Unused art `Fluxcage_side_33x136.png` may be deleted.
Tools > Next Test Weapon (Alt+W) goes from weapon 46 down to 1; owner got all weapons.
Open: fireball damage to monsters (owner: later); cage does not block monsters; Lord Chaos ending; Firestaff skill bonus; no mana regeneration.
Asked, not decided: Dragon Spit fireball action; strip at x=319 in frozen mode; weight of champion bones and of water in the waterskin.

## Next chat (end of day 2026-12-14)
Evening (Claude): Open Door approved. Arched-grid door now drawn on level 3 (owner-checked: closed, opens by switch and ZO).
Open: 84 of 170 doors have no panel artwork registered and look open (count 2026-12-16; list in `Claude outputs/Door_Artwork_Coverage_2026-12-16.md`; registry: DosDoorPanelPreviewData.json, DosDoorArtworkRules.json). Red Triangle Lock registered for level 1 (4 doors), F2/F3 scaled from F1, not compared with DOS.
Open: owner remembers one door where ZO matters, on the level of the inscription "THIS IS MY PRISONER" (level 3); not identified.
Fireball closed by the owner (2026-12-14). Lightning Bolt approved 2026-12-14 (see Approved).
Poison Bolt and Poison Cloud: done and approved (see Approved); monster damage not built.
Tools > Revive now keeps experience and sets all other values to 999 (owner request, not yet approved; its Approved line still describes the older behaviour).
Tools menu clean-up: six tools removed; four emptied .cs files may still need deleting (V17CombinationExplorer, DosOrnamentGeometryRegression, RenameOriginalFloorArtF0ToF1, FixSwordOriginalF1Registry). "Menu entry only" removals not decided.

## What this is
A faithful remake of **Dungeon Master (DOS PC 3.4)** in Unity (URP).
Goal: pixel-exact and behaviour-exact match with the DOS original.
- Internal screen 320x200 (top-left origin, X right, Y down); viewport 224x136.
- Render texture: `Assets/Dungeon320x200.renderTexture`
- Most work happens in **Edit Mode** through the editor tool **ViewEdit**.

## People and tools
- **Owner**: direction, git commits, installs, tests in Unity, final approval.
- **AI agents**: **Claude is lead coder** (owner, 2026-12-12). ChatGPT/Codex and others help when the owner asks. All follow the rules below; assume another AI may continue your work, so leave the state in this file.
- No AI can compile or run Unity. Never claim a compile or a visual check passed unless the owner confirmed it.

## Reference sources (in order of trust)
1. Original DOS game in DOSBox-X (D-Fend Reloaded, `C:\Users\Localghost\D-Fend Reloaded`): final word on visuals and behaviour
2. ReDMCSB source (e.g. REVIVE.C, TEXT.C, DATA.C)
3. CSBwin data in `Assets/Editor/CSBwin_*_Original.json`
4. dmweb item/action tables
Local DOS/CSBwin data: action XP/skill table in `Research_Results/07_Combat_Mechanics.md`; DOS 3.4 engine `Research_Results/FIRES_UNPACKED.EXE` (action sets at file offset 165228, 44 x 6 bytes; weapon table at 162776, matches `Assets/Art/Items/DungeonMasterItems-with-slot-rules.json`). CSBwin source: local copy in `CSBWin_Code/` (Attack.cpp, Mouse.cpp, Magic.cpp). Spell table, rune mana costs and classes: `Research_Results/12_DOS_Spell_Table.md` (from the DOS exe; SpellData.cs matches it).
Owner DOS save (read only; ask for folder access): `C:\Users\Localghost\D-Fend Reloaded\VirtualHD\Dungeon Master\DMSAVE.DAT` (owner, 2026-12-28).
**Never invent logic.** If DOS behaviour is unknown, say so and ask the owner. Values the owner supplies but DOS has not confirmed are marked "owner-supplied, unconfirmed".

## Code map (all in `Assets/Editor/`)
`ViewportLayoutEditor` (ViewEdit) is one partial class split over flat files. Change only the file that owns the method; new methods go into the matching file.
| File | Contents |
|---|---|
| ViewportLayoutEditor.cs | Fields, constants, properties, the 16 `...Accepted` calibration constants, AppliedOrnamentReferences REF block, window/persistence. **Never rename**: the editor rewrites this exact file. |
| .Types.cs | Nested data types |
| .EditorUI.cs | Inspector, toolbars, pose controls, edit-mode preview, info panel |
| .Navigation.cs | Movement, input, Game View dispatch, teleports |
| .Viewport17.cs | V17 surface/face/render pipeline |
| .Walls.cs | Walls, native wall blits, outer D2 walls |
| .Stairs.cs | Stairs, pits, puddles, pressure pads |
| .Doors.cs | Doors, frames, jambs, buttons, portcullis, keys |
| .Ornaments.cs | Wall/floor ornaments, inscriptions, alcoves, levers |
| .Monsters.cs | Monster preview, movement, sound, attacks |
| .Items.cs | Floor items, pickup, throwing, missiles, torches |
| .ChampionSheet.cs / .ChampionSheetRender.cs | Champion sheet logic / rendering |
| .ChampionEquipment.cs | Slots, cursor item, hands, quiver, auto-equip, ammo |
| .ChampionStats.cs | Stats, skills, XP, ranks |
| .ChampionMirrors.cs | Champion mirrors |
| .Hud.cs | Message area, spell runes, action icons and menus |
| .Reincarnation.cs | Reincarnation name entry |
| .Magic.cs | DOS spell casting (success check, XP, recovery), preview game clock (6 ticks/s), spell timers, DOS light model (Auto light stage) |
Other: `DungeonFeatureEditor.cs` (map editor), `EditorLayoutShortcut.cs`, `ItemArtworkRegistry.json`, `DosMonster*`, `DosOrnament*`. Audio: `Assets/Audio/`.

## Running and testing
- ViewEdit saves pose, party, used mirrors and leader in EditorPrefs.
- Game View 490x200 ("!Coder_View") = 170 px info panel + 320x200 screen. Tools > Load CodeRed Layout / Tools > Select Coder Game View Size.
- Last saved pose: Level 0 (14,6) facing South, leader IAIDO.

## Rules for AI agents
1. Do not change anything listed under **Approved** without the owner asking. If a task conflicts with approved work, explain the conflict first.
2. Minimal, additive edits. No refactoring or reformatting of unrelated code.
3. No fallbacks: missing artwork or data → Console error / cyan diagnostic, never fake art or guessed values.
4. Floor items: verified native DOS artwork and one generic DOS renderer only; fixes must be generic, never hardcoded per item.
5. Left/right always means screen perspective (and relative to party facing in views).
6. All Unity tools go directly under the top-level **Tools** menu (`Tools/<name>`), never in submenus.
7. Remove diagnostic `Debug.Log` lines when a task is done.
8. Report every changed file and method name (not line numbers). The owner commits before and after.
9. Newest confirmed owner instruction wins over older ones.
10. When delivering ZIPs: files at ZIP root, real Europe/Berlin timestamps, state each file's destination (default `C:\Unity\DM\Assets\Editor\`).
11. Stop any playing Unity preview audio before starting a new request.
12. **Never read a whole .cs file** (some are 150-215 KB). Search for the method name and read only that method plus a few lines around it. Name file + method in requests and reports.
13. Do not summarize or confirm these rules at the start of a session; just follow them.
14. **Never open these in full; search them for one entry:** `Progression_Archive.json` (about 735 KB), `Progression_Rules.json`, and the data files in Assets/Editor (`DosMonsterPreviewData.json`, `CSBwin_*.json`, `ItemArtworkRegistry.json`, `*.csv` traces). Keep them: the code or the research needs them.
15. **Keep log entries short:** at most about 8 lines per entry in Progression.json, no coordinates, no reasoning, no repeated history. One line per item in this file.
16. **ViewEdit toolbar rows:** a new control in an existing row goes directly right of that row's last entry, never pushed to the row's right edge (no FlexibleSpace before it).
17. **No GitHub (owner rule, 2026-12-12):** never send or store anything on GitHub (no push, upload, pull request, issue or gist), and never fetch, pull, clone or restore files from GitHub. Never restore or overwrite a file from any source, including local Git history, without asking the owner first.
18. **Rules apart from the editor (owner, 2026-12-12):** new game rules and game state go in `Assets/Scripts/` as plain C# (no `UnityEditor`, no EditorPrefs); ViewEdit calls them and keeps menus, buttons, input and (for now) drawing. Move old code in small steps, mainly when working on it anyway, one step per commit, with no behaviour change.
19. **One download folder (owner, 2026-12-14):** `C:\download` is the only download folder.
20. **Commit timing (owner, 2026-12-30):** never ask or remind the owner when to commit.
21. **No backup copies (owner, 2027-01-02):** do not create `Backup_*` folders or `.bak` copies in the project.
22. **Done sound (owner, 2027-01-02):** Claude only (ChatGPT has its own signal): as the very last action of every answer, including one that ends with a question, write `Library/ClaudeDone.txt` (any content). `Assets/Editor/CompileDoneSound.cs` watches it and beeps.
Full rule texts: `Assets/Editor/Progression_Rules.json`. Read them only when a task touches that topic.

## Updating this file
Do **not** write a log entry after every code change. Update this file only:
- **(a) immediately** when the owner approves something: move or add one line under Approved, with the date;
- **(b)** when the owner says **"handoff"** (switching tools or near a usage limit);
- **(c)** at end of day: refresh Pending and Next, and put full details of the day in `Assets/Editor/Progression_Archive.json`.
Keep this file short: one line per item, no timestamps, coordinates or reasoning. Details go in the archive.

## Approved – do not change
**Walls and views**: V17 Level 0 views (6 poses, 2026-11-03); outer D2 walls (D2L2/D2R2 rule); D3 outer wall edges (L0 15,5 N; 7,11 E); L0 views 14,5 N, 4,11 S, 2,11 S (incl. F3 inner door jamb); RightF0 hides grate behind it.
**Wall ornaments** (F1–F3, S1–S3): Hook, Manacles, Full/Empty Torch Holder, Grate, Wood Ring, Slime, Altar of Vi; wall grates S1/S2 left; Iaido champion mirror D2 left front; inscriptions HALL OF CHAMPIONS S1/S2 and altar REBIRTH; square alcove with stacked items (L1 6,3 S).
**Doors**: black door F1–F3; wooden door F1–F3; lateral doors F3 left and right; door button (16-frame motion); iron lock F1–F3.
**Floor**: pits F1 and S1; blue puddle (all 9 perspectives); teleporter haze (incl. S0 right).
**Items**: gold key, bread F1–F3; scroll F1/F2; Altar of Vi scroll F1–F3; corn right S3.
**ViewEdit / HUD**: champion sheet F1 interaction; unapplied-coordinate reset; spell rune clicks; reincarnation ORIG key; caster tab and action menu always show the same champion; action cooldown checkerboard shading; info panel with skill overview (170 px, name frame, aligned XP).
**Actions**: Arrow THROW/STAB; Bow SHOOT and NEED AMMO; ammo auto-placement order and reload after a shot; Wand HEAL (heals only the champion who uses the wand).
**Experience**: throwing XP to the thrower, CSBwin ThrowByCharacter formula (8; weapon +4; class <= 12 + kinetic energy / 4) with DOS weapon data; menu THROW +5 (2026-12-11).
**Potions**: Vi Potion drinking, Swallow.wav playback, and empty flask on the cursor (approved 2026-12-12, Vi Potion reconfirmed 2026-12-24).
**Spell runes**: hover tooltip with rune name (groups 2-4) at all Game View scales (2026-12-12).
**Champion sheet**: food / water / POISONED panel layout with poison bar (look approved 2026-12-12). Food and water bars and captions moved to the DOS scale and positions on owner request 2026-12-28 (waiting for owner check).
**Poison** (owner rule, differs from DOS): bar full at 240 (Giant Scorpion); Cure Poison removes 40 strength per power level, partial cures add up; damage per CSBwin PoisonCharacter. Approved 2026-12-12; fine-tune when poison creatures are met.
**Potion inspection (eye)**: grey power rune, space, name; (CONSUMABLE) above WEIGHS, both one line lower (2026-12-12).
**Potion drinking** approved 2026-12-12: Health (Vi), Stamina (Ma), Mana (Ee, cap 900), Strength (Ku), Dexterity (Ros), Wisdom (Dane), Vitality (Neta), Cure Poison (Bro). Owner rule: each attribute boost drops 1 point every 60 s.
**Poison bomb** (owner rule, differs from DOS, 2026-12-12): ZO VEN needs no flask, the bomb goes to the first free all-purpose slot; Ven Potion can only be thrown and is gone on impact. Cloud and damage not built yet. Creating it approved 2026-12-12.
**Automatic backpack placement**: counts floor and wall items as occupying their slot (2026-12-12).
**Eye on floor and wall items**: shows name, weight and torch light power (owner-checked 2026-12-12).
**Floor items on a champion box**: only weapons go to a hand, everything else to the next free all-purpose slot; a weapon goes to the action hand, or with it full to a free all-purpose slot, never the other hand (2027-01-01); a picked-up torch weighs 1.1 kg (2026-12-12).
**Shields**: Ya potion (drinker only) and party shield spell, blue dashed status box frame (2026-12-12). Fire shield frame green; both: blue and green dashes alternate, gaps kept (approved). Spell shield frame not drawn yet.
**Held item outside 320x200**: cursor sprite hidden, click ignored without error (2026-12-12).
**Status-box hands and inventory (as DOS)**: left click on a hand takes, places or swaps (inventory open or closed), never opens it. Right click on a champion's box opens/closes his inventory; right click elsewhere closes it or opens the leader's. A torch dropped on a champion's box goes to the backpack (2026-12-12). Hand boxes checked at every Game View scale; empty-cursor status clicks use the event position, not the polled one.
**Game View mouse position (all scales)**: the click event position is right; the polled Win32 position is off by a window offset. Always read it through `TryGetHeldItemWindowPointer`, which adds `s_nativePointerCorrection`; check new mouse features at scale 1.0 and 6.3 (2026-12-12).
**Item transfer between champions**: on the open sheet any champion's item or a floor item goes into any slot that accepts it, filled slot swaps; refusal logs `SLOT REFUSED` (2026-12-12).
**Magic Vision** (2026-12-12): stone ring with a see-through hole on the wall directly ahead; owner rule, differs from DOS: 60 s at power 6, lower powers in DOS proportion. Walls only, not doors (owner decision).
**Fireball** (2026-12-12): cast (mana, success check, Explosion.wav), flight, size by remaining energy, distance palette, own-square fire over the view (DOS 0489) and its sound. Champion damage on the own square (FireDamageRules, CSBwin formula) with console line; armor, wounds and monster damage not built. Death (2026-12-12): at health 0 the status box shows Dead_champion_status_panel_67x29 with the name; Refill Health revives (testing tool). Dead champions cannot cast or act, leadership passes on, and all their items drop on the front of the party square (owner 2026-12-13, DOS puts back-row items at the back). Bones art: Assets/Art/Misc/Bones_80x20.png; dropped with the items ; bones drop and their transparent 16x16 icon approved by owner 2026-12-13. Item icons must have a transparent background; ViewEdit caches them until Unity restarts. Champion death plays Scream.wav once per explosion (approved 2026-12-13).
**Own-square fire and damage display** (2026-12-13): fire graphics 489-491 read as one 1440-pixel strip, 224 per screen line (matches DOS); by energy as CSBwin, but a level 1 fireball always 489 (owner rule); haze and damage strip/burst last 2 s (owner rule).
**Own-square display time** (owner, 2026-12-14): every explosive spell, Poison Bolt included, uses the ViewEdit field right of the spell mode dropdown (default 0.27 s, owner 2026-12-29; 2.0 s was for testing), for the fire and the damage numbers.
**Fire hit timing** (2026-12-13): haze, damage strips and numbers appear in the same frame (items drop one update later); several dead champions get their panel one after another, 0.15 s apart, as DOS.
**Fireball explosion two squares ahead (F2), levels 1-6** (2026-12-13, owner approved): Explosion.wav plays; graphic 486, level 1 drawn 27x20 at (127,80), levels 2-6 scaled by remaining energy/48 about the same centre (as CSBwin), left caster side mirrored (assumed), mirrored at random horizontally/vertically (as CSBwin DrawClouds), shown 0.27 s; level 1 matches the owner's DOS recording (levels 2-6 not compared with DOS).
**Fireball explosion at F3** (2026-12-13, owner approved): graphic 486, level 1 drawn 18x13 at (83,74) left caster side (right side mirrored, assumed), levels 2-6 scaled by remaining energy/48, random mirroring, 0.27 s; level 1 matches the owner's DOS recording.
**Fireball explosion at F4** (2026-12-13, owner approved): graphic 486, level 1 drawn 18x13 at (86,76) left caster side (right side mirrored, assumed), random mirroring, 0.27 s; matches the owner's DOS recording.
**Fireball explosion, strong casts and side walls** (2026-12-13, owner approved): levels 2-6 size = art x energy/256 at F2, two thirds of that at F3, 0.39 at F4, never below level 1 (that floor not compared); level 6 matches the owner's DOS recordings at F2, F3 and F4; a wall beside the party clips the burst at x 33 / 191, from F3 on a wall one square ahead clips it at x 60 / 164, at F4 one two squares ahead at x 78 / 146 (as DOS). Testing tool Tools > Raise Skills.
**Fireball explosion at F5** (2026-12-13, owner approved): level 6 drawn 36x27 (art x energy/256 x 0.263), matches the owner's DOS recording; a wall three squares ahead to the side clips it at x 90 / 134; the ball in flight is not drawn that far. Level 1 at F5 (about 7x5) is an estimate without a DOS recording.
**Fireball explosion sound from F6 on** (2026-12-13, owner rule; F7 approved, F8 and silence from F9 set by the owner, F6 not separately confirmed): no picture; chance picks the lowest level heard each cast (F6 2 or 3, F7 3 or 4, F8 4 or 5), energy on impact must be over 80, F9 and beyond always silent (DOS heard up to F8, owner). Closer explosions always sound.
**Fireball explosion volume by distance** (2026-12-13, owner choice, smoother than DOS): own square 100%, F2 60, F3 40, F4 28, F5 20, F6 14, F7 10, F8 7%.
**Walking and flight speed** (2026-12-13, owner approved): a flying spell or thrown object moves half a square per 140 ms (ViewEdit throw delay default, replaces the measured 236 ms); the party's movement tick is the same value, so the fastest party takes 0.28 s per square and never catches up (load slows it; wounds not built). Walking the way a fireball flies never hits it; it explodes on a standing party it reaches, or when stepped into from the side or head-on. Holding a movement key keeps walking (unlike DOS, owner keeps it). Both speeds are set by ViewEdit "Delay (ms)" (per square; a changed value is red with an Apply button and is dropped on moving to another tile; owner approved) (280 = 140 ms per half square; lower is faster).
**Spell cast sound** (2026-12-13, owner rule and approved): Assets/Audio/Fireball_Snd.wav (credit, required if shared: "Fire Whoosh Samples" by mikiko850, https://freesound.org/people/mikiko850/sounds/848728/, CC BY 4.0, shortened; quiet start trimmed to 0.52 s, approved) on every successful cast; volume by power level 1-6: 0.33, 0.41, 0.51, 0.64, 0.8, 1.0, times Audio Settings > Spell Cast (1.0).

**Caster tabs** (2026-12-13, owner rule, not in DOS, approved): an inactive tab shows the first letter of the name, black on cyan (no champion colours on tabs).
**Tools > Raise Skills / Revive** (2026-12-13, testing tools): Raise Skills gives mastery 15 and health, stamina, mana and attributes 999; Tools > Revive (Alt+E, replaces the ViewEdit button) restores the champions' own values.
**Poison Bolt** (2026-12-13, owner approved for levels 1-6 and F1-F8): fireball algorithm with poison flight and explosion art, burst scaled to 27x17 (F2, level 6), bright at every distance; F1 green tiles 495-497 (496 matches DOS at level 6); no champion damage at F1 (owner DOS clip). Monster damage not built.
**Poison Cloud** (OH VEN, owner approved 2026-12-14 for all levels and distances; level 6 DOS clips): F1 green tiles, damage to the party until the cloud ends, damage stops on stepping out; at F2 the cloud stays drawn and shrinks (poison explosion art, sizes from the DOS clip). F3-F5 drawn with the Poison Bolt distance factors (owner rule, not compared with DOS), nothing beyond F5; monster damage not built.
**Lightning Bolt** (OH KATH RA, owner approved 2026-12-14 for all distances): flight and burst, shown 12 frames; level 6 F1 and F2 compared with the owner's DOS clips. Direct hit, monster damage and side view not built.
**Zokathra spell** (ZO KATH RA, owner rule, differs from DOS; owner approved 2026-12-14): every power level creates the ZOKATHRA Spell (0 kg) on a front floor corner of the party square, caster side; floor art Corbamite (DOS 573), cursor ZOKATHRA_Spell_16x16; no slot accepts it, hands included; thrown it flies 6 squares (flight sizes not compared with DOS), thud, no experience.
**Open Door** (ZO, owner approved 2026-12-14): flies and bursts like Weaken Nonmaterial, no damage; works the switch of a door that has one. Key doors have no switch.
**Dungeon Features door thumbnail** (2026-12-16, owner approved): Red Triangle Lock doors (ornament id 8) get a map thumbnail and popup name (DungeonFeatureEditor GetDoorPreview/DoorName; ViewportLayoutEditor.Doors CreateRedTriangleLockDoorMapPreview). Door panel art itself not yet approved.
**Tools > Give Key** (Alt+Y, 2026-12-16, owner approved): drops the key for the key lock straight ahead (F1) on the party square, like clicking the lock with an empty cursor (ViewportLayoutEditor.Doors GiveKeyMenu/GiveKeyForFrontLock). Alt+K stays Kill Monster.
**See-through doors** (2026-12-16, owner approved): a closed door shows monsters behind it where its F1 panel has transparent pixels more than 4 px from the edge (portcullis, with or without the red triangle lock; checked with the screamer at 31,9 from 31,7 S); plain wooden, iron and black doors stay solid (IsDoorPanelSeeThrough, IsMonsterDrawTileOpen). Floor items behind such doors not checked.
**Dungeon Features map keys** (2026-12-16, owner approved): at 1x zoom Down scrolls the map to the bottom, Up to the top (DungeonFeatureEditor, pendingMapArrowScroll); no effect at fit zoom.
**Square Grid wooden door** (level 2, set 1, ordinal 2, global ornament 0; 2026-12-16, owner approved): DOS Graphic_0441 as Assets/Art/Doors/Square_Grid_30x19.png, cutOutColor10; F1/F2/F3 placed like the Arched Grid, F2/F3 not compared with DOS. Doors at level 2: 6,20 / 5,16 / 5,18 / 20,23.
**Iron Bars wooden door** (level 2, set 1, ordinal 3, global ornament 1, door 27,25; 2026-12-16, owner approved): DOS Graphic_0442 as Assets/Art/Doors/Iron_Bars_86x68.png, F1 offset (5,12), F2/F3 scaled from F1 (not compared with DOS); Dungeon Features thumbnail for Square Grid and Iron Bars doors.
**Far walls behind nearer lateral doors** (2026-12-16, owner approved): LeftS3/RightS3 wall pieces and wall ornaments no longer paint over an F1 lateral door (BlitPieceIntoPreview nearerDepths, BlitStrictDosOrnamentRect lateralDoorDepths).
**Corner Lock portcullis** (level 2, set 0, ordinal 4, global ornament 6, doors 31,25 / 22,30 / 24,30 / 26,30; 2026-12-16, owner approved): DOS Graphic_0447 as Assets/Art/Doors/Corner_Lock_30x18.png, F1 offset (45,63), F2/F3 scaled from F1 (not compared with DOS); Dungeon Features thumbnail.
**Wooden Bars wooden door, level 4** (set 1, ordinal 2, global ornament 3, door 15,18; 2026-12-16, owner approved): same Wooden_Bars_92x72.png and placements as level 1; Dungeon Features thumbnail for all Wooden Bars doors.

**Door panels at F2 right lane, all registered doors** (2026-12-17, owner approved, checked at level 6, 3,6 north): right-lane F2 offset dx -28 / dy -1 for every door in DosDoorPanelPreviewData.json (OrnamentCalibration.json keys DoorPanelProjection:...:F2:Right, incl. Black Door). F2 left lane and F3 lanes of ornamented doors not done.

**Ra door, plain (door set 3, ornament 0)** (level 6, door 4,4, checked facing north; 2026-12-17, owner confirmed): base panel DOS graphics 255-257 (Assets/Art/Doors/Ra Door_F1_96x88.png, Door Ra_F2_64x61.png, Door Ra_F3_44x38.png, identical to DOS). Distances and lanes beyond what the owner checked are not separately confirmed. The Ra door with the cyan ornament (ornament 1) is not approved.

**Iron door, plain (door set 2, ornament 0)** (level 13, door 22,5; 2026-12-17, owner confirmed the DOS screenshot is Assets/Art/Doors/Door Iron_F1_96x88.png, and owner approved the door as shown in ViewEdit after the DosDoorArtworkRules.json rule was added; the distances/lanes the owner looked at were not recorded): registered in DosDoorPanelPreviewData.json for F1 (x 64, y 17, sourceBottomClipRows 2; screenshot match 0 differing pixels in rows 0-85), F2 and F3 (wooden-door geometry, not separately compared with DOS). Set 2 F2 lane keys are copied from the plain wooden door, not compared with DOS. Set 2 doors with an ornament (level 13, 24,8) are not registered.

**PRIORITY TASK (owner, 2026-12-16): Ra door (set 3) lateral lane position wrong on level 6.** Unity draws "Ra Base F2 L" 32 px too far left vs DOS (DOS panel starts at x=0, Unity at x=-32; same art, same Y). Added OrnamentCalibration entries DoorPanelProjection:Set3:F2:Left and :Set3:L6:O1:F2:Left (dx +32) but owner reports it is still wrong. Next: re-measure, check F3 left and the right lanes for set 3, and check left lanes of set 0/1 (no left-lane door panel calibration exists). DOS reference screenshots are with the owner (level 6, pose not given).

**Firestaff name** (2026-12-25, owner approved): eye panel shows "The Firestaff", or "The Firestaff (Complete)" with the gem, wrapped in two lines.
**Potion weights** (owner approved, recorded 2026-12-25): potions and bombs 0.3 kg (Ven Potion too), empty flask 0.1 kg.

**Melee weapons** (owner approved 2026-12-25, recorded 2026-12-26): weapon actions and melee damage on monsters.

**Fireball kill sequence** (owner approved 2026-12-27): burst away from the party lasts as in DOS (0.27 s; own square keeps the ViewEdit seconds field), then the death cloud.

**Death cloud** (owner 2026-12-27): no sound (checked in DOS); size steps and position stay as they are; timing 0.183 s per picture as CSBwin (owner 2026-12-29, until DOS footage).

**Scroll reading text** (owner approved 2026-12-27, checked in Unity): own lettering in the original style (`ScrollGlyphs` in ViewportLayoutEditor.ChampionStats.cs), each line centred, block centred on the paper, 7 px line pitch (`PaintPreviewReadingScroll`).

**Save slot screen** (owner approved 2026-12-27, seen in Unity): the diskette on the champion sheet opens `DmSaveSlotsWindow.cs` over the whole monitor, DOS menu style on black, game frozen. Owner rules, keep:
- Up to 15 slots, 5 per row, newest first. On opening, used slots plus the next empty one show; the empty one shows the current game and "NOT SAVED YET" and is selected by default.
- Picture: game with inventory closed, 1x sharp, no movement arrows; big white level line (not bold); date `dd.MM.yyyy`, time `HH:mm:ss` below; no HP/ST/MA numbers on the picture; green frame on the selected slot.
- Buttons SAVE, LOAD, DELETE (asks, then removes only the selected slot; screen stays open), RESET. Right mouse or Escape closes the question, else the screen; right mouse and the CANCEL button in a question play Pop04.wav. Questions use the DOS menu panel art, not Windows dialogs, with a space before "?".
- SAVE (and confirming OVERWRITE) saves and closes the screen and the inventory; the newest save is in slot 1 at the next opening.
- RESET deletes all slots, saves the current game into slot 1 and closes the screen.
- Double click on a used slot (picture or date) loads it; on the empty slot (picture or "NOT SAVED YET") saves. The field behind "NOT SAVED YET" pulses orange to yellow, 3 s per pulse.
- A click on a champion box in a slot picture shows the saved inventory (look only); holding the eye there shows the stats.
Saves: `persistentDataPath/SaveSlots`; code in ViewportLayoutEditor.SaveMenu.cs, SaveSlots.cs and WorldSave.cs.

**Screamer burst frames** (owner, 2026-12-29, "Monster +"): `Assets/Art/Monster/Screamer_Burst/Screamer_burst_01, 03, 05, 07.png` (64x60, no white) are approved; do not redraw or replace them. Whether the burst stays is still being tested (see waiting list).

**Level-up display** (owner approved 2026-12-30, not in DOS): for 60 s after a new class level, raised values on the eye panel show as new / old with the new one green (ViewportLayoutEditor.LevelUpFrame.cs); eye frame in the champion's colour and class-line pulse for the same time; the name in the status box blinks between its own colour (leader yellow, others orange) and green, 5 s per cycle (approved 2026-12-30). The gain amounts (LevelUpRules.cs, CSBwin) are not compared with DOS.

**Mummy death animation** (approved 2026-12-30, not in DOS): "Monster +" only; 8 frames in `Assets/Art/Monster/Mummy_Burst/` at 0.17 s each, the last shows the head alone, no death cloud (owner 2026-12-30, `MummyCloudAfterBurst`). Code: `ViewportLayoutEditor.DeathBurst.cs`.

**Save screen** (approved 2026-12-30): saving first asks for a description (24 characters, reincarnation-style panel); a slot shows date and time in one row with the description under it (`<slot>.txt`); DELETE ALL removes every save without saving; RESET keeps its old behaviour. `DmSaveSlotsWindow.cs`.

**Club throw sound and picture time** (owner approved 2026-12-31): throw and landing sound timing confirmed by ear ("perfect"); only the thrown Club uses 16/70 s per flight picture (`ThrownClubRules.PictureSeconds`), other flying objects keep 140 ms. Flight art in `ViewportLayoutEditor.ClubFlight.cs`, timing in `UpdateSuspendedThrowLandings`.

**Click on the game starts ViewEdit** (owner approved 2026-12-31, "works now"): when ViewEdit is closed, a left click on the Game view opens it as a tab behind the Inspector (`HandleGameViewClickAutoOpen`, `OpenBehindInspector` in `ViewportLayoutEditor.Navigation.cs`).

**CodeRed door retreat** (owner approved 2026-12-31, not in DOS): a monster leaves a doorway the moment its door starts to close, turns its back and stays turned for 2 s (`TryLeapFromPreviewDoor`, `LeapBackShownSeconds` in `ViewportLayoutEditor.Doors.cs`). The Monster Overview Dos/CodeRed toggle is the only monster switch (the ViewEdit "Monster +" button is removed); "Monster +" in older notes means CodeRed.

## Implemented – waiting for owner check
- Screamer death (2026-12-29, compiles, look not confirmed): "Monster +" plays the 4-picture burst (0.17 s each, drawn over spell explosions, no death cloud); "Monster Dos" shows the death cloud; both then drop the slices from mid-wall with Wooden_Thud; ViewportLayoutEditor.DeathBurst.cs (`ScreamerBurstSwitch`)
- Two Screamer slices lie left and right as the party sees the tile (owner 2026-12-29, replaces side by side / same cell of 2026-12-25); MonsterDropRules.cs
- Item button: single click opens the list, double click places the last pick again (2026-12-29); ViewportLayoutEditor.ItemPicker.cs
- AudioSettings.asset was found emptied on 2026-12-29 and restored (cause unknown): check all sounds are assigned before committing
- Light from level 0 to levels 1-13 (owner rule 2026-12-27/28): D6 unless a torch is in a hand; the D1-D6 click light is dropped, Illumulet and running spells still count (ViewportLayoutEditor.Magic.cs `DropClickLightOnEnteringLevelOne`). Owner-checked on level 1.
- Tools > Copy DOS to Unity (formerly Dos Ref; Alt+D, 2026-12-28, owner-checked): DOS save vs Unity, copies automatically while open (new DOS save or party change, 2027-01-01; no copy button, Import DOS Save menu removed) / Undo copy, also copies the light from spells, carried items and party places (2027-01-01, ViewportLayoutEditor.DosItems.cs; not floor items, chest contents or scroll text), copied values stored in save slots; DosRefWindow.cs, ViewportLayoutEditor.DosRef.cs, Scripts/Dos/DosSave.cs
- Food / water panel as DOS (2026-12-28, read from FIRES and layout resource 696; positions not checked)
- Experience gain as DOS (2026-12-28, not compiled): level multiplier, combat half/double, temporary experience; throwing also trains Throw; Scripts/Champions/ExperienceRules.cs
- Save slots, world state (2026-12-27): LOAD restores doors, pits, used locks, wall switches per level and all monsters (ViewportLayoutEditor.WorldSave.cs, `DungeonMap.Capture/Restore`); levels now keep their state when left and revisited. Running spells are not saved. Test: change things on one level, save on another, change, load
- Tools > Monster Overview (2026-12-26): all 27 types with DOS values; tunes Aggressive only (sight, move wait, attack wait, damage), saved in Assets/Editor/MonsterTuning.json; MonsterTuning.cs, MonsterOverviewWindow.cs
- Screamer attack damages champions (2026-12-26, CSBwin formula, Wisdom reduces it, one hit per group strike; not compiled or compared with DOS): MonsterAttackRules.cs, ViewportLayoutEditor.MonsterAttacks.cs
- Fire, lightning and poison spell damage on monsters (2026-12-26, CSBwin formulas, not compiled or compared with DOS): SpellDamageRules.cs, ViewportLayoutEditor.SpellDamage.cs
- Action menus: empty hand PUNCH/KICK/WAR CRY; Samurai Sword; Dagger; Rock THROW; Staff and Torch SWING; Sling SHOOT; Club; Sword SWING/PARRY/CHOP; Poison Dart and Throwing Star; Rope CLIMB DOWN (menu only); Magical Box FREEZE LIFE (box used up, Magic03.wav); Wand CALM/SPELLSHIELD
- THROW launches the action-hand item; attack hand reloads after a throw
- Unused action rows blank; combat attack sound rule; caster tab switches the champion sheet
- Party formation clicks (DOS) and status order follows formation
- Floor content occluded by walls; door top frame lateral F2; monster palette reimport
- Removed console logs (HAWK ARROW DIAG, ACTION, WEAPON HERO CLICK, THROW lines)
- CodeRed layout menu and Tools > Select Coder Game View Size (490x200)
- Class XP per menu action, flat DOS table values (PreviewActionExperience); STAB = DOS action 9 (Ninja 15); HEAL 2 + 2 per step; level-up message in the champion's colour; SHOOT gives shoot XP, not throw XP; reincarnation clears all earned class XP
- Axe menu SWING/CHOP (DOS set 20; MELEE needs level 5). Throwing Star has STAB in our menu but DOS set 42 is THROW only: owner to decide
- ViewEdit Search Pieces row: Compare Door dropdown 10 px; Dismiss button ("Are you sure?") dismisses the whole party; DOS Spell (green) / Hard Spell (gold) dropdown
- Game View clicks redraw a stale frame first (first mirror click after a script reload works)
- Spells batch 1 (Light, Magic Torch, Darkness, Party Shield, Fire Shield): DOS success check + "NEEDS MORE PRACTICE", XP to skill and class, recovery; mana paid per rune; DOS light model (torches in hands, burn every 512 ticks, magic brightness, level 0 always lit) drives the new "Auto" light stage; shields have values and timers only (no frame art)
- Bottle button (empty flask on the floor); spells cannot yet fill a floor flask
- Sideways doors (2026-12-16; door 31,8 level 1 opens with the Iron Key, owner reports it correct): open/close in the four states, two halves drawn from CSBwin door tables (not DOS verified); buttons, key locks, switches, plates work (DungeonMap.cs, Doors.cs BlitSidewaysDoorHalves, Monsters.cs)
- Ven Potion and Ful Bomb floor art registered (DOS graphics 566 / 567, pixel-matched)
- Poison bomb throw: bursts and disappears (only creating it is approved)
- Lightning (0.17 s) and Weaken (0.21 s) bursts away from the party last as in the DOS clips; poison bolt keeps the seconds field
- Tools > Capture Throw Frames (Alt+T): 70 fps, playback time equals real time, saves to C:\Download (composed frames, not the screen)
- Tools > Champion Overview (Alt+C): skills, stats, max skill / resurrect / reincarnate / restore; ChampionOverviewWindow.cs, ViewportLayoutEditor.ChampionOverview.cs

## Move to runtime code (rule 18; owner commits before each step)
1. Potion, poison and shield formulas in `Assets/Scripts/Champions/PotionRules.cs`, called by ViewEdit: done 2026-12-12, waiting for owner check
2a. Live champion values in `Assets/Scripts/Champions/ChampionLiveState.cs` (ViewEdit forwards to it): done 2026-12-12, waiting for owner check
2b. Poison, attribute boost and shield timers, in ChampionLiveState.cs: done 2026-12-12, waiting for owner check
3. Champion stats and inventory, one piece at a time: 3a load, rank and mastery formulas and 3b item weight formulas in ChampionRules.cs done 2026-12-12, waiting for owner check; summing carried items moves with inventory
4a. Item records (`ItemRecords.cs`) and who carries what (`ChampionItemState.cs`), ViewEdit forwards: done and owner-checked 2026-12-12 (torch not yet tested). Then 4b slot rules, 4c pick up/place/swap, 4d load sum
4b. Slot rules (`ItemSlotRules.cs`), ViewEdit forwards: done and owner-checked 2026-12-12
4c (pick up/place) and 4d (load sum): done and owner-checked 2026-12-12.
One list (an item in a champion inventory belongs to him, whatever its origin): steps 1-3 done and owner-checked 2026-12-12 (`OccupiedSlots`, `ItemAt`). Next, with fresh usage: merge the three item lists into one.
Later, low priority (owner 2026-12-12): at light level L6, change the pure white of the wall images to a grey shade.
Early (first week or two): tiny test build that only shows the 320x200 screen

## Next (top 5)
Owner to do: record a large monster dying in DOSBox-X to check the death cloud time per picture (now 0.183 s as CSBwin); decide whether the Screamer burst stays (if so, move it to Approved and settle it against the approved fireball kill sequence).
Fireball parked, not built: armor/wounds (a power 1 fireball kills the whole party), monster damage, side views. Not tested: Revive item return, damage splashes, Revive button.
1. Next spell: owner to choose. Values from local CSBwin / ReDMCSB copies, never GitHub; do not guess damage or positions (owner 2026-12-13: no altar resurrection, players reload). Open check: DOS may let a bolt that runs out of range vanish without a burst.
2. Action rows gated by skill level: DOS action-set bytes 4/5 look like the minimum level of actions 2/3 (bit 7 = uses a charge), e.g. Sword PARRY 2, CHOP 3; which skill the level is measured in is unconfirmed
3. DOS experience still missing: Parry XP when a monster hits, stat increases on level-up; food and water drain (rule in HANDOFF.md 2026-12-28)
4. ROPE CLIMB DOWN: check DOS with/without a pit ahead, then descend one level without fall damage (pit landing table in archive)
5. Wand CALM/SPELLSHIELD effects (blue frame images, duration), FREEZE LIFE effect on creatures
Older backlog (D24 wall/stairs/door items, Slime, Waterskin, Wand art): `next_actions` in `Assets/Editor/Progression.json`.
Also open: merge the three item lists into one; fillable floor flasks; poison bomb cloud (needs DOS screenshots or ViewEdit alignment controls) and damage.

## History
`Assets/Editor/Progression.json` holds only open work (pending entries) and `next_actions`. No code reads it.
`Assets/Editor/Progression_Archive.json` holds all detailed entries. Search it by keyword (e.g. "door", "wand", "pit") only when working on that topic. Git log has every code change.

- Owner 2027-01-01: walking into a wall or closed door damages the two champions on that side as in DOS and shows it, with no sound (`DamagePreviewPartyByBump`). This replaces the earlier no-damage rule for collisions.
