# Handoff 2027-01-02, 12:11 (newest; the older notes follow below)

## Done this session
- Checked Tools > Copy DOS to Unity (Alt+D): it reads DMSAVE.DAT directly from the D-Fend
  "Dungeon Master" folder (fixed path in DosRefWindow.cs). No copy into the project is needed.
- DMSAVE.DAT passes the champion data checksums. Party: Tiggy, Wuuf, Mophus, Gothmog.
- No code or save files changed.

## Not checked
- The copy itself was not run in Unity.

---

# Handoff 2026-12-28, 22:40, end of day (newest; the older notes follow below)

Read AGENTS.md first (rules and approved features). No git commit by the agent; the owner commits.

## Done today, confirmed by the owner
- Light rule: going from level 0 to any of levels 1-13 is D6; D1 with a full torch.
- Tools > Dos Ref (Alt+D): DOS save next to Unity per champion (experience, stats, food, water,
  spell chances). "Copy DOS to Unity" and "Undo copy". All values matched after copying.
- The copied state saved in a save slot comes back after a Unity restart and LOAD (all values matched).
- DOS save (read only; ask for folder access): see AGENTS.md Reference sources.

## Done today, not yet confirmed
- Food / water panel as DOS: full bar 95 px, (value + 1024) of 3072, yellow below 0, red below -512,
  bars, captions and 2 px shadows at the DOS positions (ViewportLayoutEditor.ChampionSheetRender.cs).
  Lengths matched in a screenshot before the move; the new positions are not checked.
- Dos Ref, latest looks: own power rune list with level right aligned, runes right aligned,
  line under every data row, wider first column.
- Copied values kept over a script recompile (not tested on purpose).

## Experience as DOS (built after 22:30, NOT compiled or tried)
- Rule from FIRES AddSkillExperience (file offset 0x1034e), same as CSBwin AdjustSkills:
  Assets/Scripts/Champions/ExperienceRules.cs. Level multiplier; skills 4-11 halved without a monster
  strike in 150 ticks; skills 4-19 doubled within 25 ticks of one.
- Temporary experience (counts for mastery, -1 every 64 ticks) in ChampionLiveState.cs; kept in save
  slots; Copy DOS to Unity takes it over.
- All gains go through AwardChampionSkillExperience. Throwing now trains Throw (skill 10) plus Ninja.
- Missing: Parry experience when a monster hits a champion (CSBwin Monster.cpp about line 4529),
  stat increases on level-up (CSBwin Magic.cpp LevelUp; confirm in DOS first).

## To check next time
0. Unity Console free of compile errors. Then cast a spell on level 1 in DOS and Unity and compare the
   experience in Dos Ref (random part 0-7).
1. Food / water panel against the owner's DOS screenshot (pixel compare). The POISONED label (owner's
   own invention, not moved) may touch the water bar shadow.
2. LOAD restores the world (doors, switches, items, monsters), still open from 2026-12-27.
3. Save screen changes and champion skill pulse from 2026-12-27.

## Notes
- Dos Ref files: Assets/Editor/DosRefWindow.cs, ViewportLayoutEditor.DosRef.cs, Assets/Scripts/Dos/DosSave.cs.
- Copied maximums and attributes are read through DosRef... helpers (ChampionStats.cs, Magic.cs,
  ChampionOverview.cs). Not copied: luck, inventory. PartyState.cs load still uses definition values.
- The values are lost on Unity restart unless saved in a slot (or copy again).
- Spell chances in Dos Ref are computed by the window itself; they do not test Unity's casting.

## Offered, not decided: food and water drain (Unity has none)
DOS PC 3.4 rule, read from Research_Results/FIRES/FIRES_UNPACKED.EXE (about file offset 0x11bf9-0x11d1e,
part of the champion time update; champion food at +0x42, water at +0x44):
- Loop counter n starts at 4 and is higher the lower the stamina is; it runs down while the loop repeats.
- Food below -512: minus 2 only when n <= 4. Otherwise minus 2 when n <= 4, else n / 2.
- Water below -512: minus 1 only when n <= 4. Otherwise minus 1 when n <= 4, else n / 4
  (CSBwin Code17818.cpp says n / 2: use DOS).
- Floor -1024. Read the whole routine before building it.
- Bar drawing: file offset 0x1b119, full width from zone 102 of layout resource 696 (95 x 6).

---

# Handoff 2026-12-27, 22:10 (newest; the older notes follow below)

Read AGENTS.md first (rules and approved features). Unity compiled today's last code at 22:09.

## Save slot screen (diskette on the champion sheet)
Owner approved the screen; the full rules are in AGENTS.md "Save slot screen".
Code: Assets/Editor/DmSaveSlotsWindow.cs, ViewportLayoutEditor.SaveMenu.cs, SaveSlots.cs, WorldSave.cs.

