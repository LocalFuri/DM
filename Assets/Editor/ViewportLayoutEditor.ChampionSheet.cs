using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using DM.Champions;
using DM.Dungeon;
using DM.Heroes;
using DM.Rendering;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

// Part of ViewportLayoutEditor (partial class). Champion sheet, party status, food/water, resurrect.
// Calibration constants written by Apply buttons and the REF block stay in
// ViewportLayoutEditor.cs, because the editor rewrites that file.
public partial class ViewportLayoutEditor
{

  private int GetChampionWater(string championName)
  {
    return previewChampionWater.TryGetValue(championName ?? "", out int water)
        ? water
        : resurrectedChampionNames.Contains(NormalizeChampionAssetKey(championName))
            ? ChampionMaximumWater : ChampionWaterStart;
  }

  private int GetOrInitializeChampionFood(string championName)
  {
    string key = championName ?? "";
    if (!previewChampionFood.TryGetValue(key, out int current))
    {
      current = resurrectedChampionNames.Contains(NormalizeChampionAssetKey(championName))
          ? ChampionMaximumFood : ChampionFoodVisualTestStart;
      previewChampionFood[key] = current;
    }
    return current;
  }

  // A wall's mirror choice belongs to a particular viewing pose. Persisting
  // it under a pose key leaves other levels, directions, and wall recipes alone.
  private string GetLeftS3MirrorCalibrationKey()
  {
    return "WallMirror_LeftS3_L" + previewDungeonLevel
        + "_X" + previewX + "_Y" + previewY
        + "_F" + (int)previewFacing;
  }

  private bool TryGetAppliedLeftS3Mirror(out bool mirror)
  {
    return TryGetAppliedLeftS3Calibration(
        out int ignoredX, out int ignoredY, out mirror);
  }

  private double championRightHandledAt;

  // DOS right button (owner 2026-12-12): on a champion's status box it opens
  // his inventory, or closes it if already open; anywhere else it closes an
  // open inventory, or opens the party leader's. Works while holding an item.
  private static bool DispatchGameViewChampionRightClick(EditorWindow gameView,
      Vector2 windowMouse, Event imguiEvent,
      UnityEngine.UIElements.PointerDownEvent pointerEvent)
  {
    ViewportLayoutEditor window = FindOpenViewEditWindow();
    if (window == null || window.layout == null || gameView == null
        || !window.TryGetLogical320x200FromGameView(gameView, windowMouse, out Vector2 logical)
        || logical.x < 0f || logical.x >= PreviewWidth
        || logical.y < 0f || logical.y >= PreviewHeight)
      return false;

    // One press can arrive through both Game View hooks; do not toggle twice.
    if (EditorApplication.timeSinceStartup - window.championRightHandledAt
        < PartyFormationDuplicatePressSeconds)
    {
      imguiEvent?.Use();
      pointerEvent?.StopPropagation();
      return true;
    }

    HeroDefinition hero = null;
    if (!window.reincarnationNaming && logical.y < PartyStatusHeight
        && logical.x < 4 * PartyStatusPitch && logical.x % PartyStatusPitch < PartyStatusWidth)
      hero = window.GetResurrectedPartyChampion(
          window.GetPartySlotAtStatusColumn((int)logical.x / PartyStatusPitch));

    if (hero == null && window.championSheetVisible)
      window.CloseChampionSheetByPlayer();
    else if (hero == null)
    {
      // Existing dungeon right-click actions come first.
      if (DispatchGameViewDungeonRightClick(gameView, windowMouse, imguiEvent, pointerEvent))
      {
        window.championRightHandledAt = EditorApplication.timeSinceStartup;
        return true;
      }
      hero = window.GetResurrectedPartyChampion(window.partyLeaderIndex);
      if (hero == null) return false;
      window.OpenChampionSheetFor(hero);
    }
    else if (window.championSheetVisible && window.championSheetName == hero.Name)
      window.CloseChampionSheetByPlayer();
    else
      window.OpenChampionSheetFor(hero);

    window.championRightHandledAt = EditorApplication.timeSinceStartup;
    UpdateHeldItemPointerOverlay(gameView, windowMouse);
    imguiEvent?.Use();
    pointerEvent?.StopPropagation();
    gameView.Repaint();
    RepaintGameViews();
    return true;
  }

  private static bool DispatchGameViewChampionEyeRelease(
      EditorWindow gameView,
      Vector2 windowMouse,
      Event imguiEvent,
      UnityEngine.UIElements.PointerUpEvent pointerEvent)
  {
    ViewportLayoutEditor window = FindOpenViewEditWindow();
    if (window == null
        || !window.championSheetVisible
        || (!window.championEyePressed && !window.championMouthPressed))
    {
      return false;
    }

    if (window.championEyePressed)
    {
      window.championEyePressed = false;
      window.previewReadingScrollText = null;
      window.championHeldItemOverEye = false;
      window.championEyeMoved = false;
      window.championEyeMiddle = true;
      window.championEyeStatsVisible = false; // Owner 2027-01-01: stats only while held.
    }

    if (window.championMouthPressed)
      window.championMouthPressed = false;

    window.PresentEditModePreviewToGameView();

    if (imguiEvent != null)
      imguiEvent.Use();

    if (pointerEvent != null)
      pointerEvent.StopPropagation();

    if (gameView != null)
      gameView.Repaint();
    window.Repaint();
    RepaintGameViews();
    return true;
  }

  /// <summary>
  /// Player-requested exit from the Champion Mirror sheet. CANCEL and Escape
  /// both use this exact path so they close identically and play pop04.wav once.
  /// Automatic closes (pose changes, invalid state) remain silent.
  /// </summary>
  private void CloseChampionSheetByPlayer()
  {
    if (reincarnationNaming)
    {
      reincarnationNaming = false;
      PlayChampionExitSound();
      PresentEditModePreviewToGameView();
      Repaint();
      return;
    }
    // Owner 2027-01-01: closing a party champion's inventory is silent; leaving
    // a mirror without resurrecting keeps the sound.
    CloseChampionSheet(!IsPreviewChampionTaken(championSheetName));
  }

  /// <summary>
  /// Shared close path for CANCEL/Escape (exit sound) and RESURRECT
  /// (no exit sound; ResurrectSnd.wav has already been played).
  /// </summary>
  private void CloseChampionSheet(bool playExitSound)
  {
    if (!championSheetVisible)
      return;

    reincarnationNaming = false;
    championSheetVisible = false;
    championSheetName = null;
    championEyeMoved = false;
    championHeldItemOverEye = false;
    championEyeMiddle = false;
    championEyeStatsVisible = false;
    championEyePressed = false;
    championMouthPressed = false;
    if (playExitSound)
      PlayChampionExitSound();
    SaveSessionPrefs();
    PresentEditModePreviewToGameView();
    Repaint();
  }

  /// <summary>
  /// DOS PC 3.4 RESURRECT (ReDMCSB REVIVE.C F0282, command C160).
  /// The candidate is already in the party with his items; he stays unchanged.
  /// The mirror is disabled (renders frame only and is no longer clickable),
  /// the first champion becomes leader, "NAME RESURRECTED." is printed in
  /// the champion colour and the inventory closes.
  /// </summary>
  private void ConfirmChampionRecruitmentFromSheet(bool reincarnate)
  {
    string championName = championSheetName;
    if (string.IsNullOrEmpty(championName))
      return;

    // Disable the mirror. IsPreviewChampionTaken() makes the F1 renderer draw
    // the empty frame and TryGetClickedChampionMirror() reject the click.
    string championKey = NormalizeChampionAssetKey(championName);
    if (!reincarnate)
    {
      EditorPrefs.DeleteKey(PrefsReincarnatedFlagPrefix + championKey);
      EditorPrefs.DeleteKey(PrefsReincarnatedNamePrefix + championKey);
      EditorPrefs.DeleteKey(PrefsReincarnatedTitlePrefix + championKey);
    }
    resurrectedChampionNames.Add(championKey);
    previewChampionFood[championName] = ChampionMaximumFood;
    previewChampionWater[championName] = ChampionMaximumWater;
    previewChampionStamina.Remove(championName);
    previewChampionMana.Remove(championName);
    previewPoisonedChampions.Remove(championName);
    RestoreChampionStartingItems(HeroDatabase.GetByName(championName));
    DeleteChampionEarnedClassExperience(championName);
    ClearDosRefValues(championName);
    championState.ClearTemporaryExperience(championName);

    if (recruitedChampionNames == null)
      recruitedChampionNames = new List<string>(4);
    int championIndex = recruitedChampionNames.FindIndex(
        name => string.Equals(
            name, championName, System.StringComparison.OrdinalIgnoreCase));
    if (championIndex < 0)
    {
      recruitedChampionNames.Add(championName);
      championIndex = recruitedChampionNames.Count - 1;
    }

    // F0282: if (G0305_ui_PartyChampionCount == 1) leader = champion 0.
    if (recruitedChampionNames.Count == 1)
      partyLeaderIndex = 0;

    ShowDosMessageAreaLine(
        GetPreviewChampionDisplayName(championName).ToUpperInvariant() + (reincarnate ? " REINCARNATED." : " RESURRECTED."),
        GetDosChampionColor(championIndex));

    CloseChampionSheet(false);
  }

  // G0046_auc_Graphic562_ChampionColor = { 7, 11, 8, 14 } (DATA.C),
  // resolved through the full-light DOS palette: green, yellow, red, blue.
  private static Color32 GetDosChampionColor(int championIndex)
  {
    int[] championColorIndices = { 7, 11, 8, 14 };
    int i = Mathf.Clamp(championIndex, 0, championColorIndices.Length - 1);
    return DungeonViewportLightPalettes[0][championColorIndices[i]];
  }

  private float GetChampionExitVolume()
  {
    DungeonAudioSettings settings = GetDungeonAudioSettings();
    return settings != null ? Mathf.Clamp01(settings.championExitVolume) : 1f;
  }

  private float GetChampionResurrectVolume()
  {
    DungeonAudioSettings settings = GetDungeonAudioSettings();
    return settings != null ? Mathf.Clamp01(settings.championResurrectVolume) : 1f;
  }

  private AudioClip GetChampionExitSoundClip()
  {
    DungeonAudioSettings settings = GetDungeonAudioSettings();
    if (settings != null && settings.championExitSound != null)
      return settings.championExitSound;

    if (cachedChampionExitClip != null)
      return cachedChampionExitClip;

    string[] guids = AssetDatabase.FindAssets("pop04 t:AudioClip");
    for (int i = 0; i < guids.Length; i++)
    {
      string path = AssetDatabase.GUIDToAssetPath(guids[i]);
      if (!string.Equals(
              Path.GetFileName(path),
              ChampionExitSoundAssetFileName,
              System.StringComparison.OrdinalIgnoreCase))
      {
        continue;
      }

      cachedChampionExitClip = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
      if (cachedChampionExitClip != null)
        return cachedChampionExitClip;
    }

    Debug.LogWarning(
        "[ViewportLayoutEditor] Champion exit sound not found in Assets: "
        + ChampionExitSoundAssetFileName);
    return null;
  }

