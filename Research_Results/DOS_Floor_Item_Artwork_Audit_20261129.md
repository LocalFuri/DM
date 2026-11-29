# DOS floor-item artwork audit

Source: Art.zip; D24E ItemArtworkRegistry.json; DOS_Graphics_Catalogue_Names_20261129-154904.zip embedded indexed graphics (IDs 498–583).
Method: exact RGBA comparison ignoring RGB under fully transparent pixels, DOS transparency index 10; second pass compares tight opaque bounding boxes. Matching graphic ID is a pixel match, not independent verification of item-to-object mapping. No source PNGs or project files modified.

## Registered artwork

| Item | Path | Actual size | Exact DOS IDs | Border-only DOS IDs | Status |
|---|---|---|---|---|---|
| Samurai Sword | `Art/Weapons/Sword_F1_80x8.png` | (80, 8) | — | 511 | Padding differs |
| Ghi Trousers | `Art/Armor/Ghi_Trousers_64x16.png` | (64, 16) | 523 | 523 | Exact |
| Ghi Body | `Art/Armor/Ghi_Trousers_64x16.png` | (64, 16) | 523 | 523 | Exact |
| Ghi | `Art/Armor/Ghi_Trousers_64x16.png` | (64, 16) | 523 | 523 | Exact |
| Mail Aketon | `Art/Armor/Mail_Aketon_F1_59x21.png` | (59, 21) | 518 | 518 | Exact |
| Hosen | `Art/Armor/Mail_Aketon_F1_59x21.png` | (59, 21) | 518 | 518 | Exact |
| Blue Pants | `Art/Armor/Blue_Pants_F1_61x18.png` | (61, 18) | 568 | 568 | Exact |
| Torch | `Art/Weapons/Torch_Ground_61x7.png` | (61, 7) | 534 | 534 | Exact |
| Barbarian Hide | `Art/Armor/Barbarian_Hide_F1_64x16.png` | (64, 16) | 522 | 522 | Exact |
| Bezerker Helm | `Art/Armor/Bezerker_Helm_F1_32x20.png` | (32, 20) | 508 | 508 | Exact |
| Sandals | `Art/Armor/Sandals_F1_44x16.png` | (44, 16) | 554 | 554 | Exact |
| Arrow | `Art/Weapons/Arrow_F1_46x5.png` | (46, 5) | 515 | 515 | Exact |
| Club | `Art/Weapons/Club_F1_64x10.png` | (64, 10) | 542 | 542 | Exact |
| Leather Jerkin | `Art/Armor/Leather_Jerkin_F1_64x16.png` | (64, 16) | 522 | 522 | Exact |
| Silk Shirt | `Art/Armor/Ghi_Body_64x16.png` | (64, 16) | 523 | 523 | Exact |
| Gunna | `Art/Armor/Gunna_64x18_F1.png` | (64, 18) | — | 568 | Padding differs |
| Moonstone | `Art/Amulets/Moonstone_F1_16x8.png` | (16, 8) | 557 | 557 | Exact |
| Leather Pants | `Art/Armor/Leather_Pants_F1_64x16.png` | (64, 16) | 522 | 522 | Exact |
| Leather Boots | `Art/Armor/Leather_Boots_F1_74x24.png` | (74, 24) | 507 | 507 | Exact |
| Tunic | `Art/Armor/Gunna_64x18_F1.png` | (64, 18) | — | 568 | Padding differs |
| Rabbit's Foot | `Art/Misc/Rabbits_Foot_F1_16x7.png` | (16, 7) | 572 | 572 | Exact |
| Suede Boots | `Art/Armor/Suede_Boots_F1_74x24.png` | (74, 24) | 528 | 528 | Exact |
| Sling | `Art/Weapons/Sling_F1_64x4.png` | (64, 4) | 510 | 510 | Exact |
| Staff | `Art/Weapons/Sling_F1_64x4.png` | (64, 4) | 510 | 510 | Exact |
| Robe | `Art/Armor/Ghi_Trousers_64x16.png` | (64, 16) | 523 | 523 | Exact |
| Robe (Legs) | `Art/Armor/Ghi_Trousers_64x16.png` | (64, 16) | 523 | 523 | Exact |
| Robe Body | `Art/Armor/Ghi_Trousers_64x16.png` | (64, 16) | 523 | 523 | Exact |
| Robe (Body) | `Art/Armor/Ghi_Trousers_64x16.png` | (64, 16) | 523 | 523 | Exact |
| Magical Box (Blue) | `Art/Misc/Magical_Box_Blue_F1_15x13.png` | (15, 13) | 578 | 578 | Exact |
| Blue Magical Box | `Art/Misc/Magical_Box_Blue_F1_15x13.png` | (15, 13) | 578 | 578 | Exact |
| Magical Box (Green) | `Art/Misc/Magical_Box_Green_F1_15x13.png` | (15, 13) | 562 | 562 | Exact |
| Green Magical Box | `Art/Misc/Magical_Box_Green_F1_15x13.png` | (15, 13) | 562 | 562 | Exact |
| Tabard | `Art/Armor/Ghi_Body_64x16.png` | (64, 16) | 523 | 523 | Exact |
| Apple | `Art/Food/Apple_F1_32x13.png` | (32, 13) | — | 526 | Padding differs |
| Elven Doublet | `Art/Armor/Elven_Doublet_F1_64x16.png` | (64, 16) | 506 | 506 | Exact |
| Throwing Star | `Art/Weapons/Throwing_Star_F1_15x9.png` | (15, 9) | 548 | 548 | Exact |
| Dagger | `Art/Weapons/Dagger_F1_26x9.png` | (26, 9) | 516 | 516 | Exact |
| Hide Shield | `Art/Armor/Hide_Shield_F1_57x23.png` | (57, 23) | 553 | 553 | Exact |
| Halter | `Art/Armor/Halter_F1_55x17.png` | (55, 17) | 583 | 583 | Exact |
| Kirtle | `Art/Armor/Kirtle_F1_64x18.png` | (64, 18) | — | 568 | Padding differs |
| Wand | `Art/Weapons/Wand_F1_22x3.png` | (22, 3) | — | — | No exact or border-only match |
| Cloak of Night | `Art/Armor/Leather_Jerkin_F1_64x16.png` | (64, 16) | 522 | 522 | Exact |
| Elven Huke | `Art/Armor/Elven_Huke_F1_64x16.png` | (64, 16) | 506 | 506 | Exact |
| Elven Boots | `Art/Armor/Elven_Boots_F1_48x25.png` | (48, 25) | 556 | 556 | Exact |
| Bow | `Art/Weapons/Bow_F1_80x17.png` | (80, 17) | 513 | 513 | Exact |
| Poison Dart | `Art/Weapons/Poison_Dart_F1_32x5.png` | (32, 5) | 547 | 547 | Exact |
| Rope | `Art/Misc/Rope_F1_32x15.png` | (32, 15) | 571 | 571 | Exact |
| Choker | `Art/Amulets/Choker_F1_16x9.png` | (16, 9) | — | 574 | Padding differs |
| Sword | `Art/Weapons/Sword_F1_72x8.png` | missing | — | — | Missing |
| Corn | `Art/Food/Corn_F1_32x10.png` | (32, 10) | — | 527 | Padding differs |
| Bread | `Art/Food/Bread_F1_27x16.png` | (27, 16) | 524 | 524 | Exact |
| Cheese | `Art/Food/Cheese_F1_32x15.png` | (32, 15) | — | 525 | Padding differs |
| Dragon Steak | `Art/Food/Dragon_Steak_F1_32x10.png` | (32, 10) | — | 565 | Padding differs |
| Drumstick | `Art/Food/Drumstick_F1_32x11.png` | (32, 11) | — | — | No exact or border-only match |
| Screamer Slice | `Art/Food/Screamer_Slice_F1_32x24.png` | (32, 24) | — | 570 | Padding differs |
| Worm Round | `Art/Food/Worm_Round_F1_32x23.png` | (32, 23) | — | 569 | Padding differs |
| Axe | `Art/Weapons/Axe_F1_64x17.png` | (64, 17) | 512 | 512 | Exact |
| Waterskin | `Art/Misc/Waterskin_Full_F1_48x13.png` | (48, 13) | — | 505 | Padding differs |
| Waterskin Empty | `Art/Misc/Waterskin_empty_48x14.png` | (48, 14) | — | 535 | Padding differs |
| Scroll | `Art/Misc/Scroll_F1_48x8.png` | (48, 8) | — | 500 | Padding differs |
| Gold Key | `Art/Keys/Gold_Key_F1_16x5.png` | (16, 5) | 561 | 561 | Exact |

