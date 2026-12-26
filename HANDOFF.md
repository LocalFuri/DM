# Handoff 2026-12-26 (newest; the older notes follow below)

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