  private void PlayChampionExitSound()
  {
    AudioClip clip = GetChampionExitSoundClip();
    float volume = GetChampionExitVolume();
    clip = ResolvePreviewClip(clip, ref volume);
    if (clip == null || volume <= 0f)
      return;

    if (Application.isPlaying)
    {
      GameObject soundObject = new GameObject("ChampionExit_pop04");
      soundObject.hideFlags = HideFlags.HideAndDontSave;
      AudioSource source = soundObject.AddComponent<AudioSource>();
      source.playOnAwake = false;
      source.spatialBlend = 0f;
      source.volume = volume;
      source.clip = clip;
      source.Play();
      Object.Destroy(soundObject, Mathf.Max(0.1f, clip.length + 0.1f));
      return;
    }

    if (Mathf.Approximately(volume, 1f))
    {
      PlayResolvedEditorPreviewClip(clip);
      return;
    }

    // Pop04 does not preload audio data. Load it before reading PCM to scale it.
    if (clip.loadState != AudioDataLoadState.Loaded)
      clip.LoadAudioData();
#if UNITY_EDITOR_WIN
    if (TryPlayScaledChampionExitWave(clip, volume)) return;
#endif
    AudioClip previewClip = GetVolumeAdjustedPreviewClip(clip, volume,
        ref cachedChampionExitPreviewClip, ref cachedChampionExitPreviewVolume, resolveLibraryOverride: false);
    PlayResolvedEditorPreviewClip(previewClip);
  }


#if UNITY_EDITOR_WIN
  private static bool TryPlayScaledChampionExitWave(AudioClip clip, float volume)
  {
    float[] samples = new float[clip.samples * clip.channels];
    if (!clip.GetData(samples, 0)) return false;

    // Imported clips preview reliably in AudioUtil. Use Windows PCM playback
    // for the scaled copy so it does not depend on previewing a generated clip.
    string path = Path.GetFullPath("Library/ChampionExitPreview.wav");
    try
    {
      int dataBytes = samples.Length * sizeof(short);
      using (var wave = new BinaryWriter(File.Create(path)))
      {
        wave.Write(0x46464952); // RIFF
        wave.Write(36 + dataBytes);
        wave.Write(0x45564157); // WAVE
        wave.Write(0x20746D66); // fmt
        wave.Write(16);
        wave.Write((short)1);
        wave.Write((short)clip.channels);
        wave.Write(clip.frequency);
        wave.Write(clip.frequency * clip.channels * sizeof(short));
        wave.Write((short)(clip.channels * sizeof(short)));
        wave.Write((short)16);
        wave.Write(0x61746164); // data
        wave.Write(dataBytes);
        foreach (float sample in samples)
          wave.Write((short)Mathf.RoundToInt(Mathf.Clamp(sample * volume, -1f, 1f) * short.MaxValue));
      }

      const uint asyncFileWithNoFallback = 0x00020003;
      CaptureAviSound(clip, volume);
      return PlayWindowsWaveFile(path, System.IntPtr.Zero, asyncFileWithNoFallback);
    }
    catch (IOException)
    {
      return false;
    }
  }
#endif

  private AudioClip GetChampionResurrectSoundClip()
  {
    DungeonAudioSettings settings = GetDungeonAudioSettings();
    if (settings != null && settings.championResurrectSound != null)
      return settings.championResurrectSound;

    if (cachedChampionResurrectClip != null)
      return cachedChampionResurrectClip;

    string[] guids = AssetDatabase.FindAssets("ResurrectSnd t:AudioClip");
    for (int i = 0; i < guids.Length; i++)
    {
      string path = AssetDatabase.GUIDToAssetPath(guids[i]);
      if (!string.Equals(
              Path.GetFileName(path),
              ChampionResurrectSoundAssetFileName,
              System.StringComparison.OrdinalIgnoreCase))
      {
        continue;
      }

      cachedChampionResurrectClip = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
      if (cachedChampionResurrectClip != null)
        return cachedChampionResurrectClip;
    }

    Debug.LogWarning(
        "[ViewportLayoutEditor] Champion resurrect sound not found in Assets: "
        + ChampionResurrectSoundAssetFileName);
    return null;
  }

  private void PlayChampionResurrectSound()
  {
    AudioClip clip = GetChampionResurrectSoundClip();
    float volume = GetChampionResurrectVolume();
    if (clip == null || volume <= 0f)
      return;

    if (Application.isPlaying)
    {
      GameObject soundObject = new GameObject("ChampionResurrect_ResurrectSnd");
      soundObject.hideFlags = HideFlags.HideAndDontSave;
      AudioSource source = soundObject.AddComponent<AudioSource>();
      source.playOnAwake = false;
      source.spatialBlend = 0f;
      source.volume = volume;
      source.clip = clip;
      source.Play();
      Object.Destroy(soundObject, Mathf.Max(0.1f, clip.length + 0.1f));
      return;
    }

    AudioClip previewClip = GetVolumeAdjustedPreviewClip(
        clip,
        volume,
        ref cachedChampionResurrectPreviewClip,
        ref cachedChampionResurrectPreviewVolume);
    PlayResolvedEditorPreviewClip(previewClip);
  }

  private static string ChampionHighlightKey(string hero, Vector2Int slot)
  {
    return hero + ":" + slot.x + ":" + slot.y;
  }

  private void BeginChampionAutoHighlight(string hero, Vector2Int slot)
  {
    string key = ChampionHighlightKey(hero, slot);
    previewAutoPlacementHighlights[key] = GameTime
        + ChampionAutoPlacementHighlightSeconds;
    EditorApplication.update -= UpdateChampionAutoHighlights;
    EditorApplication.update += UpdateChampionAutoHighlights;
  }

  private void UpdateChampionAutoHighlights()
  {
    double now = GameTime;
    var expired = new List<string>();
    foreach (var highlight in previewAutoPlacementHighlights)
      if (highlight.Value <= now) expired.Add(highlight.Key);
    foreach (string key in expired) previewAutoPlacementHighlights.Remove(key);
    if (previewAutoPlacementHighlights.Count == 0)
      EditorApplication.update -= UpdateChampionAutoHighlights;
    if (expired.Count != 0 && championSheetVisible)
    {
      PresentEditModePreviewToGameView();
      Repaint();
    }
  }

  private void PaintChampionAutoHighlights(Color32[] pixels, string hero)
  {
    Color32 green = new Color32(0, 255, 0, 255);
    double now = GameTime;
    foreach (Vector2Int slot in ChampionSheetAllItemSlots)
    {
      if (!previewAutoPlacementHighlights.TryGetValue(
              ChampionHighlightKey(hero, slot), out double expiry) || expiry <= now)
        continue;
      Rect r = GetChampionSheetSlotScreenRect(slot.x, slot.y);
      int x = (int)r.x, y = (int)r.y;
      int w = (int)r.width, h = (int)r.height;
      for (int dx = 0; dx < w; dx++)
      {
        SetChampionSheetPixel(pixels, x + dx, y, green);
        SetChampionSheetPixel(pixels, x + dx, y + h - 1, green);
      }
      for (int dy = 0; dy < h; dy++)
      {
        SetChampionSheetPixel(pixels, x, y + dy, green);
        SetChampionSheetPixel(pixels, x + w - 1, y + dy, green);
      }
    }
  }

  private static string ChampionItemSourceKey(string heroName, int itemIndex)
  {
    return heroName + ":" + itemIndex;
  }

  private ItemInstance EnsureChampionItemInstance(string heroName, int itemIndex,
      string itemType, Vector2Int slot)
  {
    string source = ChampionItemSourceKey(heroName, itemIndex);
    if (previewChampionItemInstanceIds.TryGetValue(source, out string id))
    {
      if (!previewItemInstances.TryGetValue(id, out ItemInstance existing))
      {
        Debug.LogError("ITEM INSTANCE: missing record for " + id);
        return null;
      }
      return existing;
    }
    id = "champion-item:" + (++previewItemInstanceSerial);
    if (previewItemInstances.ContainsKey(id))
    {
      Debug.LogError("ITEM INSTANCE: duplicate ID " + id);
      return null;
    }
    ItemInstance created = new ItemInstance {
      InstanceId = id, ItemType = itemType,
      SourceChampion = heroName, SourceIndex = itemIndex,
      OwnerChampion = heroName, SlotX = slot.x, SlotY = slot.y,
      Location = "ChampionSlot"
    };
    // Original Dungeon Master torches begin with charge 15 (full).
    // Set this ONLY for a newly created champion starting item, never for
    // an existing instance restored/moved between slots or characters.
    if (string.Equals(NormalizeChampionAssetKey(itemType), "TORCH",
            System.StringComparison.Ordinal))
    {
      created.HasTorchState = true;
      created.RemainingFuel = 15;
      created.IsBurning = false; // Inventory storage does not consume fuel.
    }
    previewItemInstances.Add(id, created);
    previewChampionItemInstanceIds.Add(source, id);
    return created;
  }

  private bool IsChampionItemRemoved(string name, int index)
  {
    return previewRemovedChampionItemIndexes.TryGetValue(name, out var removed)
        && removed.Contains(index);
  }

  private static bool IsChampionBowAmmunition(string name)
  {
    switch (NormalizeChampionAssetKey(name))
    {
      case "ARROW": case "SLAYER": case "SLAYERARROW": return true;
      default: return false;
    }
  }

  // Match inventory slot selection: snapped red hotspot first, then strictly
  // more than 20% overlap of the whole 16x16 held cursor (including alpha).
  private static bool IsHeldChampionItemOverEye(float x, float y)
  {
    const float eyeX = 12f, eyeY = 46f;
    const float eyeSize = 16f;
    Rect eyeRect = new Rect(eyeX, eyeY, eyeSize, eyeSize);
    Vector2 pixelHotspot = new Vector2(Mathf.Round(x), Mathf.Round(y));
    if (eyeRect.Contains(pixelHotspot))
      return true;
    float halfItem = ChampionSheetItemSize * 0.5f;
    Rect cursorRect = new Rect(x - halfItem, y - halfItem,
        ChampionSheetItemSize, ChampionSheetItemSize);
    float overlapWidth = Mathf.Max(0f,
        Mathf.Min(cursorRect.xMax, eyeRect.xMax)
        - Mathf.Max(cursorRect.xMin, eyeRect.xMin));
    float overlapHeight = Mathf.Max(0f,
        Mathf.Min(cursorRect.yMax, eyeRect.yMax)
        - Mathf.Max(cursorRect.yMin, eyeRect.yMin));
    return overlapWidth * overlapHeight
        > ChampionSheetItemSize * ChampionSheetItemSize * 0.2f;
  }

  private static bool TryGetOriginalFoodNutrition(string name, out int value) =>
      ItemSlotRules.TryGetOriginalFoodNutrition(name, out value);