## Additional candidate images (not registered by exact path; excludes 16×16 images)

| Path | Actual size | Exact DOS IDs | Border-only DOS IDs | Status |
|---|---|---|---|---|
| `Art/Amulets/Ekkhard_Cross_32x9.png` | (32, 9) | 514 | 514 | Exact |
| `Art/Armor/Armet_Floor_34x20.png` | (34, 20) | 551 | 551 | Exact |
| `Art/Armor/Boots_of Speed_48x28.png` | (48, 28) | 580 | 580 | Exact |
| `Art/Armor/Buckler_57x23.png` | (57, 23) | 553 | 553 | Exact |
| `Art/Armor/Crown_of_Nerra_23x14.png` | (23, 14) | 552 | 552 | Exact |
| `Art/Armor/Greave_of_Lyte_64x25.png` | (64, 25) | 555 | 555 | Exact |
| `Art/Armor/Helm_32x20.png` | (32, 20) | 508 | 508 | Exact |
| `Art/Armor/Mithral_Floor_59x21.png` | (59, 21) | 518 | 518 | Exact |
| `Art/Armor/Plate_Helm_34x20.png` | (34, 20) | — | — | No match (may be derived artwork or another asset type) |
| `Art/Armor/Plate_of_Lyte_59x25.png` | (59, 25) | 519 | 519 | Exact |
| `Art/Armor/Powertowers_55x26.png` | (55, 26) | 521 | 521 | Exact |
| `Art/Armor/Shield_70x20.png` | (70, 20) | — | — | No match (may be derived artwork or another asset type) |
| `Art/Armor/Wooden_Shield_70x20.png` | (70, 20) | 509 | 509 | Exact |
| `Art/Keys/Topaz_Key_16x16.png` | (16, 5) | — | — | No match (may be derived artwork or another asset type) |
| `Art/Misc/Ashes_48x14.png` | (48, 14) | 539 | 539 | Exact |
| `Art/Misc/Blue_Gem_11x8.png` | (11, 8) | 502 | 502 | Exact |
| `Art/Misc/Champion_Bones_80x20.png` | (80, 20) | 540 | 540 | Exact |
| `Art/Misc/Chest_47x27.png` | (47, 27) | 498 | 498 | Exact |
| `Art/Misc/Chest_In_Alcove_43x27.png` | (43, 27) | 499 | 499 | Exact |
| `Art/Misc/Coin_Gold_F1_10x4.png` | (10, 4) | — | — | No match (may be derived artwork or another asset type) |
| `Art/Misc/Coin_Silver_F1_9x4.png` | (9, 4) | — | — | No match (may be derived artwork or another asset type) |
| `Art/Misc/Compass_16x7.png` | (16, 7) | 533 | 533 | Exact |
| `Art/Misc/Corbamite_16x15.png` | (16, 15) | 573 | 573 | Exact |
| `Art/Misc/CSB_Floor_G362_F2_30x5_transparent.png` | (30, 5) | — | — | No match (may be derived artwork or another asset type) |
| `Art/Misc/CSB_Floor_G362_F3_24x4_transparent.png` | (24, 4) | — | — | No match (may be derived artwork or another asset type) |
| `Art/Misc/Gold_Coin_10x4.png` | (10, 4) | 503 | 503 | Exact |
| `Art/Misc/Green_Gem_11x8.png` | (11, 8) | 560 | 560 | Exact |
| `Art/Misc/Lock_Picks_15x8.png` | (15, 8) | 576 | 576 | Exact |
| `Art/Misc/Magnifier_17x9.png` | (17, 9) | 577 | 577 | Exact |
| `Art/Misc/Mirror_of_Dawn_30x13.png` | (30, 13) | 563 | 563 | Exact |
| `Art/Misc/Moonstone_16x8.png` | (16, 8) | 557 | 557 | Exact |
| `Art/Misc/Orange_Gem_11x8.png` | (11, 8) | 559 | 559 | Exact |
| `Art/Misc/Scroll_F2_30x5.png` | (30, 5) | — | — | No match (may be derived artwork or another asset type) |
| `Art/Misc/Scroll_F3_24x4.png` | (24, 4) | — | — | No match (may be derived artwork or another asset type) |
| `Art/Misc/Silver_Coin_9x4.png` | (9, 4) | 582 | 582 | Exact |
| `Art/Misc/Waterskin_F2_19x7.png` | (19, 7) | — | — | No match (may be derived artwork or another asset type) |
| `Art/Misc/Waterskin_F3_12x5.png` | (12, 5) | — | — | No match (may be derived artwork or another asset type) |
| `Art/Misc/Waterskin_full_48x13.png` | (48, 13) | — | 505 | Padding differs |
| `Art/Potions/Ful_Bomb_16x17.png` | (16, 17) | — | — | No match (may be derived artwork or another asset type) |
| `Art/Potions/Potion_Empty_F1_16x18.png` | (16, 18) | — | — | No match (may be derived artwork or another asset type) |
| `Art/Potions/Potion_Water_16x18.png` | (16, 18) | — | — | No match (may be derived artwork or another asset type) |
| `Art/Potions/Ven_Potion_16x18.png` | (16, 18) | — | — | No match (may be derived artwork or another asset type) |
| `Art/Weapons/Blade_72x8.png` | (72, 8) | 511 | 511 | Exact |
| `Art/Weapons/Boulder_23x14.png` | (23, 14) | 575 | 575 | Exact |
| `Art/Weapons/Conduit_64x14.png` | (64, 14) | 550 | 550 | Exact |
| `Art/Weapons/Crossbow_73x25.png` | (73, 25) | 544 | 544 | Exact |
| `Art/Weapons/Firestaff_complete_73x13.png` | (73, 13) | 581 | 581 | Exact |
| `Art/Weapons/Firestaff_uncomplete_71x9.png` | (71, 9) | 538 | 538 | Exact |
| `Art/Weapons/Horn_of_Fear_32x14.png` | (32, 14) | 564 | 564 | Exact |
| `Art/Weapons/Mace_of_Order_64x14.png` | (64, 14) | 520 | 520 | Exact |
| `Art/Weapons/Morningstar_77x16.png` | (77, 16) | 532 | 532 | Exact |
| `Art/Weapons/Rock_13x7.png` | (13, 7) | — | — | No match (may be derived artwork or another asset type) |
| `Art/Weapons/Sceptre_of_Lyf_73x9.png` | (73, 9) | 529 | 529 | Exact |
| `Art/Weapons/Slayer_Dart_47x7.png` | (47, 7) | 545 | 545 | Exact |
| `Art/Weapons/SPEEDBOW_72x72.png` | (73, 25) | — | — | No match (may be derived artwork or another asset type) |
| `Art/Weapons/Staff_of_Manar_64x4.png` | (64, 4) | 510 | 510 | Exact |
| `Art/Weapons/Stick_60x11.png` | (60, 11) | 549 | 549 | Exact |
| `Art/Weapons/Stone_Club_63x19.png` | (63, 19) | 543 | 543 | Exact |
| `Art/Weapons/Teowand_22x3.png` | (22, 3) | 530 | 530 | Exact |
| `Art/Weapons/Vorpal_Blade_80x15.png` | (80, 15) | 541 | 541 | Exact |

## Limitations
- This is a pixel and dimension audit, not a proof of historical CSBwin provenance or correctness of every registry alias.
- Existing derived F2/F3 images are not expected to match native DOS bitmaps.
- Unregistered 16×16 artwork was excluded because it may represent inventory icons; this is not a complete audit of all 180 object descriptors.
- Wand vs DOS 530: 4 RGBA pixels differ after ignoring transparent RGB. Drumstick vs DOS 504: 329 of 352 pixels differ.
- Sword registry path is missing; Art/Weapons/Blade_72x8.png exactly matches DOS 511.
- No renderer, registry or Progression.json changes made.
