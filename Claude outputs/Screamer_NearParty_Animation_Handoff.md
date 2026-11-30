# Screamer near-party animation — handoff for ChatGPT

Prepared by Claude (read-only research partner) on 2026-11-30 against the installed
`ViewportLayoutEditor.cs` (1,191,135 bytes, Progression checkpoint D24W).
Claude changed no project files. ChatGPT implements; the user installs and tests.

## Goal

When the party stands next to the Level 0 test Screamer, ViewEdit alternates its
native images `Screamer_F1_64x60` (graphic 603, standing) and
`Screamer_A1_64x60` (graphic 604, attack), and plays its attack sound once per
strike. Nothing else changes: no walking, no damage, no new menu entries.

## Behaviour (source: Research_Results/08_Monster_AI_and_Behavior.md)

CSBwin-derived, not checked against the DOS executable.

| Step | Rule | Screamer values |
|---|---|---|
| Notice | Party in the same row or column, orthogonal distance ≤ max(1, sight − light/2); 360° vision skips the facing test | sight 1 → adjacent only |
| First strike | After the move-to-attack delay + 0..1 ticks | 15–16 ticks ≈ 3.8–4.1 s |
| Strike (B-phase) | Strike if attackRange ≤ random(16)+1; attack bit set → draw A1 | always (range 1) |
| Pose reset (A-phase) | After the attack-to-move delay + 0..1 ticks; attack bit cleared → draw F1 | 2–3 ticks ≈ 0.5–0.8 s |
| Repeat | attackTicks + random(0..3) − 1 (+ (random&7) − 2 only if attackTicks > 15) | 9–12 ticks ≈ 2.3–3.1 s |
| Party leaves | Standing pose at once | — |

Tick = 0.255 s (CSBwin Normal speed). The DOS tick length is unverified, so it
lives in the data file, not in code.

Assumption to confirm against DOS: in the A/B timer split, a strike shows the
attack image only until the following A-phase pose update. The research states
"the next timer clears the bit" but doesn't settle the exact A/B spacing.

## Files

| File | Destination | Status |
|---|---|---|
| `DosMonsterBehaviourPreview.cs` | `C:\Unity\DM\Assets\Editor\` (default) | new, no MenuItem |
| `DosMonsterBehaviourData.json` | `C:\Unity\DM\Assets\Editor\` (default) | new data, Screamer only |
| `ViewportLayoutEditor.cs` | `C:\Unity\DM\Assets\Editor\` (default) | 5 small edits below |
| `Progression.json` | `C:\Unity\DM\Assets\Editor\` (default) | ChatGPT records the checkpoint |

## Edits to ViewportLayoutEditor.cs

Line numbers refer to the current installed file.

### 1. Register the update (OnEnable, around line 2217)

```csharp
    EditorApplication.update -= UpdateDosMonsterBehaviourPreview;
    EditorApplication.update += UpdateDosMonsterBehaviourPreview;
```

### 2. Unregister (OnDisable, around line 2267)

```csharp
    EditorApplication.update -= UpdateDosMonsterBehaviourPreview;
    DosMonsterBehaviourPreview.Reset();
```

### 3. New method (place next to BlitDosNativeMonstersIntoPreview, around line 20696)

```csharp
  private void UpdateDosMonsterBehaviourPreview()
  {
    if (EditorApplication.isPlayingOrWillChangePlaymode || previewMiniMap == null) return;
    if (dosMonsterPreviewData == null || dosMonsterPreviewData.placements == null) return;
    var placements = new List<(int level, int x, int y, int type)>();
    foreach (DosMonsterPlacementRow item in dosMonsterPreviewData.placements)
      if (item != null && item.count == 1 && item.stationary)
        placements.Add((item.level, item.x, item.y, item.type));
    // Light level is not modelled in ViewEdit yet: 0 (brightest). For the
    // Screamer the result is identical, since sight is clamped to at least 1.
    bool changed = DosMonsterBehaviourPreview.Update(EditorApplication.timeSinceStartup,
        previewDungeonLevel, previewX, previewY, placements, 0);
    // One attack sound per strike, from the behaviour data. Missing clip:
    // cyan once, silent, no substitute sound.
    foreach (string soundPath in DosMonsterBehaviourPreview.StrikeSoundsThisUpdate)
    {
      AudioClip clip = AssetDatabase.LoadAssetAtPath<AudioClip>(soundPath);
      if (clip == null) { ReportDosMonsterPreview("missing monster attack sound " + soundPath); continue; }
      PlayEditorPreviewClip(clip);
    }
    if (changed)
    {
      RefreshEditModePreview();
      RepaintGameViews();
      Repaint();
    }
  }