  private bool TryConsumeHeldFood(string foodName, int nutrition)
  {
    if (string.IsNullOrEmpty(championSheetName)) return false;
    DungeonAudioSettings audio = GetDungeonAudioSettings();
    if (audio == null)
    {
      Debug.LogError("EATING: DungeonAudioSettings asset missing; food not consumed.");
      return false;
    }
    bool apple = string.Equals(foodName, "Apple", System.StringComparison.OrdinalIgnoreCase);
    bool bread = string.Equals(foodName, "Bread", System.StringComparison.OrdinalIgnoreCase);
    AudioClip sound = apple ? audio.appleEatingSound
        : bread ? audio.breadEatingSound : audio.swallowEatingSound;
    float volume = Mathf.Clamp01(apple ? audio.appleEatingVolume
        : bread ? audio.breadEatingVolume : audio.swallowEatingVolume);
    // Explicit shared eating sound for food without its own assigned sound.
    if (sound == null)
    {
      const string sharedEatingPath = "Assets/Audio/eating.wav";
      sound = AssetDatabase.LoadAssetAtPath<AudioClip>(sharedEatingPath);
      if (sound == null)
      {
        Debug.LogError("EATING: Shared sound missing at exact path "
            + sharedEatingPath + ". Food not consumed.");
        return false;
      }
    }

    ItemInstance physical;
    bool fromChampion = previewHeldChampionCursor != null
        && previewHeldChampionItemIndex >= 0
        && !string.IsNullOrEmpty(previewHeldChampionName);
    if (fromChampion)
    {
      HeroDefinition source = HeroDatabase.GetByName(previewHeldChampionName);
      if (source == null || source.StartingItems == null
          || previewHeldChampionItemIndex >= source.StartingItems.Count)
      {
        Debug.LogError("EATING: Champion source is invalid; food remains held.");
        return false;
      }
      physical = EnsureChampionItemInstance(previewHeldChampionName,
          previewHeldChampionItemIndex, foodName, previewHeldChampionSourceSlot);
    }
    else if (previewFloorPickupCompleted && previewHeldFloorItem != null
        && !string.IsNullOrEmpty(previewHeldFloorItemId))
    {
      if (!previewItemInstances.TryGetValue(previewHeldFloorItemId, out physical))
      {
        Debug.LogError("EATING: Held floor item ID not found; food remains held.");
        return false;
      }
    }
    else return false;

    if (physical == null || physical.Location != "Cursor"
        || !string.Equals(physical.ItemType, foodName,
            System.StringComparison.OrdinalIgnoreCase))
    {
      Debug.LogError("EATING: Item identity/state mismatch; food remains held.");
      return false;
    }

    // CSBwin _FeedCharacter: food=LIMIT(-1023, food+value, 2048).
    int oldFood = GetOrInitializeChampionFood(championSheetName);
    int updatedFood = Mathf.Clamp(oldFood + nutrition,
        ChampionMinimumFood, ChampionMaximumFood);
    previewChampionFood[championSheetName] = updatedFood;
    MoveItemInstance(physical, "Consumed");
    if (fromChampion)
    {
      // The source index remains marked removed; otherwise its starting
      // equipment would reappear when the sheet is reopened.
      previewReceivedChampionItems.Remove(ChampionItemSourceKey(
          previewHeldChampionName, previewHeldChampionItemIndex));
      previewHeldChampionName = null;
      previewHeldChampionItemIndex = -1;
      previewHeldChampionCursor = null;
      previewHeldChampionSourceSlot = new Vector2Int(-1, -1);
    }
    else
    {
      previewHeldFloorItemId = null;
      previewHeldFloorItem = null;
      previewHeldFloorItemCursor = null;
      previewFloorPickupCompleted = false;
    }
    HideHeldItemPointerOverlay();
    Cursor.SetCursor(null, Vector2.zero, CursorMode.Auto);
    if (Application.isPlaying)
    {
      GameObject soundObject = new GameObject("ChampionEating_" + foodName);
      soundObject.hideFlags = HideFlags.HideAndDontSave;
      AudioSource source = soundObject.AddComponent<AudioSource>();
      source.playOnAwake = false;
      source.spatialBlend = 0f;
      source.volume = volume;
      source.clip = sound;
      source.Play();
      Object.Destroy(soundObject, Mathf.Max(0.1f, sound.length + 0.1f));
    }
    else if (volume > 0f)
    {
      if (cachedEatingSourceClip != sound)
      {
        if (cachedEatingPreviewClip != null && cachedEatingPreviewClip != cachedEatingSourceClip)
          Object.DestroyImmediate(cachedEatingPreviewClip);
        cachedEatingPreviewClip = null;
        cachedEatingPreviewVolume = -1f;
        cachedEatingSourceClip = sound;
      }
      AudioClip preview = GetVolumeAdjustedPreviewClip(sound, volume,
          ref cachedEatingPreviewClip, ref cachedEatingPreviewVolume);
      if (preview != null) PlayResolvedEditorPreviewClip(preview);
    }
    // The same resolved clip that was played determines the animation length.
    championEatAnimationDurationSeconds = System.Math.Max(ChampionMinimumChewSeconds, (double)sound.length);
    int actualNutritionGained = updatedFood - oldFood;
    Debug.Log("EATING: " + championSheetName + " ate " + foodName
        + " [" + physical.InstanceId + "]"
        + " | Nutrition gained: +" + actualNutritionGained
        + " (food value: +" + nutrition + ")"
        + " | FOOD: " + oldFood + " -> " + updatedFood
        + (actualNutritionGained < nutrition ? " (maximum reached)" : ""));
    return true;
  }

  private bool TryHandleChampionSheetClick(float logicalX, float logicalY)
  {
    bool insideGame =
        logicalX >= 0f && logicalX < PreviewWidth
        && logicalY >= 0f && logicalY < PreviewHeight;
    if (!insideGame)
      return false;

    if (championSheetVisible && reincarnationNaming)
      return HandleReincarnationNamingClick((int)logicalX, (int)logicalY);

    if (TryOpenResurrectedChampionSheet(logicalX, logicalY))
      return true;

    if (championSheetVisible)
    {
      if (logicalX < 100f && logicalY >= 33f && logicalY < 45f
          && resurrectedChampionNames.Contains(NormalizeChampionAssetKey(championSheetName)))
      {
        int slot = recruitedChampionNames?.IndexOf(championSheetName) ?? -1;
        if (slot >= 0)
        {
          SelectPreviewPartyLeader(slot);
          return true;
        }
      }

      // Inspecting an item has priority over nearby equipment slot hit-tests.
      // The click uses the held item's measured red hotspot coordinates.
      // Character Sheet eye icon: exact 16x16 screen hitbox.
      // Mouse-down shows Eye_moved_16x16.png. Mouse release is handled by
      // the Game View MouseUp/PointerUp path and switches to Eye_middle_16x16.png.
      const float eyeX = 12f;
      const float eyeY = 46f;
      const float eyeWidth = 16f;
      const float eyeHeight = 16f;
      bool clickedEye = HasAnyItemOnCursor()
          ? IsHeldChampionItemOverEye(logicalX, logicalY)
          : (logicalX >= eyeX && logicalX < eyeX + eyeWidth
              && logicalY >= eyeY && logicalY < eyeY + eyeHeight);
      if (clickedEye)
      {
        // Holding an item over the Eye requires an actual left-button press.
        // Never drop the item into the Eye.
        if (HasAnyItemOnCursor())
        {
          ConvertHeldTorchToItem();
          championEyePressed = true;
          SetChampionHeldItemOverEye(true);
          return true;
        }
        championEyePressed = true;
        championEyeMoved = true;
        championEyeMiddle = false;
        championEyeStatsVisible = true; // Owner 2027-01-01: the eye only shows stats.
        championMouthPressed = false;
        PresentEditModePreviewToGameView();
        Repaint();
        return true;
      }

      if (TryDrinkHeldPotionAtMouth(logicalX, logicalY))
        return true;

      // The mouth must take precedence over nearby inventory slots when the
      // player is holding an item. Only explicitly supported edible items may
      // activate the mouth interaction; anything else stays on the cursor.
      const float heldMouthX = 59f, heldMouthY = 47f;
      bool mouthHit = logicalX >= heldMouthX && logicalX < heldMouthX + 16f
          && logicalY >= heldMouthY && logicalY < heldMouthY + 16f;
      if (mouthHit && HasAnyItemOnCursor())
      {
        if (TryDrinkHeldWater()) return true;
        string heldFoodName = null;
        if (previewHeldChampionCursor != null && previewHeldChampionItemIndex >= 0
            && !string.IsNullOrEmpty(previewHeldChampionName))
        {
          HeroDefinition heldOrigin = HeroDatabase.GetByName(previewHeldChampionName);
          if (heldOrigin != null && heldOrigin.StartingItems != null
              && previewHeldChampionItemIndex < heldOrigin.StartingItems.Count)
            heldFoodName = GetChampionStartingItemName(
                heldOrigin.StartingItems[previewHeldChampionItemIndex]);
        }
        else if (previewFloorPickupCompleted && previewHeldFloorItem != null)
          heldFoodName = previewHeldFloorItem.type;

        if (!TryGetOriginalFoodNutrition(heldFoodName, out int nutrition))
        {
          // Nonfood objects must never be discarded or produce eating audio.
          championMouthPressed = false;
          return true;
        }
        bool eaten = TryConsumeHeldFood(heldFoodName, nutrition);
        championMouthPressed = eaten;
        if (eaten) championEatAnimationStarted = GameTime;
        championEyePressed = false;
        championEyeMoved = false;
        championEyeMiddle = false;
        championEyeStatsVisible = false;
        PresentEditModePreviewToGameView();
        Repaint();
        return true;
      }

      // Outside the Eye and Mouth, preserve existing slot handling.
      if (TryHandleChampionEquipmentClick(logicalX, logicalY))
        return true;

      // Character Sheet mouth symbol. While the left mouse button is held
      // on the mouth, show FOOD and WATER labels as runtime overlays.
      // Mouse release is handled by the same Game View MouseUp/PointerUp path
      // used by the eye, which hides these labels again.
      const float mouthX = 59f;
      const float mouthY = 47f;
      const float mouthWidth = 16f;
      const float mouthHeight = 16f;
      bool clickedMouth =
          logicalX >= mouthX && logicalX < mouthX + mouthWidth
          && logicalY >= mouthY && logicalY < mouthY + mouthHeight;
      if (clickedMouth)
      {
        if (!HasAnyItemOnCursor() && GetPreviewChampionDefinition(championSheetName) is HeroDefinition hero)
        {
          int slot = recruitedChampionNames?.IndexOf(championSheetName) ?? -1;
          string message = hero.Gender == HeroGender.Female
              ? "You must pay for a blow job!"
              : "I ain't no gay, dude!";
          ShowDosMessageAreaLine(message, GetDosChampionColor(slot));
        }
        championMouthPressed = true;
        championEyePressed = false;
        championEyeMoved = false;
        championEyeMiddle = false;
        championEyeStatsVisible = false;
        PresentEditModePreviewToGameView();
        Repaint();
        return true;
      }

      // Resurrect_Reincarnate_116x73.png is drawn at screen X=103, Y=85.
      // Confirmed RESURRECT hitbox: X=103..159, Y=85..143 (57x59).
      const float resurrectX = 103f;
      const float resurrectY = 85f;
      const float resurrectWidth = 57f;
      const float resurrectHeight = 59f;

      bool recruitmentSheet = !resurrectedChampionNames.Contains(NormalizeChampionAssetKey(championSheetName));
      bool clickedResurrect = recruitmentSheet &&
          logicalX >= resurrectX && logicalX < resurrectX + resurrectWidth
          && logicalY >= resurrectY && logicalY < resurrectY + resurrectHeight;

      bool clickedReincarnate = recruitmentSheet
          && logicalX >= resurrectX + resurrectWidth && logicalX < 219f
          && logicalY >= resurrectY && logicalY < resurrectY + resurrectHeight;

      if (clickedResurrect || clickedReincarnate)
      {
        if (clickedResurrect)
          PlayChampionResurrectSound();
        if (HasAnyItemOnCursor())
          Debug.LogWarning("CHAMPION PICKUP: Return the held item to its original "
              + "slot before confirming recruitment (drop/throw next stage).");
        else if (clickedReincarnate)
        {
          reincarnationFirstName = string.Empty;
          reincarnationTitle = string.Empty;
          reincarnationEditingTitle = false;
          reincarnationNaming = true;
          ResetReincarnationCursorBlink();
          EditorApplication.update -= UpdateReincarnationCursor;
          EditorApplication.update += UpdateReincarnationCursor;
          PresentEditModePreviewToGameView();
          Repaint();
        }
        else
          ConfirmChampionRecruitmentFromSheet(false);
        return true;
      }

      return true;
    }

    if (!TryGetClickedChampionMirror(logicalX, logicalY, out string championName))
      return false;

    if (recruitedChampionNames == null)
      recruitedChampionNames = new List<string>(4);

    // Replace the previous unconfirmed preview candidate, keeping resurrected party members.
    if (!EditorApplication.isPlaying)
      recruitedChampionNames.RemoveAll(name => !IsPreviewChampionTaken(name)
          || HeroDatabase.GetByName(name) == null);

    {
      // Recruit first, then open Character Sheet mode. This guarantees that the
      // first frame of the Character Sheet can always resolve party slot 1.
      bool alreadyRecruited = recruitedChampionNames.Exists(
          name => string.Equals(
              name, championName, System.StringComparison.OrdinalIgnoreCase));
      if (!alreadyRecruited)
      {
        if (recruitedChampionNames.Count >= 4)
          return true;

        // A dismissed champion may still have a used-mirror flag in an older save.
        resurrectedChampionNames.Remove(NormalizeChampionAssetKey(championName));
        recruitedChampionNames.Add(championName);
      }
    }

    if (!TryAutoPlaceHeldAmmo(championName)
        && !TryAutoEquipHeldWeaponOnHeroClick(championName)
        && previewHeldChampionCursor != null)
      TryAutoEquipHeldArmor(championName);
    championSheetName = championName;
    championSheetVisible = true;
    SyncPartyLeaderToChampionSheet(championName);
    championEyeMoved = false;
    championEyeMiddle = false;
    championEyeStatsVisible = false;
    championEyePressed = false;
    championMouthPressed = false;
    SaveSessionPrefs();

    PresentEditModePreviewToGameView();
    Repaint();
    return true;
  }