Changed this evening, not yet confirmed by the owner:
- Every save closes the screen and the champion's inventory.
- RESET > DELETE ALL: deletes all saves, saves the current game into slot 1, closes.
- DELETE replaces the CANCEL button: asks, removes the selected save only, screen stays open.
- Right mouse = cancel (closes the question, else the screen).
- Double click on the empty slot (picture or "NOT SAVED YET") saves.
- The field behind "NOT SAVED YET" pulses orange to yellow every 3 s, black lettering.

## Light (new owner rule, not yet tested)
- Stairs from level 0 to level 1: D6 unless a torch is in a hand. The D1-D6 click light is dropped;
  Illumulet and running spells still count (ViewportLayoutEditor.Magic.cs, DropClickLightOnEnteringLevelOne).

## To check next time
1. Level 0 down to level 1 without a torch (D6), then with a torch in hand.
2. The evening changes to the save screen listed above.
3. LOAD restores the world: change doors, switches, items, monsters on one level, save on another,
   change again, load. Running spells are not saved. Levels now keep their state when revisited.
4. Champion skill pulse in the left panel (test: Tools > Temp Test Tiggy Fighter).

## Open
- Remove Tools > Temp Test Tiggy Fighter (ViewportLayoutEditor.SkillPulse.cs) once the pulse is checked.
- Offered, not decided: Cloak of Night +8 Dexterity and other worn-item bonuses.
- Offered, not decided: move Tools/DM/Save Viewport Screenshot directly under Tools.
- Owner may delete the unused Assets/Art/Interface/SaveMenu_224x136.png.

---

# Handoff 2026-12-26

## Done today (on disk, NOT yet checked by the owner unless noted)
- Fire, lightning and poison spell damage on monsters (SpellDamageRules.cs, ViewportLayoutEditor.SpellDamage.cs).
- Screamer attack on champions (MonsterAttackRules.cs, ViewportLayoutEditor.MonsterAttacks.cs).
- Tools > Monster Overview, Alt+M (MonsterOverviewWindow.cs, MonsterTuning.cs, MonsterTuning.json):
  original columns keep DOS values; "+" fields tune Monster + mode (health, defense, attack, poison,
  sight, move s, attack s, damage %); limits, pulse, Pop04, Tab/Enter focus, tooltips.
- ViewEdit button renamed "Monster Dos" / "Monster +". It only changes the mode (no reset, no kill).

## To check in Unity tomorrow
- Console free of compile errors.
- Monster Overview: typing, Tab, Enter, Reset, wrong input, tooltips, +Move s / +Attack s.
- Spell damage and Screamer attack in ViewEdit.

## Open
- +Poison has no effect (monsters cannot poison champions yet).
- Only the Screamer can damage champions; other monster attacks not built.
- Saved tuning is in Assets/Editor/MonsterTuning.json (check the Screamer row before testing).

---

# Handoff (2026-12-14)

Unity remake of Dungeon Master, project `C:\Unity\DM`. The playable version is the editor preview
("ViewEdit" window, `Assets/Editor/ViewportLayoutEditor.*.cs`), not Play mode.
Behaviour follows the DOS version (CSBwin as reference).

## Done and approved by the owner
- Light levels D1-D6, Torch spell (FUL), Light spell (OH IR RA), hand torches, Illumulet (+12 while worn).
- Clicking D1-D6 cancels spell light timers and moves held torches to the backpack.

## Done, not separately approved
- Darkness spell (DES IR SAR) follows the DOS version.
- Monster sight depends on the light level.
- Illumulet name shows as "ILLUMULET" (last change, not yet checked on screen).

## Note
- Level 0 (Hall of Champions) is always D1; test lighting on level 1 or deeper.

## Session 2026-12-24 (items; not all checked in ViewEdit)
- Owner reports: all items are registered and showing.
- Potions removed from the item list and floor art registry: Um, Des, Zo, Mon, Kath/Pew/Ra Bomb (no spell makes them; Ful Bomb kept as a damage item). Item "Water" removed (no art, no code use).
- Spelling is Zokathra (runes ZO KATH RA): code, item list, floor art, cursor icon renamed.
- Vi Potion from the item picker drinks correctly. Zo/Um/Des/Sar are not drinkable in DOS.
- Potion power is kept in memory only: after a script recompile an existing potion cannot be drunk (console: "no power stored"). Persisting it is not decided.
- No spell makes water; flasks and waterskins are filled at fountains.

## Open
- Delete in Unity: Assets/Art/Spells/ZOKATRA_Spell_16X16.png, Assets/Art/Keys/Winged_Key_16x16.png.png, Square_Key_16x16.png.png (correct copies exist).
- Assets/Art/Keys/Tourquoise_Key_16x16.png.png has a doubled extension; no correct copy yet.

## Next topic
- How weapons in the champion's right hand show in the action menu.