```

`dosMonsterPreviewData` is the cached field that `TryGetDosMonsterPreviewData`
fills (it is nulled on read failure at lines 20666/20673/20691). If the cache is
still empty on the first frame, the method returns and the next frame picks it up.

### 4. Use the live pose in BlitDosNativeMonstersIntoPreview

Before `int graphic = descriptor.frontGraphic;` (around line 20745):

```csharp
      bool attacking = DosMonsterBehaviourPreview.IsAttacking(
          item.level, item.x, item.y, item.type, item.attacking);
```

Then replace `item.attacking` with `attacking` in two places:
- `if (item.attacking)` → `if (attacking)` (around line 20746)
- the caption `(item.attacking ? " A" : " F")` → `(attacking ? " A" : " F")` (around line 20839)

The attack-graphic index arithmetic, `graphicFlags & 32` check, geometry,
6-bit scaling, distance palette, offsets and Set visibility stay unchanged.

### 5. Reset on level or map change

At the start of `TryLoadPreviewLevel(int level)` (line 15825):

```csharp
    DosMonsterBehaviourPreview.Reset();
```

## Sound

| Event | Asset | Status |
|---|---|---|
| Attack (each strike, when A1 appears) | `Assets/Audio/Attack_Screamer_-_Oitu.wav` | included |
| Movement (each step) | `Assets/Audio/Move_Screamer_-_Rockpile_-_Magenta_Worm_-_Pain_Rat_-_Ruster_-_Giant_Sco.wav` | walking stage, not included |

- The asset assignment follows the project's audio naming, which matches the
  PC/Amiga 3.x sound set (ScummVM sound names). The original per-creature
  `attackSound` bytes in graphic 0x22F (offset 676, byte 1) and the 8-entry map
  at offset 668 were never read, so the assignment is not executable-verified.
- Audibility: Manhattan distance, no wall/door/facing test (Sound research
  section 4). The full-volume/discard distances (`byte6`/`byte7`) weren't read.
  An adjacent party is assumed to hear at full volume. No attenuation is modelled.
- Existing `PlayEditorPreviewClip` is reused, as for the Undo Key sound (D24V1).
- Research_Results/Sound states that the Atari/CSBwin code has no movement
  sound. The DOS sample set does contain `Move_*` samples, so DOS behaviour
  differs and must be traced before the walking stage.

## Guardrails

- Data-driven: behaviour values only from `DosMonsterBehaviourData.json`.
  Missing/invalid file → one cyan Console line, animation disabled, the
  authored `attacking` flag is drawn (no fallback values).
- Types without a behaviour row keep their authored pose.
- No changes to rendering geometry, scaling, palettes, calibration, artwork,
  map data, doors or Tools menu (menu audit: no declarations added).
- The renderer still draws only centred F1/F2/F3 creatures, so the animation is
  visible when the party faces the Screamer from the adjacent square. From the
  side or from behind the logic still runs but nothing is drawn (existing scope).

## Not included (open research)

- Walking (Screamer move delay 120 ticks ≈ 30 s) and the corner step before an
  attack: the position-nibble → screen-corner mapping (graphic 0x22E) is unresolved.
- Damage, movement sound (with walking), light level and the facing test for non-360 creatures.

## Test

1. Level 0, stand at (14,5) facing North (Screamer at (14,4), F1).
   After about 4 s the Screamer switches to A1 for about half a second, then
   back to F1, repeating about every 3 s. Each switch to A1 plays
   `Attack_Screamer_-_Oitu.wav` once.
2. Step back to (14,6): F2 view, standing pose only (not adjacent).
3. Return to (14,5): the 4 s first-strike delay starts again.
4. Turn away and back: animation continues (360° vision), visible again when facing.
5. Rename `Attack_Screamer_-_Oitu.wav` temporarily: one cyan line, animation
   continues silently. Restore it.
6. Rename `DosMonsterBehaviourData.json` temporarily, Refresh: one cyan line,
   Screamer stays in the standing pose. Restore the file.
7. Regression: Screamer F1/F2/F3 geometry, distance palette and Set toggle
   unchanged; doors, Bread and Iron Lock unchanged.