  private bool TryClickChampionRecruitmentCancel(float x, float y)
  {
    // The CANCEL strip covers X 103..218 and Y 145..157.
    if (!championSheetVisible || reincarnationNaming || string.IsNullOrEmpty(championSheetName)
        || IsPreviewChampionTaken(championSheetName)
        || x < 103f || x >= 219f || y < 145f || y >= 158f)
      return false;

    if (previewHeldChampionCursor != null)
      Debug.LogWarning("CHAMPION PICKUP: Return the held item to its original "
          + "slot before closing the character sheet (drop/throw next stage).");
    else
      CloseChampionSheetByPlayer();
    return true;
  }

  private bool TryClickChampionDismissIcon(float x, float y)
  {
    if (!championSheetVisible || x < 166f || x >= 179f || y < 33f || y >= 46f
        || recruitedChampionNames == null || !recruitedChampionNames.Contains(championSheetName))
      return false;

    string championName = championSheetName;
    EditorApplication.delayCall += () => ConfirmDismissPartyChampion(championName);
    return true;
  }

  private void ConfirmDismissPartyChampion(string championName)
  {
    if (this == null || !championSheetVisible || championSheetName != championName
        || recruitedChampionNames == null)
      return;

    int slot = recruitedChampionNames.IndexOf(championName);
    if (slot < 0)
      return;

    if (HasAnyItemOnCursor())
    {
      EditorUtility.DisplayDialog("Dismiss \"" + GetPreviewChampionDisplayName(championName) + "\"",
          "Put down the held item before dismissing this champion.", "OK");
      return;
    }

    string displayName = GetPreviewChampionDisplayName(championName);
    bool confirmed = EditorUtility.DisplayDialog("Dismiss \"" + displayName + "\"",
        "Remove " + displayName + " from the party?", "Yes", "Cancel");
    PlayChampionExitSound();
    if (!confirmed) return;

    int freedFormationPosition = partyFormationPositions[slot];
    for (int i = slot; i < partyFormationPositions.Length - 1; i++)
      partyFormationPositions[i] = partyFormationPositions[i + 1];
    partyFormationPositions[partyFormationPositions.Length - 1] = freedFormationPosition;
    recruitedChampionNames.RemoveAt(slot);
    resurrectedChampionNames.Remove(NormalizeChampionAssetKey(championName));
    previewSpellDrafts.Remove(championName);
    if (string.Equals(previewSpellcasterName, championName, System.StringComparison.OrdinalIgnoreCase))
      previewSpellcasterName = null;
    if (recruitedChampionNames.Count == 0)
      partyLeaderIndex = -1;
    else if (partyLeaderIndex == slot)
      partyLeaderIndex = 0;
    else if (partyLeaderIndex > slot)
      partyLeaderIndex--;

    CloseChampionSheet(playExitSound: false);
  }

  private HeroDefinition GetResurrectedPartyChampion(int slot)
  {
    if (recruitedChampionNames == null || slot < 0 || slot >= recruitedChampionNames.Count)
      return null;
    string name = recruitedChampionNames[slot];
    return IsPreviewChampionTaken(name) ? GetPreviewChampionDefinition(name) : null;
  }

  private bool IsPreviewChampionReincarnated(string name)
  {
    if (!IsPreviewChampionTaken(name)) return false;
    string key = NormalizeChampionAssetKey(name);
    // Older reincarnations saved a name before the flag existed.
    return EditorPrefs.GetBool(PrefsReincarnatedFlagPrefix + key,
        EditorPrefs.HasKey(PrefsReincarnatedNamePrefix + key));
  }

  private HeroDefinition GetPreviewChampionDefinition(string name)
  {
    HeroDefinition hero = HeroDatabase.GetByName(name);
    return hero != null && IsPreviewChampionReincarnated(hero.Name)
        ? CreateReincarnatedChampionDefinition(hero) : hero;
  }

  private static HeroDefinition CreateReincarnatedChampionDefinition(HeroDefinition original)
  {
    HeroAttributes attributes = original.Attributes;
    HeroResources resources = original.Resources;
    HeroSkills skills = original.Skills;
    HeroPlacement placement = original.Placement;

    // Apply any future reincarnation penalty to this copy only. Dungeon
    // Master reincarnation currently preserves the base resource values.
    return new HeroDefinition
    {
      Id = original.Id,
      Name = original.Name,
      Title = original.Title,
      Gender = original.Gender,
      PortraitName = original.PortraitName,
      Attributes = attributes == null ? null : new HeroAttributes
      {
        Luck = attributes.Luck + ReincarnationAttributeBonus[0],
        Strength = attributes.Strength + ReincarnationAttributeBonus[1],
        Dexterity = attributes.Dexterity + ReincarnationAttributeBonus[2],
        Wisdom = attributes.Wisdom + ReincarnationAttributeBonus[3],
        Vitality = attributes.Vitality + ReincarnationAttributeBonus[4],
        AntiMagic = attributes.AntiMagic + ReincarnationAttributeBonus[5],
        AntiFire = attributes.AntiFire + ReincarnationAttributeBonus[6]
      },
      Resources = resources == null ? null : new HeroResources
      {
        Health = resources.Health,
        Stamina = resources.Stamina,
        Mana = resources.Mana
      },
      Skills = new HeroSkills
      {
        Fighter = new int[skills?.Fighter?.Length ?? 4],
        Ninja = new int[skills?.Ninja?.Length ?? 4],
        Priest = new int[skills?.Priest?.Length ?? 4],
        Wizard = new int[skills?.Wizard?.Length ?? 4]
      },
      Placement = placement == null ? null : new HeroPlacement
      {
        Level = placement.Level,
        X = placement.X,
        Y = placement.Y,
        WallDirection = placement.WallDirection
      },
      StartingItems = original.StartingItems?.ConvertAll(item => item == null ? null : new HeroStartingItem
      {
        ObjectType = item.ObjectType,
        TypeId = item.TypeId,
        ChargeCount = item.ChargeCount,
        WeightTenths = item.WeightTenths
      })
    };
  }

  private bool TryOpenResurrectedChampionSheet(float x, float y)
  {
    if (x < 0f || y < 0f || y >= PartyStatusHeight
        || x >= 4 * PartyStatusPitch || x % PartyStatusPitch >= PartyStatusWidth)
      return false;
    int slot = GetPartySlotAtStatusColumn((int)x / PartyStatusPitch);
    HeroDefinition hero = GetResurrectedPartyChampion(slot);
    if (hero == null || GetPreviewChampionHealth(hero) <= 0) return false;

    ConvertHeldTorchToItem();

    // Hand boxes in the status area, positions as in PaintPartyStatusHand
    // (owner 2026-12-12): holding an item places or swaps it in that hand; with
    // an empty cursor it picks up the hand's item, sheet open or closed.
    float local = x % PartyStatusPitch;
    bool leftHand = y >= 8f && y < 27f && local >= 3f && local < 21f;
    bool rightHand = y >= 8f && y < 27f && local >= 23f && local < 41f;
    int handX = leftHand ? ChampionSheetLeftHandX : ChampionSheetRightHandX;
    int handY = leftHand ? ChampionSheetLeftHandY : ChampionSheetRightHandY;
    if (leftHand || rightHand)
    {
      bool wasHolding = HasAnyItemOnCursor();
      bool done = wasHolding
          ? TrySwapHeldItemWithSlot(hero, handX, handY)
          : TryPickActionHandItemOntoCursor(hero, handX, handY);
      if (done)
      {
        SaveSessionPrefs();
        PresentEditModePreviewToGameView();
        Repaint();
        return true;
      }
    }

    if (HasAnyItemOnCursor())
    {
      // Owner 2026-12-12: a torch dropped on a champion (not on a hand) is
      // stored in the backpack; with no free slot it stays on the cursor.
      if (TryGetHeldEquipItemName(out string heldName)
          && NormalizeChampionAssetKey(heldName) == "TORCH")
      {
        if (TryFindFreeChampionBackpackSlot(hero, out Vector2Int packSlot)
            && TrySwapHeldItemWithSlot(hero, packSlot.x, packSlot.y))
        {
          BeginChampionAutoHighlight(hero.Name, packSlot);
          SaveSessionPrefs();
          PresentEditModePreviewToGameView();
          Repaint();
        }
        return true;
      }
      if (!TryAutoPlaceHeldAmmo(hero.Name)
          && !TryAutoEquipHeldWeaponOnHeroClick(hero.Name, allowOrdinaryWorldItem: true)
          && previewHeldChampionCursor != null)
        TryAutoEquipHeldArmor(hero.Name, allowBackpack: true);
      SaveSessionPrefs();
      PresentEditModePreviewToGameView();
      Repaint();
      return true;
    }

    if (y < PartyNameStripHeight && x % PartyStatusPitch < PartyNameStripWidth)
    {
      SelectPreviewPartyLeader(slot);
      return true;
    }

    // The inventory opens with the right button (owner 2026-12-12).
    return true;
  }

