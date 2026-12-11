# 12 - DOS spell table and mana costs

Source: DOS 3.4 engine `Research_Results/FIRES_UNPACKED.EXE` (decoded 2026-12-11 by Claude).
Layout cross-checked against CSBwin (`CSB.h` struct SPELL, `CSBCode.cpp` TAG01b990 rune mana).

## Mana cost per rune (file offset 165004)
- Power runes Lo Um On Ee Pal Mon: 1 2 3 4 5 6 (not multiplied).
- Base cost, then cost = base * multiplier[power] >> 3, multiplier = 8 12 16 20 24 28 (Lo..Mon).
- Ya 2, Vi 3, Oh 4, Ful 5, Des 6, Zo 7; Ven 4, Ew 5, Kath 6, Ir 7, Bro 7, Gor 9; Ku 2, Ros 2, Dain 3, Neta 4, Ra 6, Sar 7.
- Mana is spent rune by rune when each rune is clicked (CSBwin TAG01b990).
- `Assets/Scripts/Magic/SpellData.cs` uses exactly these values.

## Spell table (file offset 165028, 25 x 8 bytes)
Entry: spell id (4 bytes LE, runes 2-4 as 0x60 + rune index), difficulty byte, skill byte, word6
(bits 0-3 type: 1 = potion (needs flask), 2 = missile, 3 = other; bits 4-9 = missile/effect subtype; bits 10-15 = caster recovery time).
Skill: 2/3 = base Priest/Wizard; 12-15 Priest subskills (13 Heal, 15 Defend); 16-19 Wizard subskills.

| # | Spell | Runes | Class | Skill | Difficulty | Type | Subtype | Recovery | Mana Lo/Um/On/Ee/Pal/Mon |
|---|---|---|---|---|---|---|---|---|---|
| 0 | Party Shield | Ya Ir | Priest | 15 | 2 | 3 | 4 | 30 | 10 / 15 / 21 / 26 / 32 / 37 |
| 1 | Magic Footprints | Ya Bro Ros | Wizard | 18 | 1 | 3 | 6 | 18 | 12 / 18 / 25 / 31 / 38 / 44 |
| 2 | Invisibility | Oh Ew Sar | Wizard | 17 | 3 | 3 | 3 | 45 | 17 / 25 / 35 / 43 / 53 / 61 |
| 3 | Poison Cloud | Oh Ven | Wizard | 19 | 3 | 2 | 7 | 27 | 9 / 14 / 19 / 24 / 29 / 34 |
| 4 | See Through Walls (Magic Vision) | Oh Ew Ra | Wizard | 18 | 3 | 3 | 2 | 33 | 16 / 24 / 33 / 41 / 50 / 58 |
| 5 | Lightning Bolt | Oh Kath Ra | Wizard | 17 | 4 | 2 | 2 | 30 | 17 / 26 / 35 / 44 / 53 / 62 |
| 6 | Light | Oh Ir Ra | Wizard | 17 | 4 | 3 | 0 | 22 | 18 / 27 / 37 / 46 / 56 / 65 |
| 7 | Magic Torch | Ful | Wizard | 16 | 1 | 3 | 5 | 15 | 6 / 9 / 13 / 16 / 20 / 23 |
| 8 | Fireball | Ful Ir | Wizard | 16 | 3 | 2 | 0 | 42 | 13 / 19 / 27 / 33 / 41 / 47 |
| 9 | Strength Potion | Ful Bro Ku | Priest | 13 | 4 | 1 | 7 | 15 | 15 / 22 / 31 / 38 / 47 / 54 |
| 10 | Fire Shield | Ful Bro Neta | Priest | 15 | 4 | 3 | 8 | 28 | 17 / 25 / 35 / 43 / 53 / 61 |
| 11 | Weaken Nonmaterial Beings | Des Ew | Wizard | 18 | 1 | 2 | 3 | 20 | 12 / 18 / 25 / 31 / 38 / 44 |
| 12 | Poison Bolt | Des Ven | Wizard | 19 | 1 | 2 | 6 | 16 | 11 / 17 / 23 / 29 / 35 / 41 |
| 13 | Darkness | Des Ir Sar | Priest | 15 | 1 | 3 | 1 | 12 | 21 / 31 / 43 / 53 / 65 / 75 |
| 14 | Open Door | Zo | Wizard | 17 | 1 | 2 | 4 | 15 | 8 / 12 / 17 / 21 / 26 / 30 |
| 15 | Shield Potion | Ya Bro | Priest | 15 | 2 | 1 | 12 | 25 | 10 / 15 / 21 / 26 / 32 / 37 |
| 16 | Stamina Potion | Ya | Priest | 13 | 2 | 1 | 11 | 15 | 3 / 5 / 7 / 9 / 11 / 13 |
| 17 | Wisdom Potion | Ya Bro Dain | Priest | 13 | 4 | 1 | 8 | 15 | 13 / 19 / 27 / 33 / 41 / 47 |
| 18 | Vitality Potion | Ya Bro Neta | Priest | 13 | 4 | 1 | 9 | 15 | 14 / 21 / 29 / 36 / 44 / 51 |
| 19 | Health Potion | Vi | Priest | 13 | 1 | 1 | 14 | 32 | 4 / 6 / 9 / 11 / 14 / 16 |
| 20 | Cure Poison Potion | Vi Bro | Priest | 13 | 1 | 1 | 10 | 26 | 11 / 16 / 23 / 28 / 35 / 40 |
| 21 | Dexterity Potion | Oh Bro Ros | Priest | 13 | 4 | 1 | 6 | 15 | 14 / 21 / 29 / 36 / 44 / 51 |
| 22 | Mana Potion | Zo Bro Ra | Priest | 2 | 3 | 1 | 13 | 63 | 21 / 31 / 43 / 53 / 65 / 75 |
| 23 | Poison Potion | Zo Ven | Wizard | 19 | 2 | 1 | 3 | 30 | 12 / 18 / 25 / 31 / 38 / 44 |
| 24 | Create Zokathra | Zo Kath Ra | Wizard | 3 | 0 | 3 | 7 | 15 | 20 / 30 / 41 / 51 / 62 / 72 |

## Notes
- Fire Shield (Ful Bro Neta) is a Priest spell (skill 15); SpellData.cs corrected 2026-12-11.
- Effects, durations, XP and difficulty checks: CSBwin Magic.cpp (AttackWithSpell, CharacterThrowsSpell) / ReDMCSB, not yet extracted.