  private void OpenChampionSheetFor(HeroDefinition hero)
  {
    championSheetName = hero.Name;
    championSheetVisible = true;
    SyncPartyLeaderToChampionSheet(hero.Name);
    championEyeMoved = false;
    championHeldItemOverEye = false;
    championEyeMiddle = false;
    championEyeStatsVisible = false;
    championEyePressed = false;
    championMouthPressed = false;
    SaveSessionPrefs();
    PresentEditModePreviewToGameView();
    Repaint();
  }

  // A dead leader hands over to the first living champion in the party.
  private void PassLeadershipFromDeadChampion()
  {
    HeroDefinition leader = partyLeaderIndex < 0 ? null
        : GetResurrectedPartyChampion(partyLeaderIndex);
    if (leader == null || GetPreviewChampionHealth(leader) > 0) return;
    for (int slot = 0; slot < 4; slot++)
    {
      HeroDefinition hero = GetResurrectedPartyChampion(slot);
      if (hero == null || GetPreviewChampionHealth(hero) <= 0) continue;
      partyLeaderIndex = slot;
      SaveSessionPrefs();
      return;
    }
  }

  // Opening a champion's inventory: the spell panel tab and the action menu on
  // the right show the same champion (owner 2026-12-19). Silent.
  private void SyncPartyLeaderToChampionSheet(string championName)
  {
    int slot = recruitedChampionNames?.IndexOf(championName) ?? -1;
    if (slot < 0) return;
    HeroDefinition hero = GetResurrectedPartyChampion(slot);
    if (hero == null || hero.Resources == null || GetPreviewChampionHealth(hero) <= 0) return;
    previewSpellcasterName = hero.Name;
    if (previewActingChampionSlot >= 0)
      previewActingChampionSlot = IsPreviewActionDisabled(hero.Name)
          || GetPreviewActionMenuActions(hero) == null ? -1 : slot;
    SaveChampionPartySession();
  }

  private void SelectPreviewPartyLeader(int slot)
  {
    if (partyLeaderIndex == slot) return;
    HeroDefinition chosen = GetResurrectedPartyChampion(slot);
    if (chosen != null && GetPreviewChampionHealth(chosen) <= 0) return;
    partyLeaderIndex = slot;
    PlayEditorPreviewClip(AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Audio/Harpup.wav"));
    SaveSessionPrefs();
    PresentEditModePreviewToGameView();
    Repaint();
  }

  [System.NonSerialized] private Texture2D deadChampionPanel;

  // Dead champion: the panel with the skull, only the name on it.
  private void PaintDeadChampionStatus(Color32[] pixels,
      Dictionary<char, Color32[]> glyphs,
      HeroDefinition hero, int slot, int left)
  {
    BlitPartyHudTexture(pixels,
        LoadSpellArt(ref deadChampionPanel, "Assets/Art/UI/Dead_champion_status_panel_67x29.png"),
        left, 0);
    string name = GetPreviewChampionDisplayName(hero.Name);
    if (name.Length > 7) name = name.Substring(0, 7);
    DrawPreviewStatusLine(pixels, glyphs, name, 1,
        DungeonViewportLightPalettes[0][slot == partyLeaderIndex ? 11 : 9], screenX: left + 1);
  }

  private void PaintResurrectedChampionStatus(Color32[] pixels, bool inventoryOpen = false)
  {
    int casterSlot = GetPreviewSpellcasterSlot();
    if (casterSlot < 0 && !inventoryOpen && resurrectedChampionNames.Count == 0) return;

    var glyphs = BuildChampionSheetStatusGlyphs();
    Color32 panel = DungeonViewportLightPalettes[0][12];
    Color32 border = DungeonViewportLightPalettes[0][2];
    Color32 black = DungeonViewportLightPalettes[0][0];
    FillChampionSheetRect(pixels, 0, 0, PreviewWidth, 33, black);
    if (!inventoryOpen) FillChampionSheetRect(pixels, 224, 33, 96, 91, black);
    for (int slot = 0; slot < 4; slot++)
    {
      HeroDefinition hero = GetResurrectedPartyChampion(slot);
      bool selected = inventoryOpen && recruitedChampionNames != null && slot < recruitedChampionNames.Count
          && string.Equals(recruitedChampionNames[slot], championSheetName, System.StringComparison.OrdinalIgnoreCase);
      if (selected && hero == null) hero = GetPreviewChampionDefinition(championSheetName);
      if (hero == null) continue;

      int column = GetPartyStatusColumn(slot);
      int left = column * PartyStatusPitch;
      Color32 ink = GetDosChampionColor(slot);
      if (!selected && GetPreviewChampionHealth(hero) <= 0 && !IsDeadPanelPending(hero.Name))
      {
        PaintDeadChampionStatus(pixels, glyphs, hero, slot, left);
        continue;
      }
      FillChampionSheetRect(pixels, left, 0, PartyStatusWidth, PartyStatusHeight, panel);
      if (selected)
      {
        BlitPartyHudTexture(pixels, GetChampionsBackgroundTexture(), left, 0);
        if (HasPreviewShieldFrame(hero)) PaintPartyShieldFrame(pixels, left, hero);
        PaintChampionSheetPortrait(pixels, hero, left);
      }
      else
      {
        if (HasPreviewShieldFrame(hero)) PaintPartyShieldFrame(pixels, left, hero);
        const int leftHandInset = 3;
        string statusName = GetPreviewChampionDisplayName(hero.Name);
        if (statusName.Length > 7) statusName = statusName.Substring(0, 7);
        FillChampionSheetRect(pixels, left, 0, PartyNameStripWidth, PartyNameStripHeight,
            DungeonViewportLightPalettes[0][1]);
        DrawPreviewStatusLine(pixels, glyphs, statusName, 1,
            LevelUpNameInk(hero.Name,
                DungeonViewportLightPalettes[0][slot == partyLeaderIndex ? 11 : 9]),
            screenX: left + leftHandInset - 2);
        PaintPartyStatusHand(pixels, hero, left + leftHandInset, ChampionSheetLeftHandX, ChampionSheetLeftHandY, border);
        PaintPartyStatusHand(pixels, hero, left + 23, ChampionSheetRightHandX, ChampionSheetRightHandY, border);
      }
      const int statusBarHeight = 25;
      if (hero.Resources.Health > 0)
      {
        int healthHeight = Mathf.CeilToInt(
            (float)GetPreviewChampionHealth(hero) / GetPreviewChampionMaximumHealth(hero) * statusBarHeight);
        if (healthHeight > 0)
          FillChampionSheetRect(pixels, left + 45, 2 + statusBarHeight - healthHeight, 4, healthHeight, ink);
      }
      if (hero.Resources.Stamina > 0)
      {
        int staminaHeight = Mathf.CeilToInt(
            (float)GetChampionStaminaTenths(hero) / GetPreviewChampionMaximumStamina(hero)
            * statusBarHeight);
        if (staminaHeight > 0)
          FillChampionSheetRect(pixels, left + 52, 2 + statusBarHeight - staminaHeight, 4, staminaHeight, ink);
      }
      int maxMana = GetPreviewChampionMaximumMana(hero);
      if (maxMana > 0)
      {
        // Mana can exceed the maximum after a mana item is put away.
        int manaHeight = Mathf.Min(statusBarHeight,
            Mathf.CeilToInt((float)GetPreviewChampionMana(hero) / maxMana * statusBarHeight));
        if (manaHeight > 0)
          FillChampionSheetRect(pixels, left + 59, 2 + statusBarHeight - manaHeight, 4, manaHeight, ink);
      }
      if (!inventoryOpen && !IsActionDamageBurstShown && previewActingChampionSlot < 0) PaintPartyActionIcon(pixels, hero, 233 + column * 22);
      if (GetResurrectedPartyChampion(slot) != null) PaintPartyFormationIcon(pixels, slot, ink);
      PaintChampionDamage(pixels, glyphs, hero, left, selected);
    }
    if (!inventoryOpen && IsActionDamageBurstShown) PaintActionDamageBurst(pixels, glyphs);
    else if (!inventoryOpen && previewActingChampionSlot >= 0) PaintPreviewActionMenu(pixels);
    PaintPartySpellRunes(pixels, casterSlot);
  }

  // Owner decision 2026-12-07 (differs from DOS, where the boxes keep the
  // recruitment order): the left-to-right order of the party status boxes and
  // action icons follows the formation in reading order: 1 top-left,
  // 2 top-right, 3 bottom-left, 4 bottom-right. Formation positions are
  // 0 top-left, 1 top-right, 2 bottom-right, 3 bottom-left, so they are
  // ranked through PartyStatusReadingRank. Empty party slots are skipped,
  // so the champions stay packed from the left.
  private int GetPartyStatusColumn(int slot)
  {
    // A mirror candidate can show a portrait before joining the formation.
    // Append it after the active champions so it cannot cover their boxes.
    int rank = GetResurrectedPartyChampion(slot) == null
        ? partyFormationPositions.Length
        : PartyStatusReadingRank[partyFormationPositions[slot]];
    int column = 0;
    for (int other = 0; other < partyFormationPositions.Length; other++)
      if (other != slot && GetResurrectedPartyChampion(other) != null
          && PartyStatusReadingRank[partyFormationPositions[other]] < rank)
        column++;
    return column;
  }

  private int GetPartySlotAtStatusColumn(int column)
  {
    for (int slot = 0; slot < partyFormationPositions.Length; slot++)
      if (GetResurrectedPartyChampion(slot) != null && GetPartyStatusColumn(slot) == column)
        return slot;
    return -1;
  }

  private static RectInt GetPartyFormationIconRect(int slot)
  {
    return new RectInt(slot == 1 || slot == 2 ? 301 : 281, slot >= 2 ? 15 : 0,
        PartyFormationIconWidth, PartyFormationIconHeight);
  }

  // The full 2x2 panel is clickable, including the one-pixel gutters.
  // Cell IDs clockwise from top left match the formation positions.
  private bool TryHandlePartyFormationCursor(float x, float y)
  {
    if (reincarnationNaming || HasAnyItemOnCursor()) return false;
    if (x < 280f || x >= 320f || y < 0f || y >= 30f)
      return partyFormationCursor != null;

    bool right = x >= 300f;
    int targetPosition = y < 15f ? (right ? 1 : 0) : (right ? 2 : 3);
    int targetSlot = System.Array.IndexOf(partyFormationPositions, targetPosition);
    if (partyFormationCursor != null)
    {
      // Exchange positions even for an empty roster slot so all cells stay unique.
      if (targetSlot >= 0 && targetSlot != heldPartyFormationSlot)
        (partyFormationPositions[targetSlot], partyFormationPositions[heldPartyFormationSlot]) =
            (partyFormationPositions[heldPartyFormationSlot], partyFormationPositions[targetSlot]);
      return TryReleasePartyFormationCursor();
    }

    if (targetSlot < 0 || GetResurrectedPartyChampion(targetSlot) == null)
      return true; // CSBwin: CharacterAtPosition == -1 -> click ignored.

    Color32[] art = GetPartyFormationIconPixels(GetDosChampionColor(targetSlot));
    if (art == null) return true;
    for (int i = 0; i < art.Length; i++)
      if (art[i].Equals(DungeonViewportLightPalettes[0][0])) art[i].a = 0;
    partyFormationCursor = new Texture2D(PartyFormationIconWidth, PartyFormationIconHeight,
        TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Point };
    partyFormationCursor.SetPixels32(art);
    partyFormationCursor.Apply(false);
    heldPartyFormationSlot = targetSlot;
    PresentEditModePreviewToGameView();
    Repaint();
    return true;
  }

  private bool TryReleasePartyFormationCursor()
  {
    if (partyFormationCursor == null) return false;
    ClearPartyFormationCursor();
    PresentEditModePreviewToGameView();
    Repaint();
    return true;
  }

  // Owner 2026-12-11 (toolbar "Dismiss"): every champion leaves the party and
  // his mirror becomes recruitable again (no longer in resurrectedChampionNames).
  // Formation, leader and spell caster are reset. Refused while an item is held,
  // as for the single-champion dismiss.
  private void DismissWholeParty()
  {
    if (this == null || recruitedChampionNames == null || recruitedChampionNames.Count == 0)
      return;
    if (HasAnyItemOnCursor())
    {
      EditorUtility.DisplayDialog("Dismiss party",
          "Put down the held item before dismissing the party.", "OK");
      return;
    }
    if (championSheetVisible)
      CloseChampionSheet(playExitSound: false);
    ClearPartyFormationCursor();
    foreach (string name in recruitedChampionNames)
    {
      resurrectedChampionNames.Remove(NormalizeChampionAssetKey(name));
      previewSpellDrafts.Remove(name);
    }
    recruitedChampionNames.Clear();
    for (int i = 0; i < partyFormationPositions.Length; i++)
      partyFormationPositions[i] = i;
    partyLeaderIndex = -1;
    previewSpellcasterName = null;
    previewActingChampionSlot = -1;
    SaveChampionPartySession();
    PresentEditModePreviewToGameView();
    Repaint();
  }

  private void ClearPartyFormationCursor()
  {
    if (partyFormationCursor == null) return;
    DestroyImmediate(partyFormationCursor);
    partyFormationCursor = null;
    heldPartyFormationSlot = -1;
    HideHeldItemPointerOverlay();
  }

  private static Color32[] GetPartyFormationIconPixels(Color32 colour)
  {
    // DOS graphic 28 contains four facings. Use the forward frame for
    // champions aligned with the party, in the default formation order.
    Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(
        "Assets/Art/Interface/Champion_Formation_76x14.png");
    const int width = PartyFormationIconWidth;
    const int height = PartyFormationIconHeight;
    if (texture == null || !texture.isReadable || texture.width != 4 * width || texture.height != height)
      return null;
    Color32 key = DungeonViewportLightPalettes[0][12];
    Color32[] art = texture.GetPixels32();
    var icon = new Color32[width * height];
    for (int y = 0; y < height; y++)
      for (int x = 0; x < width; x++)
      {
        Color32 pixel = art[y * texture.width + x];
        icon[y * width + x] = pixel.Equals(key) ? colour : pixel;
      }
    return icon;
  }

  // Shield frame of a status box: 1 px dashes, 2 on 2 off (measured from the
  // owner's CSBwin screenshot). Owner 2026-12-12 (differs from DOS): the dashes
  // move clockwise, about 5 px per second. Drawn before the box contents so the
  // portrait lies over it. Party/own shield blue, fire shield green; with both,
  // whole dashes alternate blue and green.
  private void PaintPartyShieldFrame(Color32[] pixels, int left, HeroDefinition hero)
  {
    Color32 blue = DungeonViewportLightPalettes[0][14];
    Color32 green = DungeonViewportLightPalettes[0][7];
    // Spell shield yellow (owner 2026-12-25). Several shields: whole dashes take
    // their colours in turn.
    var colours = new List<Color32>(3);
    if (HasPreviewShield(hero)) colours.Add(blue);
    if (previewFireShield > 0) colours.Add(green);
    if (previewSpellShield > 0) colours.Add(DungeonViewportLightPalettes[0][11]);
    if (colours.Count == 0) return;
    // Perimeter with the corners counted on both edges: 192 px, a multiple of
    // the 4, 8 and 12 px colour patterns, so there is no seam.
    const int perimeter = 2 * (PartyStatusWidth + PartyStatusHeight);
    int phase = previewShieldFrameUpdates / 2 % (4 * colours.Count);

    for (int p = 0; p < perimeter; p++)
    {
      int step = (p - phase + perimeter) % perimeter;
      if (step % 4 > 1) continue; // gap
      int x, y, q = p;
      if (q < PartyStatusWidth) { x = q; y = 0; }
      else if ((q -= PartyStatusWidth) < PartyStatusHeight) { x = PartyStatusWidth - 1; y = q; }
      else if ((q -= PartyStatusHeight) < PartyStatusWidth)
      { x = PartyStatusWidth - 1 - q; y = PartyStatusHeight - 1; }
      else { x = 0; y = PartyStatusHeight - 1 - (q - PartyStatusWidth); }
      FillChampionSheetRect(pixels, left + x, y, 1, 1, colours[step / 4 % colours.Count]);
    }
  }

  private void PaintPartyFormationIcon(Color32[] pixels, int slot, Color32 colour)
  {
    if (slot == heldPartyFormationSlot) return;
    Color32[] icon = GetPartyFormationIconPixels(colour);
    if (icon == null) return;
    RectInt rect = GetPartyFormationIconRect(partyFormationPositions[slot]);
    for (int y = 0; y < rect.height; y++)
      for (int x = 0; x < rect.width; x++)
        SetChampionSheetPixel(pixels, rect.x + x, rect.y + y, icon[(rect.height - 1 - y) * rect.width + x]);
  }

  // Identify the champion from the actual rendered F1 mirror, not a second
  // projection or a fixed screen rectangle. Empty mirrors are not selectable.
  private bool TryGetClickedChampionMirror(
      float logicalX,
      float logicalY,
      out string championName)
  {
    championName = null;
    if (!TryGetRenderedDosFrontOrnamentHit("ChampionMirror", logicalX, logicalY,
        out WallOrnamentPlacement mirror)
        || string.IsNullOrEmpty(mirror.champion)
        || IsPreviewChampionTaken(mirror.champion))
      return false;
    if (HeroDatabase.GetByName(mirror.champion) == null)
    {
      ReportStrictOrnamentMissing("ChampionMirror", "F1", "champion definition: " + mirror.champion, mirror);
      return false;
    }
    championName = mirror.champion;
    return true;
  }

  private void SaveChampionPartySession()
  {
    if (!championSheetVisible)
      recruitedChampionNames?.RemoveAll(name => !IsPreviewChampionTaken(name));
    EditorPrefs.SetBool(PrefsChampionSheetVisibleKey, championSheetVisible);
    EditorPrefs.SetString(
        PrefsChampionSheetNameKey,
        championSheetName ?? string.Empty);
    EditorPrefs.SetString(
        PrefsResurrectedChampionsKey,
        string.Join("\n", resurrectedChampionNames));
    EditorPrefs.SetInt(PrefsPartyLeaderIndexKey, partyLeaderIndex);
    EditorPrefs.SetString(PrefsSpellcasterNameKey, previewSpellcasterName ?? string.Empty);

    if (recruitedChampionNames == null || recruitedChampionNames.Count == 0)
    {
      EditorPrefs.SetString(PrefsRecruitedChampionsKey, string.Empty);
      return;
    }

    string[] names = recruitedChampionNames.ToArray();
    EditorPrefs.SetString(
        PrefsRecruitedChampionsKey,
        string.Join("\n", names));
  }

  private void RestoreChampionPartySession()
  {
    if (recruitedChampionNames == null)
      recruitedChampionNames = new List<string>(4);

    if (EditorPrefs.HasKey(PrefsResurrectedChampionsKey))
    {
      resurrectedChampionNames.Clear();
      string savedTaken = EditorPrefs.GetString(
          PrefsResurrectedChampionsKey, string.Empty);
      foreach (string key in savedTaken.Split('\n'))
      {
        if (!string.IsNullOrEmpty(key))
          resurrectedChampionNames.Add(key);
      }
    }
    partyLeaderIndex = EditorPrefs.GetInt(PrefsPartyLeaderIndexKey, -1);
    previewSpellcasterName = EditorPrefs.GetString(PrefsSpellcasterNameKey, string.Empty);

    if (EditorPrefs.HasKey(PrefsRecruitedChampionsKey))
    {
      string saved = EditorPrefs.GetString(
          PrefsRecruitedChampionsKey,
          string.Empty);
      if (!string.IsNullOrEmpty(saved))
      {
        recruitedChampionNames.Clear();
        string[] parts = saved.Split('\n');
        for (int i = 0; i < parts.Length && recruitedChampionNames.Count < 4; i++)
        {
          if (!string.IsNullOrEmpty(parts[i]))
            recruitedChampionNames.Add(parts[i]);
        }
      }
    }

    if (EditorPrefs.HasKey(PrefsChampionSheetNameKey))
    {
      string savedName = EditorPrefs.GetString(
          PrefsChampionSheetNameKey,
          string.Empty);
      if (!string.IsNullOrEmpty(savedName))
        championSheetName = savedName;
    }

    if (EditorPrefs.HasKey(PrefsChampionSheetVisibleKey))
    {
      championSheetVisible = EditorPrefs.GetBool(
          PrefsChampionSheetVisibleKey,
          championSheetVisible);
    }

    if (championSheetVisible)
      EnsureOpenCharacterSheetHasPartySlot1();
  }

  /// <summary>
  /// Dedicated Character Sheet renderer. This is intentionally independent
  /// from every Champion Mirror / dungeon-depth render path.
  /// </summary>
  private void ComposeCharacterSheetModePreview(Color32[] pixels)
  {
    if (pixels == null || pixels.Length != PreviewWidth * PreviewHeight)
      return;

    // Character Sheet mode uses its own UI hierarchy, completely separate
    // from Champion Mirror and dungeon rendering.
    // 1) Fill the complete 320x200 preview with the DOS black background.
    Color32 background = DungeonViewportLightPalettes[0][0];
    for (int i = 0; i < pixels.Length; i++)
      pixels[i] = background;

    // 2) Draw a solid grey panel at screen X=0, Y=33, size 224x136.
    Color32 panelGrey = new Color32(73, 73, 73, 255);
    const int panelLeft = 0;
    const int panelTop = 33;
    for (int screenY = panelTop; screenY < panelTop + DungeonViewportHeight; screenY++)
    {
      if (screenY < 0 || screenY >= PreviewHeight)
        continue;

      int destinationY = PreviewHeight - 1 - screenY;
      int destinationRow = destinationY * PreviewWidth + panelLeft;
      for (int x = 0; x < DungeonViewportWidth; x++)
        pixels[destinationRow + x] = panelGrey;
    }

    // 3) Draw Champions_Background_67x29 at screen X=0, Y=0.
    Texture2D statusBackground = GetChampionsBackgroundTexture();
    if (statusBackground != null)
    {
      const int statusLeft = 0;
      const int statusTop = 0;
      const int statusWidth = 67;
      const int statusHeight = 29;
      Color32[] statusSource = statusBackground.GetPixels32();
      for (int sourceY = 0; sourceY < statusHeight; sourceY++)
      {
        int screenY = statusTop + (statusHeight - 1 - sourceY);
        if (screenY < 0 || screenY >= PreviewHeight)
          continue;

        int destinationY = PreviewHeight - 1 - screenY;
        int sourceRow = sourceY * statusWidth;
        int destinationRow = destinationY * PreviewWidth + statusLeft;
        System.Array.Copy(
            statusSource, sourceRow, pixels, destinationRow, statusWidth);
      }
    }

    // 4) Draw CharacterSheet_224x136 at screen X=0, Y=33.
    // STRICT: no fallback asset and no silent skip. If the exact expected asset
    // cannot be loaded as 224x136, show an explicit ERROR and stop composing
    // the Character Sheet UI.
    Texture2D sheet = GetCharacterSheetTexture();
    if (sheet == null)
    {
      PaintCharacterSheetError(
          pixels,
          "ERROR CHARACTER SHEET");
      return;
    }

    const int screenLeft = 0;
    const int screenTop = 33;
    Color32[] source = sheet.GetPixels32();
    for (int sourceY = 0; sourceY < DungeonViewportHeight; sourceY++)
    {
      int screenY = screenTop + (DungeonViewportHeight - 1 - sourceY);
      if (screenY < 0 || screenY >= PreviewHeight)
        continue;

      int destinationY = PreviewHeight - 1 - screenY;
      int sourceRow = sourceY * DungeonViewportWidth;
      int destinationRow = destinationY * PreviewWidth + screenLeft;
      for (int x = 0; x < DungeonViewportWidth; x++)
      {
        Color32 sourcePixel = source[sourceRow + x];
        if (sourcePixel.a == 0)
          continue;

        int destinationIndex = destinationRow + x;
        if (sourcePixel.a == 255)
        {
          pixels[destinationIndex] = sourcePixel;
          continue;
        }

        Color32 destinationPixel = pixels[destinationIndex];
        int alpha = sourcePixel.a;
        int inverseAlpha = 255 - alpha;
        pixels[destinationIndex] = new Color32(
            (byte)((sourcePixel.r * alpha + destinationPixel.r * inverseAlpha + 127) / 255),
            (byte)((sourcePixel.g * alpha + destinationPixel.g * inverseAlpha + 127) / 255),
            (byte)((sourcePixel.b * alpha + destinationPixel.b * inverseAlpha + 127) / 255),
            255);
      }
    }

    // 5) Draw the first recruited Champion portrait OVER Champions_Background_67x29.
    // Party slot 1 is screen X=7, Y=0. Strict: no silent skip.
    // Domain reload restores the open sheet and can restore an empty party.
    // Slot 1 is the sheet champion, then the D1 mirror still in front.
    EnsureOpenCharacterSheetHasPartySlot1();
    if (recruitedChampionNames == null || recruitedChampionNames.Count == 0)
    {
      championSheetVisible = false;
      return;
    }

    string firstChampionName = recruitedChampionNames[0];
    HeroDefinition firstHero = GetPreviewChampionDefinition(firstChampionName);
    if (firstHero == null)
    {
      Debug.LogError(
          "[ViewportLayoutEditor] ERROR: Recruited Champion definition not found: "
          + firstChampionName);
      PaintCharacterSheetError(pixels, "ERROR CHAMPION PORTRAIT");
    }
    else
    {
      PaintChampionSheetPortrait(pixels, firstHero);
    }

    // 6) Paint the selected Champion data and starting equipment.
    // This is the generic Character Sheet path: HeroDefinition.StartingItems
    // is resolved into equipment slots (hand/torso/legs/etc.) and rendered
    // over the transparent CharacterSheet layout. IAIDO therefore receives
    // his Samurai Sword, Ghi and Ghi Trousers from champion data; there is no
    // IAIDO-specific draw branch here.
    PaintChampionSheetStats(pixels);

    // Keep the frame from the sheet artwork and replace its 9x9 interior.
    FillChampionSheetRect(pixels, 168, 36, 9, 9, new Color32(255, 255, 255, 255));
    DrawChampionSheetTextWithInk(pixels, BuildChampionSheetStatusGlyphs(), 170, 38, "D",
        new Color32(255, 0, 0, 255), preserveBackground: true);

    // Eye interaction overlay. The normal eye remains part of the static
    // CharacterSheet PNG; only after the player clicks it do we place the
    // moved-eye PNG 1:1 over the same 16x16 pixels.
    PaintChampionMovedEyeOverlay(pixels);
    PaintChampionMiddleEyeOverlay(pixels);
    PaintChampionLevelUpFrame(pixels);
    PaintChampionEatingAnimation(pixels);
    // Diagnostic numbers are painted after the mouth sprite so slot 32 stays visible.
    if (showChampionSlotNumbers)
    {
      PaintChampionAllPurposeSlotNumbers(pixels);
      PaintChampionRemainingSlotNumbers(pixels);
    }

    // Eye detail overlays take priority over the current inventory panel.
    if (reincarnationNaming)
      PaintReincarnationNamingPanel(pixels);
    else if (championEyePressed && !string.IsNullOrEmpty(previewReadingScrollText))
      PaintPreviewReadingScroll(pixels);
    else if (championHeldItemOverEye)
      PaintChampionHeldItemEyePanel(pixels);
    else if (championEyeStatsVisible)
      PaintChampionEyeStatsPanel(pixels);
    else if (!championMouthPressed
        && !resurrectedChampionNames.Contains(NormalizeChampionAssetKey(championSheetName)))
      PaintResurrectReincarnateOverlay(pixels);
    else
      PaintChampionFoodWaterPanel(pixels);
  }

  // Pixel-accurate 16x16 rectangle measured from CharacterSheet_224x136.png.
  // Used by BOTH item drawing and pointer hit testing. Inventory-local Y
  // is converted to the 320x200 screen by adding 33 exactly once.
  private static Rect GetChampionSheetItemScreenRect(int slotX, int slotY)
  {
    int iconX = slotX + 1;
    int iconY = slotY + 1;
    if (IsChampionBackpackSlot(slotX, slotY))
    {
      // Backpack row 2 is immediately below the shared separator.
      iconX = slotX + 1;
      iconY = slotY == 15 ? 16 : 33;
    }
    return new Rect(iconX, ChampionSheetInventoryScreenTop + iconY,
        ChampionSheetItemSize, ChampionSheetItemSize);
  }

  private static Dictionary<char, Color32[]> BuildChampionSheetStatusGlyphs()
  {
    return ChampionSheetFont;
  }

  private static Dictionary<char, Color32[]> CreateChampionSheetStatusGlyphs()
  {
    Dictionary<char, Color32[]> glyphs = new Dictionary<char, Color32[]>();

    // Fixed 5x5 character-sheet font. Each glyph is written directly into the
    // 320x200 pixel buffer: no scaling, smoothing, bearing correction, or
    // runtime font substitution can change the status numbers.
    AddChampionSheetPatternGlyph(glyphs, '0', ".###." + "#...#" + "#...#" + "#...#" + ".###.");
    AddChampionSheetPatternGlyph(glyphs, '1', "..#.." + ".##.." + "..#.." + "..#.." + ".###.");
    AddChampionSheetPatternGlyph(glyphs, '2', ".###." + "....#" + ".###." + "#...." + "#####");
    AddChampionSheetPatternGlyph(glyphs, '3', "####." + "....#" + ".###." + "....#" + "####.");
    AddChampionSheetPatternGlyph(glyphs, '4', "#...#" + "#...#" + "#####" + "....#" + "....#");
    AddChampionSheetPatternGlyph(glyphs, '5', "#####" + "#...." + "####." + "....#" + "####.");
    AddChampionSheetPatternGlyph(glyphs, '6', ".###." + "#...." + "####." + "#...#" + ".###.");
    AddChampionSheetPatternGlyph(glyphs, '7', "#####" + "....#" + "...#." + "..#.." + ".#...");
    AddChampionSheetPatternGlyph(glyphs, '8', ".###." + "#...#" + ".###." + "#...#" + ".###.");
    AddChampionSheetPatternGlyph(glyphs, '9', ".###." + "#...#" + ".####" + "....#" + ".###.");
    AddChampionSheetPatternGlyph(glyphs, '/', "....#" + "...#." + "..#.." + ".#..." + "#....");
    AddChampionSheetPatternGlyph(glyphs, '\\', "#...." + ".#..." + "..#.." + "...#." + "....#");
    AddChampionSheetPatternGlyph(glyphs, ';', "....." + "..#.." + "....." + "..#.." + ".#...");
    AddChampionSheetPatternGlyph(glyphs, '.', "....." + "....." + "....." + "....." + "..#..");
    AddChampionSheetPatternGlyph(glyphs, ',', "....." + "....." + "....." + "..#.." + ".#...");

    AddChampionSheetPatternGlyph(glyphs, 'A', ".###." + "#...#" + "#####" + "#...#" + "#...#");
    AddChampionSheetPatternGlyph(glyphs, 'B', "####." + "#...#" + "####." + "#...#" + "####.");
    AddChampionSheetPatternGlyph(glyphs, 'D', "####." + "#...#" + "#...#" + "#...#" + "####.");
    AddChampionSheetPatternGlyph(glyphs, 'E', "#####" + "#...." + "####." + "#...." + "#####");
    AddChampionSheetPatternGlyph(glyphs, 'G', ".###." + "#...." + "#.###" + "#...#" + ".###.");
    AddChampionSheetPatternGlyph(glyphs, 'H', "#...#" + "#...#" + "#####" + "#...#" + "#...#");
    AddChampionSheetPatternGlyph(glyphs, 'I', "#####" + "..#.." + "..#.." + "..#.." + "#####");
    AddChampionSheetPatternGlyph(glyphs, 'K', "#...#" + "#..#." + "###.." + "#..#." + "#...#");
    AddChampionSheetPatternGlyph(glyphs, 'L', "#...." + "#...." + "#...." + "#...." + "#####");
    AddChampionSheetPatternGlyph(glyphs, 'M', "#...#" + "##.##" + "#.#.#" + "#...#" + "#...#");
    AddChampionSheetPatternGlyph(glyphs, 'N', "#...#" + "##..#" + "#.#.#" + "#..##" + "#...#");
    AddChampionSheetPatternGlyph(glyphs, 'O', ".###." + "#...#" + "#...#" + "#...#" + ".###.");
    AddChampionSheetPatternGlyph(glyphs, 'P', "####." + "#...#" + "####." + "#...." + "#....");
    AddChampionSheetPatternGlyph(glyphs, 'R', "####." + "#...#" + "####." + "#..#." + "#...#");
    AddChampionSheetPatternGlyph(glyphs, 'S', ".####" + "#...." + ".###." + "....#" + "####.");
    AddChampionSheetPatternGlyph(glyphs, 'U', "#...#" + "#...#" + "#...#" + "#...#" + ".###.");
    AddChampionSheetPatternGlyph(glyphs, 'W', "#...#" + "#...#" + "#.#.#" + "##.##" + "#...#");
    AddChampionSheetPatternGlyph(glyphs, 'T', "#####" + "..#.." + "..#.." + "..#.." + "..#..");
    AddChampionSheetPatternGlyph(glyphs, 'C', ".####" + "#...." + "#...." + "#...." + ".####");
    AddChampionSheetPatternGlyph(glyphs, 'F', "#####" + "#...." + "####." + "#...." + "#....");
    AddChampionSheetPatternGlyph(glyphs, 'V', "#...#" + "#...#" + "#...#" + ".#.#." + "..#..");
    AddChampionSheetPatternGlyph(glyphs, 'X', "#...#" + ".#.#." + "..#.." + ".#.#." + "#...#");
    AddChampionSheetPatternGlyph(glyphs, 'Y', "#...#" + ".#.#." + "..#.." + "..#.." + "..#..");
    AddChampionSheetPatternGlyph(glyphs, 'J', "..###" + "...#." + "...#." + "#..#." + ".##..");
    AddChampionSheetPatternGlyph(glyphs, 'Q', ".###." + "#...#" + "#...#" + "#.###" + ".####");
    AddChampionSheetPatternGlyph(glyphs, 'Z', "#####" + "...#." + "..#.." + ".#..." + "#####");
    AddChampionSheetPatternGlyph(glyphs, '-', "....." + "....." + "#####" + "....." + ".....");
    AddChampionSheetPatternGlyph(glyphs, ':', "....." + "..#.." + "....." + "..#.." + ".....");
    AddChampionSheetPatternGlyph(glyphs, '(', "...#." + "..#.." + "..#.." + "..#.." + "...#.");
    AddChampionSheetPatternGlyph(glyphs, ')', ".#..." + "..#.." + "..#.." + "..#.." + ".#...");
    AddChampionSheetPatternGlyph(glyphs, '+', "....." + "..#.." + ".###." + "..#.." + ".....");
    AddChampionSheetPatternGlyph(glyphs, '%', "##..#" + "##.#." + "..#.." + ".#.##" + "#..##");
    AddChampionSheetPatternGlyph(glyphs, '!', "..#.." + "..#.." + "..#.." + "....." + "..#..");
    AddChampionSheetPatternGlyph(glyphs, '?', ".###." + "#...#" + "...#." + "....." + "..#..");
    AddChampionSheetPatternGlyph(glyphs, '=', "....." + "#####" + "....." + "#####" + ".....");
    AddChampionSheetPatternGlyph(glyphs, '_', "....." + "....." + "....." + "....." + "#####");
    AddChampionSheetPatternGlyph(glyphs, '\'', "..#.." + "..#.." + "....." + "....." + ".....");

    const string required = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789/.,-:()+%!?='_";
    foreach (char character in required)
    {
      if (!glyphs.TryGetValue(character, out Color32[] bitmap)
          || bitmap == null
          || bitmap.Length != ChampionSheetGlyphWidth * ChampionSheetGlyphHeight)
        throw new System.InvalidOperationException(
            "[ViewportLayoutEditor] Incomplete Champion Sheet 5x5 font: missing/invalid glyph '"
            + character + "'.");
    }
    return glyphs;
  }

  private void DrawChampionSheetBitmapText(
      Color32[] pixels,
      string text,
      int visibleX,
      int visibleTop,
      Color32 color)
  {
    if (pixels == null || string.IsNullOrEmpty(text))
      return;

    DungeonBitmapFont bitmapFont = FindEditModeBitmapFont();
    if (bitmapFont == null)
      return;

    // DungeonBitmapFont has the same two-pixel left bearing used by the
    // champion-name renderer. Coordinates here describe the visible ink,
    // matching the 320x200 original reference image.
    const int glyphLeftBearing = 2;
    bitmapFont.DrawText(
        pixels,
        PreviewWidth,
        PreviewHeight,
        text,
        visibleX - glyphLeftBearing,
        PreviewHeight - visibleTop - DungeonBitmapFont.DebugGlyphHeight,
        color,
        0,
        0,
        PreviewWidth,
        PreviewHeight,
        6);
  }

  private bool TryCaptureChampionSheetGlyphs(
      Color32[] pixels,
      out Dictionary<char, Color32[]> glyphs)
  {
    glyphs = new Dictionary<char, Color32[]>();
    // Digits and marks already drawn on the layout image.
    CaptureChampionSheetGlyph(pixels, glyphs, '6', 61, 145);
    CaptureChampionSheetGlyph(pixels, glyphs, '0', 67, 145);
    CaptureChampionSheetGlyph(pixels, glyphs, '/', 73, 145);
    CaptureChampionSheetGlyph(pixels, glyphs, '1', 61, 161);
    CaptureChampionSheetGlyph(pixels, glyphs, '9', 160, 161);
    CaptureChampionSheetGlyph(pixels, glyphs, '.', 166, 161);
    CaptureChampionSheetGlyph(pixels, glyphs, '8', 172, 161);
    CaptureChampionSheetGlyph(pixels, glyphs, '4', 190, 161);
    CaptureChampionSheetGlyph(pixels, glyphs, '2', 196, 161);
    AddChampionSheetPatternGlyph(
        glyphs, '3', ".###." + "....#" + "..##." + "....#" + ".###.");
    // Original DOS 5, measured from the (10,4) North stamina "65".
    // The bottom row is a full bar, not the rounded ".###." shape.
    AddChampionSheetPatternGlyph(
        glyphs, '5', "#####" + "#...." + "####." + "....#" + "####.");
    AddChampionSheetPatternGlyph(
        glyphs, '7', "#####" + "...#." + "..#.." + ".#..." + "#....");
    return glyphs.ContainsKey('0') && glyphs.ContainsKey('6');
  }

  private static void AddChampionSheetPatternGlyph(
      Dictionary<char, Color32[]> glyphs,
      char character,
      string pattern)
  {
    Color32 ink = new Color32(182, 182, 182, 255);
    Color32 panel = new Color32(73, 73, 73, 255);
    Color32[] glyph = new Color32[
        ChampionSheetGlyphWidth * ChampionSheetGlyphHeight];
    for (int i = 0; i < glyph.Length; i++)
      glyph[i] = i < pattern.Length && pattern[i] == '#' ? ink : panel;
    glyphs[character] = glyph;
  }

  private void PaintChampionSheetName(Color32[] pixels)
  {
    HeroDefinition hero = GetPreviewChampionDefinition(championSheetName);
    if (reincarnationNaming) return;
    string label = GetChampionSheetFullName(hero, championSheetName);
    string key = NormalizeChampionAssetKey(championSheetName);
    if (resurrectedChampionNames.Contains(key) && EditorPrefs.HasKey(PrefsReincarnatedNamePrefix + key))
      label = (GetPreviewChampionDisplayName(championSheetName) + " "
          + EditorPrefs.GetString(PrefsReincarnatedTitlePrefix + key, string.Empty)).TrimEnd();
    HeroDefinition leader = GetResurrectedPartyChampion(partyLeaderIndex);
    bool isLeader = leader != null && string.Equals(leader.Name, championSheetName,
        System.StringComparison.OrdinalIgnoreCase);

    DungeonBitmapFont bitmapFont = FindEditModeBitmapFont();
    if (bitmapFont == null || string.IsNullOrEmpty(label))
      return;

    // Zero-based screen position requested for the visible hero-name ink:
    // X=3, Y=35. The bitmap font has a 2px left bearing, so its cell origin
    // is X=1. DrawText uses bottom-origin Y, hence the conversion below.
    const int visibleNameX = 3;
    const int visibleNameTop = 35;
    const int glyphLeftBearing = 2;
    bitmapFont.DrawText(
        pixels,
        PreviewWidth,
        PreviewHeight,
        label,
        visibleNameX - glyphLeftBearing,
        PreviewHeight - visibleNameTop - DungeonBitmapFont.DebugGlyphHeight,
        DungeonViewportLightPalettes[0][isLeader ? 11 : 9],
        0,
        0,
        PreviewWidth,
        PreviewHeight,
        6);
  }

  private void PaintCharacterSheetError(Color32[] pixels, string message)
  {
    DungeonBitmapFont bitmapFont = FindEditModeBitmapFont();
    if (bitmapFont == null || pixels == null || string.IsNullOrEmpty(message))
      return;

    bitmapFont.DrawText(
        pixels,
        PreviewWidth,
        PreviewHeight,
        message,
        4,
        PreviewHeight - 50 - DungeonBitmapFont.DebugGlyphHeight,
        new Color32(255, 255, 0, 255),
        0,
        0,
        PreviewWidth,
        PreviewHeight,
        6);
  }

  private static string GetChampionSheetFullName(
      HeroDefinition hero,
      string fallbackName)
  {
    string baseName = hero != null && !string.IsNullOrEmpty(hero.Name)
        ? hero.Name.Trim()
        : (fallbackName ?? string.Empty).Trim();

    if (hero == null)
      return baseName;

    // Character-sheet UI owns the full champion caption. Keep this independent
    // from Champion Mirror/F1 rendering. Prefer a full/display name supplied by
    // HeroDefinition; otherwise combine Name with its title if one is present.
    string fullName = GetHeroTextMember(
        hero,
        "FullName",
        "DisplayName",
        "LongName");
    if (!string.IsNullOrEmpty(fullName)
        && !string.Equals(
            fullName.Trim(), baseName, System.StringComparison.OrdinalIgnoreCase))
    {
      return fullName.Trim();
    }

    string title = GetHeroTextMember(
        hero,
        "Title",
        "Subtitle",
        "SubTitle",
        "Epithet");
    if (!string.IsNullOrEmpty(title))
    {
      title = title.Trim();
      if (string.IsNullOrEmpty(baseName))
        return title;
      if (baseName.IndexOf(title, System.StringComparison.OrdinalIgnoreCase) < 0)
        return baseName + " " + title;
    }

    // The Hall of Champions source identifies Zed by the short name. Preserve
    // the original full character-sheet caption when no title field is exposed
    // by the runtime HeroDefinition.
    if (string.Equals(baseName, "ZED", System.StringComparison.OrdinalIgnoreCase))
      return "ZED DUKE OF BANVILLE";

    return baseName;
  }

  private void ResetChampionSheetAfterScriptReload()
  {
    reincarnationNaming = false;
    championSheetVisible = false;
    championSheetName = null;
    championEyeMoved = false;
    championEyeMiddle = false;
    championEyeStatsVisible = false;
    championEyePressed = false;
    championMouthPressed = false;
    // Persist the closed state so another editor window/reload won't reopen it.
    // Do not reset the saved map pose or recruited champions.
    EditorPrefs.SetBool(PrefsChampionSheetVisibleKey, false);
    EditorPrefs.SetString(PrefsChampionSheetNameKey, string.Empty);
  }

}