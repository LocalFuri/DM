using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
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

  // Right-click closes an open champion sheet anywhere inside the game's
  // 320x200 logical image, independently of equipment hit testing.
  private static bool DispatchGameViewChampionRightClickClose(
      EditorWindow gameView,
      Vector2 windowMouse,
      Event imguiEvent,
      UnityEngine.UIElements.PointerDownEvent pointerEvent)
  {
    ViewportLayoutEditor window = FindOpenViewEditWindow();
    if (window == null || !window.championSheetVisible || gameView == null)
      return false;

    if (!window.TryGetLogical320x200FromGameView(
            gameView, windowMouse, out Vector2 logical)
        || logical.x < 0f || logical.x >= PreviewWidth
        || logical.y < 0f || logical.y >= PreviewHeight)
      return false;

    window.CloseChampionSheetByPlayer();
    UpdateHeldItemPointerOverlay(gameView, windowMouse);
    if (imguiEvent != null)
      imguiEvent.Use();
    if (pointerEvent != null)
      pointerEvent.StopPropagation();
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
    CloseChampionSheet(true);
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
    previewAutoPlacementHighlights[key] = EditorApplication.timeSinceStartup
        + ChampionAutoPlacementHighlightSeconds;
    EditorApplication.update -= UpdateChampionAutoHighlights;
    EditorApplication.update += UpdateChampionAutoHighlights;
  }

  private void UpdateChampionAutoHighlights()
  {
    double now = EditorApplication.timeSinceStartup;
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
    double now = EditorApplication.timeSinceStartup;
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

  // Source: CSBwin graphic 0x22F, signed big-endian FoodValue[8].
  // Original objNI_Shank is displayed in this Unity project as Drumstick.
  private static bool TryGetOriginalFoodNutrition(string name, out int value)
  {
    value = 0;
    switch ((name ?? string.Empty).Trim().ToUpperInvariant())
    {
      case "APPLE": value = 500; return true;
      case "CORN": value = 600; return true;
      case "BREAD": value = 650; return true;
      case "CHEESE": value = 820; return true;
      case "SCREAMER SLICE": value = 550; return true;
      case "WORM ROUND": value = 350; return true;
      case "SHANK":
      case "DRUMSTICK": value = 990; return true;
      case "DRAGON STEAK": value = 1400; return true;
      default: return false;
    }
  }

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
    championEatAnimationDurationSeconds = System.Math.Max(0.01, (double)sound.length);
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
      bool clickedEye = previewHeldChampionCursor != null
          ? IsHeldChampionItemOverEye(logicalX, logicalY)
          : (logicalX >= eyeX && logicalX < eyeX + eyeWidth
              && logicalY >= eyeY && logicalY < eyeY + eyeHeight);
      if (clickedEye)
      {
        // Holding an item over the Eye requires an actual left-button press.
        // Never drop the item into the Eye.
        if (previewHeldChampionCursor != null)
        {
          championEyePressed = true;
          SetChampionHeldItemOverEye(true);
          return true;
        }
        championEyePressed = true;
        championEyeMoved = true;
        championEyeMiddle = false;
        championEyeStatsVisible = !championEyeStatsVisible;
        championMouthPressed = false;
        PresentEditModePreviewToGameView();
        Repaint();
        return true;
      }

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
        if (eaten) championEatAnimationStarted = EditorApplication.timeSinceStartup;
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

    if (!TryAutoEquipHeldWeaponOnHeroClick(championName)
        && previewHeldChampionCursor != null)
      TryAutoEquipHeldArmor(championName);
    championSheetName = championName;
    championSheetVisible = true;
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
    if (hero == null) return false;

    if (HasAnyItemOnCursor())
    {
      if (!TryAutoEquipHeldWeaponOnHeroClick(hero.Name, allowOrdinaryWorldItem: true)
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

    if (championSheetVisible && championSheetName == hero.Name) return true;
    championSheetName = hero.Name;
    championSheetVisible = true;
    championEyeMoved = false;
    championHeldItemOverEye = false;
    championEyeMiddle = false;
    championEyeStatsVisible = false;
    championEyePressed = false;
    championMouthPressed = false;
    SaveSessionPrefs();
    PresentEditModePreviewToGameView();
    Repaint();
    return true;
  }

  private void SelectPreviewPartyLeader(int slot)
  {
    if (partyLeaderIndex == slot) return;
    partyLeaderIndex = slot;
    PlayEditorPreviewClip(AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Audio/Harpup.wav"));
    SaveSessionPrefs();
    PresentEditModePreviewToGameView();
    Repaint();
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
      FillChampionSheetRect(pixels, left, 0, PartyStatusWidth, PartyStatusHeight, panel);
      if (selected)
      {
        BlitPartyHudTexture(pixels, GetChampionsBackgroundTexture(), left, 0);
        PaintChampionSheetPortrait(pixels, hero, left);
      }
      else
      {
        const int leftHandInset = 3;
        string statusName = GetPreviewChampionDisplayName(hero.Name);
        if (statusName.Length > 7) statusName = statusName.Substring(0, 7);
        FillChampionSheetRect(pixels, left, 0, PartyNameStripWidth, PartyNameStripHeight,
            DungeonViewportLightPalettes[0][1]);
        DrawPreviewStatusLine(pixels, glyphs, statusName, 1,
            DungeonViewportLightPalettes[0][slot == partyLeaderIndex ? 11 : 9],
            screenX: left + leftHandInset - 2);
        PaintPartyStatusHand(pixels, hero, left + leftHandInset, ChampionSheetLeftHandX, ChampionSheetLeftHandY, border);
        PaintPartyStatusHand(pixels, hero, left + 23, ChampionSheetRightHandX, ChampionSheetRightHandY, border);
      }
      const int statusBarHeight = 25;
      if (hero.Resources.Health > 0) FillChampionSheetRect(pixels, left + 45, 2, 4, statusBarHeight, ink);
      if (hero.Resources.Stamina > 0)
      {
        int staminaHeight = Mathf.CeilToInt(
            (float)GetChampionStaminaTenths(hero) / hero.Resources.Stamina * statusBarHeight);
        if (staminaHeight > 0)
          FillChampionSheetRect(pixels, left + 52, 2 + statusBarHeight - staminaHeight, 4, staminaHeight, ink);
      }
      if (GetPreviewChampionMana(hero) > 0) FillChampionSheetRect(pixels, left + 59, 2, 4, statusBarHeight, ink);
      if (!inventoryOpen) PaintPartyActionIcon(pixels, hero, 233 + column * 22);
      if (GetResurrectedPartyChampion(slot) != null) PaintPartyFormationIcon(pixels, slot, ink);
    }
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

  private int GetChampionStaminaTenths(HeroDefinition hero)
  {
    return previewChampionStamina.TryGetValue(hero.Name, out int stamina)
        ? stamina : hero.Resources.Stamina;
  }

  private int GetChampionMaximumLoadTenths(HeroDefinition hero)
  {
    int capacity = hero.Attributes.Strength * 8 + 100;
    int halfStamina = hero.Resources.Stamina / 2;
    int stamina = GetChampionStaminaTenths(hero);
    if (stamina < halfStamina)
    {
      capacity /= 2;
      capacity += capacity * stamina / halfStamina;
    }
    return (capacity + 9) / 10 * 10;
  }

  private int GetWorldItemLoadTenths(string name)
  {
    if (previewWorldItemWeights == null)
    {
      previewWorldItemWeights = new Dictionary<string, int>(System.StringComparer.OrdinalIgnoreCase);
      TextAsset asset = AssetDatabase.LoadAssetAtPath<TextAsset>(
          "Assets/Art/Items/DungeonMasterItems-with-slot-rules.json");
      var rows = asset != null ? JsonUtility.FromJson<PreviewItemWeightTable>(asset.text)?.items : null;
      if (rows != null)
      {
        foreach (var row in rows)
        {
          int weight = Mathf.RoundToInt(row.weight * 10f);
          previewWorldItemWeights.TryAdd(NormalizeChampionAssetKey(row.name), weight);
          previewWorldItemWeights.TryAdd(NormalizeChampionAssetKey(row.spriteKey), weight);
          if (row.variants != null)
            foreach (string variant in row.variants)
              previewWorldItemWeights.TryAdd(NormalizeChampionAssetKey(variant), weight);
        }
      }
    }
    return previewWorldItemWeights.TryGetValue(NormalizeChampionAssetKey(name), out int result)
        ? result : 0;
  }

  private int GetChampionCurrentLoadTenths(HeroDefinition hero)
  {
    if (hero == null || hero.StartingItems == null) return 0;
    int total = 0;
    for (int i = 0; i < hero.StartingItems.Count; i++)
    {
      HeroStartingItem item = hero.StartingItems[i];
      if (item == null || IsChampionItemRemoved(hero.Name, i)) continue;
      string sourceKey = ChampionItemSourceKey(hero.Name, i);
      if (previewChampionItemInstanceIds.TryGetValue(sourceKey, out string id))
      {
        if (!previewItemInstances.TryGetValue(id, out ItemInstance physical))
        {
          Debug.LogError("CHAMPION LOAD: Missing item instance " + id);
          continue;
        }
        if (physical.Location != "ChampionSlot"
            || !string.Equals(physical.OwnerChampion, hero.Name,
                System.StringComparison.OrdinalIgnoreCase)) continue;
      }
      // An untouched starting item may not yet have an ItemInstance; it is
      // still carried until an actual pickup/transfer removes it.
      int count = item.ChargeCount > 0 ? item.ChargeCount : 1;
      total += item.WeightTenths * count;
    }
    foreach (ChampionReceivedItem received in previewReceivedChampionItems.Values)
    {
      if (!string.Equals(received.ownerHero, hero.Name,
              System.StringComparison.OrdinalIgnoreCase)) continue;
      HeroDefinition source = HeroDatabase.GetByName(received.sourceHero);
      if (source == null || source.StartingItems == null
          || received.sourceIndex < 0
          || received.sourceIndex >= source.StartingItems.Count)
      {
        Debug.LogError("CHAMPION LOAD: Invalid transferred item source for " + hero.Name);
        continue;
      }
      string key = ChampionItemSourceKey(received.sourceHero, received.sourceIndex);
      if (!previewChampionItemInstanceIds.TryGetValue(key, out string id)
          || !previewItemInstances.TryGetValue(id, out ItemInstance physical))
      {
        Debug.LogError("CHAMPION LOAD: Missing transferred item instance " + key);
        continue;
      }
      if (physical.Location != "ChampionSlot"
          || !string.Equals(physical.OwnerChampion, hero.Name,
              System.StringComparison.OrdinalIgnoreCase)) continue;
      HeroStartingItem item = source.StartingItems[received.sourceIndex];
      if (item == null)
      {
        Debug.LogError("CHAMPION LOAD: Null transferred item " + key);
        continue;
      }
      int count = item.ChargeCount > 0 ? item.ChargeCount : 1;
      total += item.WeightTenths * count;
    }
    foreach (var item in previewWorldWeaponsInHands.Values)
      if (string.Equals(item.ownerHero, hero.Name, System.StringComparison.OrdinalIgnoreCase))
        total += GetWorldItemLoadTenths(item.originalFloor.type);
    return total;
  }

  private static int GetPreviewChampionMana(HeroDefinition hero)
  {
    return PreviewSpellTestMana >= 0 ? PreviewSpellTestMana : hero.Resources.Mana;
  }

  private void PaintChampionSheetStats(Color32[] pixels)
  {
    PaintChampionSheetName(pixels);
    ClearChampionSheetEquipment(pixels);
    HeroDefinition hero = GetPreviewChampionDefinition(championSheetName);
    PaintChampionSheetPortrait(pixels, hero);
    PaintChampionSheetEquipment(pixels, hero);
    PaintReceivedChampionEquipment(pixels, championSheetName);
    PaintChampionHeadSlotMarker(pixels, hero);
    PaintChampionEquipmentSlotMarker(pixels, hero, 5, 32, "Neck");
    PaintChampionEquipmentSlotMarker(pixels, hero, 33, 45, "Torso");
    PaintChampionEquipmentSlotMarker(pixels, hero, 33, 65, "Legs_both");
    PaintChampionEquipmentSlotMarker(pixels, hero, 33, 85, "Feet_both");
    PaintChampionEquipmentSlotMarker(pixels, hero,
        ChampionSheetLeftHandX, ChampionSheetLeftHandY, "Hand_right");
    PaintChampionEquipmentSlotMarker(pixels, hero,
        ChampionSheetRightHandX, ChampionSheetRightHandY, "Hand_left");
    // Neck is at screen (5,65), distinct from the upper-right pouch.
    PaintChampionEquipmentSlotMarker(pixels, hero, 5, 72, "Pouch_side");
    PaintChampionEquipmentSlotMarker(pixels, hero,
        ChampionSheetRightHandX, 72, "Quiver");
    PaintChampionAutoHighlights(pixels, championSheetName);
    if (hero == null || hero.Resources == null || hero.Attributes == null)
      return;

    int health = hero.Resources.Health;
    int stamina = GetChampionStaminaTenths(hero) / 10;
    int mana = GetPreviewChampionMana(hero);
    // LOAD follows physical ownership, not the immutable starting template.
    // A removed/cursor/floor item weighs nothing for this champion; a received
    // item contributes its original weight exactly once to its new owner.
    int loadTenths = GetChampionCurrentLoadTenths(hero);

    int maxLoadTenths = GetChampionMaximumLoadTenths(hero);
    int maxLoadKilograms = maxLoadTenths / 10;
    Color32 loadInk = loadTenths > maxLoadTenths
        ? new Color32(255, 0, 0, 255)
        : loadTenths * 8 > maxLoadTenths * 5
            ? new Color32(255, 255, 0, 255)
            : new Color32(182, 182, 182, 255);

    string loadText =
        $"{loadTenths / 10,3}.{loadTenths % 10}/{maxLoadKilograms,3} KG";

    // CharacterSheet_224x136.png is intentionally transparent. Therefore the
    // complete status block is runtime UI and must be painted here rather than
    // expected to exist in the PNG. Clear the full text band first so stale
    // pixels from a previously selected champion can never survive.
    Color32 panel = new Color32(73, 73, 73, 255);
    FillChampionSheetRect(pixels, 0, 143, 224, 23, panel);

    Dictionary<char, Color32[]> statusGlyphs = BuildChampionSheetStatusGlyphs();
    DrawChampionSheetText(pixels, statusGlyphs, 4, 145, "HEALTH");
    DrawChampionSheetText(pixels, statusGlyphs, 4, 153, "STAMINA");
    DrawChampionSheetText(pixels, statusGlyphs, 4, 161, "MANA");
    DrawChampionSheetTextWithInk(pixels, statusGlyphs, 104, 161, "LOAD", loadInk);

    DrawChampionStatNumbers(pixels, statusGlyphs, 55, 145, health, health);
    DrawChampionStatNumbers(pixels, statusGlyphs, 55, 153, stamina, hero.Resources.Stamina / 10);
    DrawChampionStatNumbers(pixels, statusGlyphs, 55, 161, mana, mana);
    DrawChampionSheetTextWithInk(pixels, statusGlyphs, 148, 161, loadText, loadInk);
  }

  private bool TryBeginPreviewScrollReading(float x, float y)
  {
    if (!championSheetVisible || reincarnationNaming || !previewFloorPickupCompleted
        || previewHeldFloorItem?.type != "Scroll" || x < 12f || x >= 28f || y < 46f || y >= 62f)
      return false;

    previewReadingScrollText = DungeonOriginalItemLoader.ReadScrollText(previewHeldFloorItemId);
    if (!string.IsNullOrEmpty(previewReadingScrollText))
    {
      LearnPreviewSpellsFromScroll(previewReadingScrollText);
      championEyePressed = true;
      championEyeMoved = true;
      championEyeMiddle = false;
      championMouthPressed = false;
      PresentEditModePreviewToGameView();
      Repaint();
    }
    return true;
  }

  private void PaintPreviewReadingScroll(Color32[] pixels)
  {
    Texture2D panel = AssetDatabase.LoadAssetAtPath<Texture2D>(
        "Assets/Art/Interface/Font/Scroll_reading_panel_144x73.png");
    if (panel == null || !panel.isReadable || panel.width != 144 || panel.height != 73)
      return;
    Color32[] art = panel.GetPixels32();
    for (int y = 0; y < panel.height; y++)
      for (int x = 0; x < panel.width; x++)
      {
        Color32 pixel = art[(panel.height - 1 - y) * panel.width + x];
        if (pixel.r != 255 || pixel.g != 0 || pixel.b != 0)
          SetChampionSheetPixel(pixels, 80 + x, 85 + y, pixel);
      }
    var glyphs = BuildChampionSheetStatusGlyphs();
    Color32 ink = DungeonViewportLightPalettes[0][0];
    int rowY = 91;
    foreach (string line in previewReadingScrollText.Split('\n'))
    {
      DrawChampionSheetTextWithInk(pixels, glyphs, 114, rowY,
          line.Trim(), ink, preserveBackground: true);
      rowY += 7;
      if (rowY > 152) break;
    }
  }

  private void PaintChampionEyeStatsPanel(Color32[] pixels)
  {
    if (pixels == null || pixels.Length != PreviewWidth * PreviewHeight)
      return;

    HeroDefinition hero = GetPreviewChampionDefinition(championSheetName);
    if (hero == null || hero.Attributes == null)
      return;

    // Same 116x73 screen rectangle as the Resurrect/Reincarnate panel.
    // Coordinates are screen-top based, matching the original 320x200 view.
    const int panelX = 103;
    const int panelY = 85;
    const int panelWidth = 116;
    const int panelHeight = 73;

    Color32 panel = new Color32(73, 73, 73, 255);
    Color32 border = new Color32(109, 109, 109, 255);
    FillChampionSheetRect(pixels, panelX, panelY, panelWidth, panelHeight, panel);
    FillChampionSheetRect(pixels, panelX, panelY, panelWidth, 1, border);
    FillChampionSheetRect(pixels, panelX, panelY + panelHeight - 1, panelWidth, 1, border);
    FillChampionSheetRect(pixels, panelX, panelY, 1, panelHeight, border);
    FillChampionSheetRect(pixels, panelX + panelWidth - 1, panelY, 1, panelHeight, border);

    Dictionary<char, Color32[]> glyphs = BuildChampionSheetStatusGlyphs();

    // The original eye panel prints the champion's non-zero class ranks first.
    // The four stored hidden-skill levels contribute starting experience;
    // visible class ranks are derived from their total, as in DOS DM.
    // Match the original 7-pixel line spacing; the final attribute stays
    // inside the panel so LOAD remains unobstructed below its border.
    int rankY = 87;
    int ranksDrawn = 0;
    ranksDrawn += DrawChampionRankLine(pixels, glyphs, hero.Skills != null ? hero.Skills.Fighter : null, "FIGHTER", rankY + ranksDrawn * 7);
    ranksDrawn += DrawChampionRankLine(pixels, glyphs, hero.Skills != null ? hero.Skills.Ninja : null,
        "NINJA", rankY + ranksDrawn * 7, EditorPrefs.GetInt(ChampionThrowingExperienceKey(hero.Name), 0));
    ranksDrawn += DrawChampionRankLine(pixels, glyphs, hero.Skills != null ? hero.Skills.Priest : null, "PRIEST", rankY + ranksDrawn * 7);
    ranksDrawn += DrawChampionRankLine(pixels, glyphs, hero.Skills != null ? hero.Skills.Wizard : null, "WIZARD", rankY + ranksDrawn * 7);

    // Attribute block. Current and maximum are identical for the initial
    // champion definitions; later gameplay can replace either side with live
    // values without changing the layout.
    const int labelX = 105;
    const int valueX = 171;
    int statY = ranksDrawn <= 2 ? 110 : 110 + (ranksDrawn - 2) * 3;
    DrawChampionAttributeLine(pixels, glyphs, "STRENGTH", hero.Attributes.Strength, hero.Attributes.Strength, labelX, valueX, statY + 0);
    DrawChampionAttributeLine(pixels, glyphs, "DEXTERITY", hero.Attributes.Dexterity, hero.Attributes.Dexterity, labelX, valueX, statY + 7);
    DrawChampionAttributeLine(pixels, glyphs, "WISDOM", hero.Attributes.Wisdom, hero.Attributes.Wisdom, labelX, valueX, statY + 14);
    DrawChampionAttributeLine(pixels, glyphs, "VITALITY", hero.Attributes.Vitality, hero.Attributes.Vitality, labelX, valueX, statY + 21);
    DrawChampionAttributeLine(pixels, glyphs, "ANTI-MAGIC", hero.Attributes.AntiMagic, hero.Attributes.AntiMagic, labelX, valueX, statY + 28);
    DrawChampionAttributeLine(pixels, glyphs, "ANTI-FIRE", hero.Attributes.AntiFire, hero.Attributes.AntiFire, labelX, valueX, statY + 35);
  }

  private int DrawChampionRankLine(
      Color32[] pixels,
      Dictionary<char, Color32[]> glyphs,
      int[] levels,
      string className,
      int screenTop,
      int earnedExperience = 0)
  {
    int level = GetChampionSkillRank(levels, earnedExperience);
    if (level <= 0)
      return 0;

    string rankText = GetChampionRankName(level) + " " + className;
    DrawChampionSheetText(pixels, glyphs, 105, screenTop, rankText);
    return 1;
  }

  private static int GetChampionSkillRank(int[] levels, int earnedExperience)
  {
    // Original DOS Dungeon Master: the four stored values are hidden skill
    // levels, not the visible class rank. Convert each to starting experience
    // (0 -> 0 XP; n >= 1 -> 250 * 2^(n-1)), then sum all four.
    // Visible class ranks start at 500 XP and double at each rank.
    long experience = earnedExperience;
    if (levels != null)
    {
      for (int i = 0; i < levels.Length; i++)
      {
        int hiddenLevel = levels[i];
        if (hiddenLevel > 0)
          experience += 250L << (System.Math.Min(hiddenLevel, 15) - 1);
      }
    }

    int level = 0;
    for (long threshold = 500; experience >= threshold && level < 15; threshold *= 2)
      level++;

    return level;
  }

  private static string ChampionThrowingExperienceKey(string name)
  {
    return "ViewportLayoutEditor.ThrowingExperience." + NormalizeChampionAssetKey(name);
  }

  private void AwardPartyLeaderThrowingExperience(ThrownItemSoundCategory itemCategory)
  {
    HeroDefinition leader = GetResurrectedPartyChampion(partyLeaderIndex);
    if (leader == null) return;

    string key = ChampionThrowingExperienceKey(leader.Name);
    int previousExperience = EditorPrefs.GetInt(key, 0);
    int experienceAward = itemCategory == ThrownItemSoundCategory.Weapon ? 12 : 8;
    int earnedExperience = previousExperience + experienceAward;
    EditorPrefs.SetInt(key, earnedExperience);
    int[] ninja = leader.Skills?.Ninja;
    if (GetChampionSkillRank(ninja, earnedExperience) > GetChampionSkillRank(ninja, previousExperience))
      ShowDosMessageAreaLine(GetPreviewChampionDisplayName(leader.Name).ToUpperInvariant() + " JUST GAINED A NINJA LEVEL",
          GetDosChampionColor(partyLeaderIndex));
  }

  private static string GetChampionRankName(int level)
  {
    switch (level)
    {
      case 1: return "NEOPHYTE";
      case 2: return "NOVICE";
      case 3: return "APPRENTICE";
      case 4: return "JOURNEYMAN";
      case 5: return "CRAFTSMAN";
      case 6: return "ARTISAN";
      case 7: return "ADEPT";
      case 8: return "EXPERT";
      case 9: return "LO MASTER";
      case 10: return "UM MASTER";
      case 11: return "ON MASTER";
      case 12: return "EE MASTER";
      case 13: return "PAL MASTER";
      case 14: return "MON MASTER";
      default: return "ARCHMASTER";
    }
  }

  private void DrawChampionAttributeLine(
      Color32[] pixels,
      Dictionary<char, Color32[]> glyphs,
      string label,
      int current,
      int maximum,
      int labelX,
      int valueX,
      int screenTop)
  {
    DrawChampionSheetText(pixels, glyphs, labelX, screenTop, label);
    DrawChampionStatNumbers(pixels, glyphs, valueX, screenTop, current, maximum);
  }

  private void DrawChampionStatNumbers(
      Color32[] pixels,
      Dictionary<char, Color32[]> glyphs,
      int x,
      int y,
      int current,
      int maximum)
  {
    DrawChampionSheetText(pixels, glyphs, x, y, $"{current,3}/{maximum,3}");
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

  private void PaintChampionSheetPortrait(Color32[] pixels, HeroDefinition hero, int partySlotLeft = 0)
  {
    if (hero == null)
    {
      Debug.LogError(
          "[ViewportLayoutEditor] ERROR: Cannot render Champion portrait: hero definition is null.");
      PaintCharacterSheetError(pixels, "ERROR CHAMPION PORTRAIT");
      return;
    }

    string portraitName = hero.Name;
    Texture2D portrait = GetReadableChampionPortrait(portraitName);
    if (portrait == null)
    {
      PaintCharacterSheetError(pixels, "ERROR CHAMPION PORTRAIT");
      return;
    }

    Color32[] source = portrait.GetPixels32();
    if (source == null || source.Length != ChampionSheetPortraitWidth * ChampionSheetPortraitHeight)
    {
      Debug.LogError(
          "[ViewportLayoutEditor] ERROR: Champion portrait pixel data is invalid for "
          + portraitName + ".");
      PaintCharacterSheetError(pixels, "ERROR CHAMPION PORTRAIT");
      return;
    }

    // Render the Champion's own fixed 32x29 image from Assets/Art/Champions.
    // Transparent portrait pixels must render as RGB(109,109,109).
    // Party slot 1 is screen X=7, Y=0.
    Color32 transparentBackground = new Color32(109, 109, 109, 255);
    for (int row = 0; row < ChampionSheetPortraitHeight; row++)
    {
      int sourceRow = ChampionSheetPortraitHeight - 1 - row;
      for (int column = 0; column < ChampionSheetPortraitWidth; column++)
      {
        Color32 color = source[sourceRow * ChampionSheetPortraitWidth + column];
        if (color.a == 0)
          color = transparentBackground;

        SetChampionSheetPixel(
            pixels,
            partySlotLeft + ChampionSheetPortraitX + column,
            ChampionSheetPortraitScreenTop + row,
            color);
      }
    }
  }

  private Texture2D GetReadableChampionPortrait(string championName)
  {
    string wantedKey = NormalizeChampionAssetKey(championName);
    if (string.IsNullOrEmpty(wantedKey))
    {
      Debug.LogError(
          "[ViewportLayoutEditor] ERROR: Champion portrait name is empty.");
      return null;
    }

    if (cachedReadableChampionPortraits.TryGetValue(
            wantedKey,
            out Texture2D cached)
        && cached != null)
    {
      return cached;
    }

    string folder = Path.Combine(
        Path.GetDirectoryName(Application.dataPath) ?? string.Empty,
        ChampionArtFolder);
    if (!Directory.Exists(folder))
    {
      Debug.LogError(
          "[ViewportLayoutEditor] ERROR: Champion art folder not found: "
          + ChampionArtFolder);
      return null;
    }

    // Champion portrait assets are the hero's own 32x29 PNGs in
    // Assets/Art/Champions. Accept only the hero key itself or the explicit
    // _32x29 suffix; do not fall back to another image or folder match.
    string wantedSizedKey = wantedKey + "32X29";
    string[] files = Directory.GetFiles(folder, "*.png", SearchOption.TopDirectoryOnly);
    string match = null;
    for (int i = 0; i < files.Length; i++)
    {
      string fileKey = NormalizeChampionAssetKey(
          Path.GetFileNameWithoutExtension(files[i]));
      if (fileKey.IndexOf("MIRROR", System.StringComparison.Ordinal) >= 0)
        continue;

      if (string.Equals(fileKey, wantedKey, System.StringComparison.Ordinal)
          || string.Equals(fileKey, wantedSizedKey, System.StringComparison.Ordinal))
      {
        if (match != null)
        {
          Debug.LogError(
              "[ViewportLayoutEditor] ERROR: More than one Champion portrait matches "
              + championName + " in " + ChampionArtFolder + ".");
          return null;
        }
        match = files[i];
      }
    }

    if (match == null)
    {
      LogMissingArtworkCyan(
          "[ViewportLayoutEditor] ERROR: No 32x29 Champion portrait asset found for "
          + championName + " in " + ChampionArtFolder + ".");
      return null;
    }

    byte[] pngBytes;
    try
    {
      pngBytes = File.ReadAllBytes(match);
    }
    catch (System.Exception exception)
    {
      Debug.LogError(
          "[ViewportLayoutEditor] ERROR: Failed reading Champion portrait "
          + match + ": " + exception.Message);
      return null;
    }

    Texture2D readableCopy = new Texture2D(2, 2, TextureFormat.RGBA32, false);
    readableCopy.name = "ChampionPortrait_32x29_ReadablePreview";
    readableCopy.filterMode = FilterMode.Point;
    readableCopy.wrapMode = TextureWrapMode.Clamp;
    readableCopy.hideFlags = HideFlags.HideAndDontSave;
    if (!readableCopy.LoadImage(pngBytes, false))
    {
      Debug.LogError(
          "[ViewportLayoutEditor] ERROR: Failed decoding Champion portrait PNG: "
          + match);
      DestroyImmediate(readableCopy);
      return null;
    }

    if (readableCopy.width != ChampionSheetPortraitWidth
        || readableCopy.height != ChampionSheetPortraitHeight)
    {
      LogMissingArtworkCyan(
          "[ViewportLayoutEditor] ERROR: Champion portrait must be exactly 32x29: "
          + match + " is " + readableCopy.width + "x" + readableCopy.height + ".");
      DestroyImmediate(readableCopy);
      return null;
    }

    cachedReadableChampionPortraits[wantedKey] = readableCopy;
    return readableCopy;
  }

  // HeroStartingItem existed in two project generations: one stores the
  // champion item label in `ItemName`, the other in `ObjectType`.  The editor
  // must accept both so the Hall of Champions data remains authoritative
  // regardless of which HeroDefinition version is currently compiled.
  private static string GetChampionStartingItemName(HeroStartingItem item)
  {
    if (item == null)
      return string.Empty;

    System.Type type = item.GetType();
    const System.Reflection.BindingFlags flags =
        System.Reflection.BindingFlags.Instance
        | System.Reflection.BindingFlags.Public
        | System.Reflection.BindingFlags.NonPublic;

    string[] memberNames = { "ItemName", "ObjectType" };
    for (int i = 0; i < memberNames.Length; i++)
    {
      System.Reflection.FieldInfo field = type.GetField(memberNames[i], flags);
      if (field != null && field.FieldType == typeof(string))
      {
        string value = field.GetValue(item) as string;
        if (!string.IsNullOrWhiteSpace(value))
          return CanonicalChampionStartingItemName(value);
      }

      System.Reflection.PropertyInfo property =
          type.GetProperty(memberNames[i], flags);
      if (property != null
          && property.PropertyType == typeof(string)
          && property.GetIndexParameters().Length == 0)
      {
        string value = property.GetValue(item, null) as string;
        if (!string.IsNullOrWhiteSpace(value))
          return CanonicalChampionStartingItemName(value);
      }
    }

    return string.Empty;
  }

  // Use one item identity for inventory, Eye inspection and dungeon floor.
  // Existing HeroDatabase data can still contain the historical "Empty Flask".
  private static string CanonicalChampionStartingItemName(string name)
  {
    string key = NormalizeChampionAssetKey(name);
    if (key == "EMPTYFLASK" || key == "EMPTYPOTIONFLASK"
        || key == "EMPTYPOTION" || key == "POTIONEMPTY")
      return "Potion Empty";
    return name.Trim();
  }

  private bool DrawChampionSheetItemIcon(
      Color32[] pixels,
      int localX,
      int localY,
      string objectType,
      bool suppressSpriteErrors = false)
  {
    // STRICT starting-item rendering: there is exactly one source of artwork --
    // the real inventory PNG for the canonical item. Do not draw a hardcoded
    // mask, generated approximation, or any other fallback. A missing or
    // invalid asset is an error and must be visible in the Unity Console.
    string spriteKey = ResolveChampionInventorySpriteKey(objectType);
    if (string.IsNullOrEmpty(spriteKey))
    {
      if (!suppressSpriteErrors)
        LogMissingArtworkCyan(
          "[ViewportLayoutEditor] ERROR: Starting item '" + objectType
          + "' has no canonical inventory sprite key.");
      return false;
    }

    return TryDrawChampionSheetInventoryItemTexture(
        pixels, localX, localY, spriteKey, suppressSpriteErrors);
  }

  private bool TryDrawChampionSheetInventoryItemTexture(
      Color32[] pixels,
      int slotX,
      int slotY,
      string objectType,
      bool suppressSpriteErrors = false)
  {
    Texture2D texture = GetChampionInventoryItemTexture(objectType, suppressSpriteErrors);
    if (texture == null || !texture.isReadable)
      return false;

    // Strict 16x16 inventory art only. Never allow 18x18 textures to
    // overpaint slot borders or independently center icons.
    if (texture.width != ChampionSheetItemSize
        || texture.height != ChampionSheetItemSize)
    {
      LogMissingArtworkCyan("[ViewportLayoutEditor] ERROR: Inventory sprite '"
          + objectType + "' is " + texture.width + "x" + texture.height
          + "; exactly 16x16 is required. No fallback.");
      return false;
    }

    Rect itemRect = GetChampionSheetItemScreenRect(slotX, slotY);
    int drawX = (int)itemRect.x;
    int screenTop = (int)itemRect.y;

    Color32[] source = texture.GetPixels32();

    for (int row = 0; row < texture.height; row++)
    {
      int sourceRow = texture.height - 1 - row;
      for (int column = 0; column < texture.width; column++)
      {
        Color32 color = source[sourceRow * texture.width + column];
        if (color.a == 0)
          continue;

        SetChampionSheetPixel(
            pixels,
            drawX + column,
            screenTop + row,
            color);
      }
    }

    return true;
  }

  private static string ResolveChampionInventorySpriteKey(string objectType)
  {
    if (string.IsNullOrEmpty(objectType))
      return string.Empty;

    // HeroDatabase starting-item names are gameplay-friendly labels, while the
    // canonical item database / inventory art uses a few different names.
    // Resolve those aliases before looking for the real inventory PNG.
    string key = NormalizeChampionAssetKey(objectType);
    switch (key)
    {
      case "ROBE":
      case "ROBEBODY":
        // Explicit canonical artwork for ELIJA's torso robe.
        return "Robe Body";
      case "ROBELEGS":
        return "Robe (Legs)";
      // Hero data names the torso item "Ghi"; its explicit 16x16 artwork
      // is stored as Assets/Art/Armor/Ghi_Body_16x16.png.
      case "GHI":
        return "Ghi Body";
      // Explicit inventory identity for BORIS's leather boots.
      case "LEATHERBOOTS":
        return "Leather Boots";
      case "BLUEMAGICALBOX":
      case "MAGICALBOXBLUE":
        return "Magical Box (Blue)";
      case "BERSERKERHELM":
        return "Bezerker Helm";
      case "EMPTYPOTIONFLASK":
      case "EMPTYPOTION":
      case "EMPTYFLASK":
      case "POTIONEMPTY":
        // Canonical 16x16 inventory sprite: Potion_Empty_16x16.png.
        return "Potion Empty";
      case "WATERFLASK":
        return "Water Flask";
      case "WATERSKIN":
        // Exact inventory sprite identity: Waterskin_full_16x16.png.
        // Ground F1 artwork remains separately registered.
        return "Waterskin Full";
      case "TORCH":
        // A champion's starting torch is initialized with full fuel (15).
        // Show the bright inventory graphic rather than the unlit graphic.
        // This selects artwork only; it never modifies the physical torch's fuel.
        // Strict lookup reports a Console error if Torch_Lit_16x16.png is missing.
        return "Torch (Lit)";
      default:
        return objectType;
    }
  }

  private static void LogChampionInventorySpriteError(bool suppress, string message)
  {
    if (!suppress)
      Debug.LogError(message);
  }

  private Texture2D GetChampionInventoryItemTexture(
      string objectType, bool suppressSpriteErrors = false)
  {
    string spriteKey = ResolveChampionInventorySpriteKey(objectType);
    string wantedKey = NormalizeChampionAssetKey(spriteKey);
    if (string.IsNullOrEmpty(wantedKey))
    {
      LogChampionInventorySpriteError(suppressSpriteErrors, 
          "[ViewportLayoutEditor] ERROR: Empty inventory sprite key for starting item '"
          + objectType + "'.");
      return null;
    }

    if (cachedChampionInventoryItemTextures.TryGetValue(
            wantedKey, out Texture2D cached)
        && cached != null)
    {
      return cached;
    }

    if (missingChampionInventoryItemTextureKeys.Contains(wantedKey))
      return null;

    // STRICT lookup. Valid filenames are the canonical sprite key itself or the
    // canonical key with an explicit 16x16 / 18x18 size suffix. No prefix/score
    // guessing and no alternate artwork fallback.
    string wanted16 = wantedKey == "BEZERKERHELM" ? "BEZERKERHELMET16X16" : wantedKey + "16X16";
    string wanted18 = wantedKey + "18X18";
    string[] guids = AssetDatabase.FindAssets(
        "t:Texture2D", new[] { "Assets" });
    System.Collections.Generic.List<string> matches =
        new System.Collections.Generic.List<string>();

    for (int i = 0; i < guids.Length; i++)
    {
      string path = AssetDatabase.GUIDToAssetPath(guids[i]);
      if (string.IsNullOrEmpty(path)
          || !path.EndsWith(".png", System.StringComparison.OrdinalIgnoreCase))
      {
        continue;
      }

      string fileKey = NormalizeChampionAssetKey(
          Path.GetFileNameWithoutExtension(path));
      bool exactPrimary =
          string.Equals(fileKey, wantedKey, System.StringComparison.Ordinal)
          || string.Equals(fileKey, wanted16, System.StringComparison.Ordinal)
          || string.Equals(fileKey, wanted18, System.StringComparison.Ordinal);
      if (!exactPrimary)
      {
        continue;
      }

      Texture2D imported = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
      if (imported == null)
      {
        LogChampionInventorySpriteError(suppressSpriteErrors, 
            "[ViewportLayoutEditor] ERROR: Inventory sprite asset exists but Unity could not load it: "
            + path);
        continue;
      }

      if (imported.width <= 0 || imported.height <= 0
          || imported.width != ChampionSheetItemSize
          || imported.height != ChampionSheetItemSize)
      {
        LogChampionInventorySpriteError(suppressSpriteErrors, 
            "[ViewportLayoutEditor] ERROR: Inventory sprite for '" + spriteKey
            + "' has invalid Champion-sheet size " + imported.width + "x"
            + imported.height + ": " + path);
        continue;
      }

      matches.Add(path);
    }

    if (matches.Count == 0)
    {
      missingChampionInventoryItemTextureKeys.Add(wantedKey);
      LogChampionInventorySpriteError(suppressSpriteErrors, 
          "[ViewportLayoutEditor] ERROR: Required inventory sprite not found for starting item '"
          + objectType + "' (canonical spriteKey '" + spriteKey
          + "'). Expected an exact PNG identity anywhere under Assets: "
          + spriteKey + ".png, " + spriteKey + "_16x16.png, or "
          + spriteKey + "_18x18.png.");
      return null;
    }

    if (matches.Count > 1)
    {
      missingChampionInventoryItemTextureKeys.Add(wantedKey);
      LogChampionInventorySpriteError(suppressSpriteErrors, 
          "[ViewportLayoutEditor] ERROR: Ambiguous inventory sprite for starting item '"
          + objectType + "' (canonical spriteKey '" + spriteKey
          + "'). More than one exact candidate exists: "
          + string.Join(", ", matches.ToArray()));
      return null;
    }

    string bestPath = matches[0];
    string projectRoot = Path.GetDirectoryName(Application.dataPath);
    string absolutePath = string.IsNullOrEmpty(projectRoot)
        ? bestPath
        : Path.Combine(projectRoot, bestPath);
    if (!File.Exists(absolutePath))
    {
      missingChampionInventoryItemTextureKeys.Add(wantedKey);
      LogChampionInventorySpriteError(suppressSpriteErrors, 
          "[ViewportLayoutEditor] ERROR: Inventory sprite AssetDatabase path exists but file is missing on disk: "
          + bestPath);
      return null;
    }

    byte[] pngBytes;
    try
    {
      pngBytes = File.ReadAllBytes(absolutePath);
    }
    catch (System.Exception exception)
    {
      missingChampionInventoryItemTextureKeys.Add(wantedKey);
      LogChampionInventorySpriteError(suppressSpriteErrors, 
          "[ViewportLayoutEditor] ERROR: Failed reading inventory sprite '"
          + bestPath + "': " + exception.Message);
      return null;
    }

    Texture2D readableCopy = new Texture2D(2, 2, TextureFormat.RGBA32, false);
    readableCopy.name = "ChampionInventoryItem_" + wantedKey;
    readableCopy.filterMode = FilterMode.Point;
    readableCopy.wrapMode = TextureWrapMode.Clamp;
    readableCopy.hideFlags = HideFlags.HideAndDontSave;
    if (!readableCopy.LoadImage(pngBytes, false))
    {
      DestroyImmediate(readableCopy);
      missingChampionInventoryItemTextureKeys.Add(wantedKey);
      LogChampionInventorySpriteError(suppressSpriteErrors, 
          "[ViewportLayoutEditor] ERROR: Failed decoding inventory sprite PNG: "
          + bestPath);
      return null;
    }

    if (readableCopy.width != ChampionSheetItemSize
        || readableCopy.height != ChampionSheetItemSize)
    {
      int width = readableCopy.width;
      int height = readableCopy.height;
      DestroyImmediate(readableCopy);
      missingChampionInventoryItemTextureKeys.Add(wantedKey);
      LogChampionInventorySpriteError(suppressSpriteErrors, 
          "[ViewportLayoutEditor] ERROR: Decoded inventory sprite for '" + spriteKey
          + "' is invalid for a 16x16 Champion item area: " + width + "x"
          + height + " at " + bestPath);
      return null;
    }

    cachedChampionInventoryItemTextures[wantedKey] = readableCopy;
    return readableCopy;
  }

  private void DrawChampionSheetMask(
      Color32[] pixels,
      int slotX,
      int slotY,
      string[] rows)
  {
    int screenTop = ChampionSheetInventoryScreenTop + slotY;
    for (int row = 0; row < rows.Length; row++)
    {
      string line = rows[row];
      for (int column = 0; column < line.Length; column++)
      {
        if (!TryGetChampionSheetMaskColor(line[column], out Color32 color))
          continue;
        SetChampionSheetPixel(
            pixels,
            slotX + column,
            screenTop + row,
            color);
      }
    }
  }

  private static bool TryGetChampionSheetMaskColor(
      char token,
      out Color32 color)
  {
    switch (token)
    {
      case 'W':
        color = new Color32(255, 255, 255, 255);
        return true;
      case 'w':
        color = new Color32(182, 182, 182, 255);
        return true;
      case 'g':
        color = new Color32(146, 146, 146, 255);
        return true;
      case 'G':
        color = new Color32(0, 219, 0, 255);
        return true;
      case 'R':
        color = new Color32(255, 0, 0, 255);
        return true;
      case 'K':
        color = new Color32(0, 0, 0, 255);
        return true;
      case 'b':
        color = new Color32(146, 73, 0, 255);
        return true;
      case 'd':
        color = new Color32(73, 73, 73, 255);
        return true;
      case 'm':
        color = new Color32(109, 109, 109, 255);
        return true;
      case 'q':
        color = new Color32(109, 36, 0, 255);
        return true;
      case 'O':
        color = new Color32(255, 182, 0, 255);
        return true;
      case 'Y':
        color = new Color32(255, 255, 0, 255);
        return true;
      case 'B':
        color = new Color32(0, 0, 255, 255);
        return true;
      case 'C':
        color = new Color32(0, 219, 219, 255);
        return true;
      case 'p':
        color = new Color32(219, 146, 109, 255);
        return true;
      default:
        color = default;
        return false;
    }
  }

  private void CaptureChampionSheetGlyph(
      Color32[] pixels,
      Dictionary<char, Color32[]> glyphs,
      char character,
      int screenX,
      int screenTop)
  {
    Color32[] glyph = new Color32[
        ChampionSheetGlyphWidth * ChampionSheetGlyphHeight];
    for (int row = 0; row < ChampionSheetGlyphHeight; row++)
    {
      for (int column = 0; column < ChampionSheetGlyphWidth; column++)
      {
        glyph[row * ChampionSheetGlyphWidth + column] =
            GetChampionSheetPixel(pixels, screenX + column, screenTop + row);
      }
    }

    glyphs[character] = glyph;
  }

  private static bool ChampionSheetTextHasGlyphs(
      Dictionary<char, Color32[]> glyphs,
      string text)
  {
    for (int i = 0; i < text.Length; i++)
    {
      char character = text[i];
      if (character == ' ')
        continue;
      if (!glyphs.ContainsKey(character))
        return false;
    }

    return true;
  }

  private void DrawChampionSheetText(
      Color32[] pixels,
      Dictionary<char, Color32[]> glyphs,
      int screenX,
      int screenTop,
      string text)
  {
    int cursor = screenX;
    for (int i = 0; i < text.Length; i++)
    {
      char character = char.ToUpperInvariant(text[i]);
      if (character != ' ' && !glyphs.ContainsKey(character))
      {
        if (ChampionSheetUnknownGlyphErrors.Add(character))
          Debug.LogError("[ViewportLayoutEditor] ERROR: Unsupported Champion Sheet font character '"
              + character + "' (U+" + ((int)character).ToString("X4") + ") in text: " + text);
      }
      if (character != ' '
          && glyphs.TryGetValue(character, out Color32[] glyph))
      {
        for (int row = 0; row < ChampionSheetGlyphHeight; row++)
        {
          for (int column = 0; column < ChampionSheetGlyphWidth; column++)
          {
            SetChampionSheetPixel(
                pixels,
                cursor + column,
                screenTop + row,
                glyph[row * ChampionSheetGlyphWidth + column]);
          }
        }
      }

      cursor += ChampionSheetGlyphAdvance;
    }
  }

  // Same 5x5 glyph shapes, with an alternate foreground ink for item effects.
  private void DrawChampionSheetTextWithInk(
      Color32[] pixels,
      Dictionary<char, Color32[]> glyphs,
      int screenX,
      int screenTop,
      string text,
      Color32 ink,
      bool preserveBackground = false)
  {
    int cursor = screenX;
    for (int i = 0; i < text.Length; i++)
    {
      char character = char.ToUpperInvariant(text[i]);
      if (character != ' ' && !glyphs.ContainsKey(character))
      {
        if (ChampionSheetUnknownGlyphErrors.Add(character))
          Debug.LogError("[ViewportLayoutEditor] ERROR: Unsupported Champion Sheet font character '"
              + character + "' in text: " + text);
      }
      if (character != ' ' && glyphs.TryGetValue(character, out Color32[] glyph))
      {
        for (int row = 0; row < ChampionSheetGlyphHeight; row++)
          for (int column = 0; column < ChampionSheetGlyphWidth; column++)
          {
            Color32 source = glyph[row * ChampionSheetGlyphWidth + column];
            bool isGlyphInk = source.r == 182 && source.g == 182 && source.b == 182;
            if (!isGlyphInk && preserveBackground) continue;
            SetChampionSheetPixel(pixels, cursor + column, screenTop + row,
                isGlyphInk ? ink : source);
          }
      }
      cursor += ChampionSheetGlyphAdvance;
    }
  }

  private void FillChampionSheetRect(
      Color32[] pixels,
      int screenX,
      int screenTop,
      int width,
      int height,
      Color32 color)
  {
    for (int row = 0; row < height; row++)
    {
      for (int column = 0; column < width; column++)
        SetChampionSheetPixel(pixels, screenX + column, screenTop + row, color);
    }
  }

  private Color32 GetChampionSheetPixel(
      Color32[] pixels,
      int screenX,
      int screenY)
  {
    int index = ChampionSheetPixelIndex(screenX, screenY);
    if (index < 0)
      return new Color32(0, 0, 0, 255);
    return pixels[index];
  }

  private void SetChampionSheetPixel(
      Color32[] pixels,
      int screenX,
      int screenY,
      Color32 color)
  {
    int index = ChampionSheetPixelIndex(screenX, screenY);
    if (index >= 0)
      pixels[index] = color;
  }

  private int ChampionSheetPixelIndex(int screenX, int screenY)
  {
    if (screenX < 0 || screenX >= PreviewWidth
        || screenY < 0 || screenY >= PreviewHeight)
    {
      return -1;
    }

    int framebufferY = PreviewHeight - 1 - screenY;
    return framebufferY * PreviewWidth + screenX;
  }


  private Texture2D GetChampionsBackgroundTexture()
  {
    if (cachedChampionsBackgroundTexture != null
        && cachedChampionsBackgroundTexture.isReadable
        && cachedChampionsBackgroundTexture.width == 67
        && cachedChampionsBackgroundTexture.height == 29)
    {
      return cachedChampionsBackgroundTexture;
    }

    string projectRoot = Path.GetDirectoryName(Application.dataPath);
    string absolutePath = string.IsNullOrEmpty(projectRoot)
        ? ChampionsBackgroundAssetPath
        : Path.Combine(projectRoot, ChampionsBackgroundAssetPath);
    if (!File.Exists(absolutePath))
      return null;

    byte[] pngBytes = File.ReadAllBytes(absolutePath);
    Texture2D readableCopy = new Texture2D(2, 2, TextureFormat.RGBA32, false);
    readableCopy.name = "Champions_Background_67x29_ReadablePreview";
    readableCopy.filterMode = FilterMode.Point;
    readableCopy.wrapMode = TextureWrapMode.Clamp;
    readableCopy.hideFlags = HideFlags.HideAndDontSave;
    if (!readableCopy.LoadImage(pngBytes, false)
        || readableCopy.width != 67
        || readableCopy.height != 29)
    {
      DestroyImmediate(readableCopy);
      return null;
    }

    cachedChampionsBackgroundTexture = readableCopy;
    return cachedChampionsBackgroundTexture;
  }

  private Texture2D GetCharacterSheetTexture()
  {
    if (cachedCharacterSheetTexture != null
        && cachedCharacterSheetTexture.isReadable
        && cachedCharacterSheetTexture.width == DungeonViewportWidth
        && cachedCharacterSheetTexture.height == DungeonViewportHeight)
    {
      return cachedCharacterSheetTexture;
    }

    string projectRoot = Path.GetDirectoryName(Application.dataPath);
    string absolutePath = string.IsNullOrEmpty(projectRoot)
        ? CharacterSheetAssetPath
        : Path.Combine(projectRoot, CharacterSheetAssetPath);
    if (!File.Exists(absolutePath))
    {
      LogMissingArtworkCyan(
          "Character Sheet ERROR: required asset not found at exact path: "
          + absolutePath);
      return null;
    }

    byte[] pngBytes = File.ReadAllBytes(absolutePath);
    Texture2D readableCopy = new Texture2D(2, 2, TextureFormat.RGBA32, false);
    readableCopy.name = "CharacterSheet_224x136_ReadablePreview";
    readableCopy.filterMode = FilterMode.Point;
    readableCopy.wrapMode = TextureWrapMode.Clamp;
    readableCopy.hideFlags = HideFlags.HideAndDontSave;
    if (!readableCopy.LoadImage(pngBytes, false))
    {
      Debug.LogError(
          "Character Sheet ERROR: failed to decode PNG at exact path: "
          + absolutePath);
      DestroyImmediate(readableCopy);
      return null;
    }

    if (readableCopy.width != DungeonViewportWidth
        || readableCopy.height != DungeonViewportHeight)
    {
      LogMissingArtworkCyan(
          "Character Sheet ERROR: CharacterSheet_224x136.png must be exactly "
          + DungeonViewportWidth + "x" + DungeonViewportHeight
          + " but is " + readableCopy.width + "x" + readableCopy.height
          + ". Path: " + absolutePath);
      DestroyImmediate(readableCopy);
      return null;
    }

    cachedCharacterSheetTexture = readableCopy;
    return cachedCharacterSheetTexture;
  }

  private Texture2D GetChampionEyeMovedTexture()
  {
    if (cachedChampionEyeMovedTexture != null
        && cachedChampionEyeMovedTexture.isReadable
        && cachedChampionEyeMovedTexture.width == 16
        && cachedChampionEyeMovedTexture.height == 16)
    {
      return cachedChampionEyeMovedTexture;
    }

    string[] matches = Directory.GetFiles(
        Application.dataPath,
        ChampionEyeMovedAssetFileName,
        SearchOption.AllDirectories);
    if (matches == null || matches.Length == 0)
    {
      LogMissingArtworkCyan(
          "Champion Sheet ERROR: required asset not found under Assets: "
          + ChampionEyeMovedAssetFileName);
      return null;
    }

    string absolutePath = matches[0];
    byte[] pngBytes = File.ReadAllBytes(absolutePath);
    Texture2D readableCopy = new Texture2D(2, 2, TextureFormat.RGBA32, false);
    readableCopy.name = "Eye_moved_16x16_ReadablePreview";
    readableCopy.filterMode = FilterMode.Point;
    readableCopy.wrapMode = TextureWrapMode.Clamp;
    readableCopy.hideFlags = HideFlags.HideAndDontSave;
    if (!readableCopy.LoadImage(pngBytes, false)
        || readableCopy.width != 16
        || readableCopy.height != 16)
    {
      LogMissingArtworkCyan(
          "Champion Sheet ERROR: " + ChampionEyeMovedAssetFileName
          + " must be exactly 16x16. Path: " + absolutePath);
      DestroyImmediate(readableCopy);
      return null;
    }

    cachedChampionEyeMovedTexture = readableCopy;
    return cachedChampionEyeMovedTexture;
  }

  private Texture2D GetChampionEyeMiddleTexture()
  {
    if (cachedChampionEyeMiddleTexture != null
        && cachedChampionEyeMiddleTexture.isReadable
        && cachedChampionEyeMiddleTexture.width == 16
        && cachedChampionEyeMiddleTexture.height == 16)
    {
      return cachedChampionEyeMiddleTexture;
    }

    string[] matches = Directory.GetFiles(
        Application.dataPath,
        ChampionEyeMiddleAssetFileName,
        SearchOption.AllDirectories);
    if (matches == null || matches.Length == 0)
    {
      LogMissingArtworkCyan(
          "Champion Sheet ERROR: required asset not found under Assets: "
          + ChampionEyeMiddleAssetFileName);
      return null;
    }

    string absolutePath = matches[0];
    byte[] pngBytes = File.ReadAllBytes(absolutePath);
    Texture2D readableCopy = new Texture2D(2, 2, TextureFormat.RGBA32, false);
    readableCopy.name = "Eye_middle_16x16_ReadablePreview";
    readableCopy.filterMode = FilterMode.Point;
    readableCopy.wrapMode = TextureWrapMode.Clamp;
    readableCopy.hideFlags = HideFlags.HideAndDontSave;
    if (!readableCopy.LoadImage(pngBytes, false)
        || readableCopy.width != 16
        || readableCopy.height != 16)
    {
      LogMissingArtworkCyan(
          "Champion Sheet ERROR: " + ChampionEyeMiddleAssetFileName
          + " must be exactly 16x16. Path: " + absolutePath);
      DestroyImmediate(readableCopy);
      return null;
    }

    cachedChampionEyeMiddleTexture = readableCopy;
    return cachedChampionEyeMiddleTexture;
  }

  private void PaintChampionMovedEyeOverlay(Color32[] pixels)
  {
    if (!championEyeMoved
        || pixels == null
        || pixels.Length != PreviewWidth * PreviewHeight)
    {
      return;
    }

    Texture2D texture = GetChampionEyeMovedTexture();
    if (texture == null)
      return;

    const int screenLeft = 12;
    const int screenTop = 46;
    const int width = 16;
    const int height = 16;
    Color32[] source = texture.GetPixels32();

    for (int sourceY = 0; sourceY < height; sourceY++)
    {
      int screenY = screenTop + (height - 1 - sourceY);
      if (screenY < 0 || screenY >= PreviewHeight)
        continue;

      int destinationY = PreviewHeight - 1 - screenY;
      int sourceRow = sourceY * width;
      int destinationRow = destinationY * PreviewWidth;

      for (int sourceX = 0; sourceX < width; sourceX++)
      {
        int screenX = screenLeft + sourceX;
        if (screenX < 0 || screenX >= PreviewWidth)
          continue;

        Color32 sourcePixel = source[sourceRow + sourceX];
        if (sourcePixel.a == 0)
          continue;

        // Strict 1:1 pixel copy. No scaling, resampling, reconstruction,
        // recolouring, or interpolation.
        pixels[destinationRow + screenX] = sourcePixel;
      }
    }
  }

  private void PaintChampionMiddleEyeOverlay(Color32[] pixels)
  {
    if (!championEyeMiddle
        || pixels == null
        || pixels.Length != PreviewWidth * PreviewHeight)
    {
      return;
    }

    Texture2D texture = GetChampionEyeMiddleTexture();
    if (texture == null)
      return;

    const int screenLeft = 12;
    const int screenTop = 46;
    const int width = 16;
    const int height = 16;
    Color32[] source = texture.GetPixels32();

    for (int sourceY = 0; sourceY < height; sourceY++)
    {
      int screenY = screenTop + (height - 1 - sourceY);
      if (screenY < 0 || screenY >= PreviewHeight)
        continue;

      int destinationY = PreviewHeight - 1 - screenY;
      int sourceRow = sourceY * width;
      int destinationRow = destinationY * PreviewWidth;

      for (int sourceX = 0; sourceX < width; sourceX++)
      {
        int screenX = screenLeft + sourceX;
        if (screenX < 0 || screenX >= PreviewWidth)
          continue;

        Color32 sourcePixel = source[sourceRow + sourceX];
        if (sourcePixel.a == 0)
          continue;

        pixels[destinationRow + screenX] = sourcePixel;
      }
    }
  }

  private Texture2D GetChampionFoodLabelTexture()
  {
    if (cachedChampionFoodLabelTexture != null
        && cachedChampionFoodLabelTexture.isReadable
        && cachedChampionFoodLabelTexture.width == 48
        && cachedChampionFoodLabelTexture.height == 9)
    {
      return cachedChampionFoodLabelTexture;
    }

    string[] matches = Directory.GetFiles(
        Application.dataPath,
        ChampionFoodLabelAssetFileName,
        SearchOption.AllDirectories);
    if (matches == null || matches.Length == 0)
    {
      LogMissingArtworkCyan(
          "Champion Sheet ERROR: required asset not found under Assets: "
          + ChampionFoodLabelAssetFileName);
      return null;
    }

    string absolutePath = matches[0];
    byte[] pngBytes = File.ReadAllBytes(absolutePath);
    Texture2D readableCopy = new Texture2D(2, 2, TextureFormat.RGBA32, false);
    readableCopy.name = "Food_Label_48x9_ReadablePreview";
    readableCopy.filterMode = FilterMode.Point;
    readableCopy.wrapMode = TextureWrapMode.Clamp;
    readableCopy.hideFlags = HideFlags.HideAndDontSave;
    if (!readableCopy.LoadImage(pngBytes, false)
        || readableCopy.width != 48
        || readableCopy.height != 9)
    {
      LogMissingArtworkCyan(
          "Champion Sheet ERROR: " + ChampionFoodLabelAssetFileName
          + " must be exactly 48x9. Path: " + absolutePath);
      DestroyImmediate(readableCopy);
      return null;
    }

    cachedChampionFoodLabelTexture = readableCopy;
    return cachedChampionFoodLabelTexture;
  }

  private Texture2D GetChampionWaterLabelTexture()
  {
    if (cachedChampionWaterLabelTexture != null
        && cachedChampionWaterLabelTexture.isReadable
        && cachedChampionWaterLabelTexture.width == 48
        && cachedChampionWaterLabelTexture.height == 9)
    {
      return cachedChampionWaterLabelTexture;
    }

    string[] matches = Directory.GetFiles(
        Application.dataPath,
        ChampionWaterLabelAssetFileName,
        SearchOption.AllDirectories);
    if (matches == null || matches.Length == 0)
    {
      LogMissingArtworkCyan(
          "Champion Sheet ERROR: required asset not found under Assets: "
          + ChampionWaterLabelAssetFileName);
      return null;
    }

    string absolutePath = matches[0];
    byte[] pngBytes = File.ReadAllBytes(absolutePath);
    Texture2D readableCopy = new Texture2D(2, 2, TextureFormat.RGBA32, false);
    readableCopy.name = "Water_Label_48x9_ReadablePreview";
    readableCopy.filterMode = FilterMode.Point;
    readableCopy.wrapMode = TextureWrapMode.Clamp;
    readableCopy.hideFlags = HideFlags.HideAndDontSave;
    if (!readableCopy.LoadImage(pngBytes, false)
        || readableCopy.width != 48
        || readableCopy.height != 9)
    {
      LogMissingArtworkCyan(
          "Champion Sheet ERROR: " + ChampionWaterLabelAssetFileName
          + " must be exactly 48x9. Path: " + absolutePath);
      DestroyImmediate(readableCopy);
      return null;
    }

    cachedChampionWaterLabelTexture = readableCopy;
    return cachedChampionWaterLabelTexture;
  }

  // Four chewing poses from the original sprites: open, half, closed,
  // half, returning to the wide-open resting mouth.
  private void UpdateChampionEatAnimation()
  {
    if (championEatAnimationStarted < 0) return;
    double now = EditorApplication.timeSinceStartup;
    if (!championSheetVisible || now - championEatAnimationStarted >= championEatAnimationDurationSeconds)
      championEatAnimationStarted = -1;
    PresentEditModePreviewToGameView();
    Repaint();
  }

  private Texture2D GetChampionEatingFrame(int index)
  {
    if (index < 0 || index >= championEatFrames.Length) return null;
    if (championEatFrames[index] != null) return championEatFrames[index];
    string[] names = { "Mouth_closed_16x16.png", "Mouth_half_16x16.png", "Mouth_open_16x16.png" };
    string assetPath = "Assets/Art/Interface/" + names[index];
    string projectRoot = System.IO.Directory.GetParent(Application.dataPath).FullName;
    string absolutePath = System.IO.Path.Combine(projectRoot, assetPath);
    if (!System.IO.File.Exists(absolutePath))
    {
      LogMissingArtworkCyan("Champion eating animation ERROR: missing required asset " + assetPath);
      return null;
    }
    Texture2D texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
    texture.filterMode = FilterMode.Point;
    texture.wrapMode = TextureWrapMode.Clamp;
    texture.hideFlags = HideFlags.HideAndDontSave;
    if (!texture.LoadImage(System.IO.File.ReadAllBytes(absolutePath), false)
        || texture.width != 16 || texture.height != 16)
    {
      LogMissingArtworkCyan("Champion eating animation ERROR: expected 16x16 PNG: " + assetPath);
      DestroyImmediate(texture);
      return null;
    }
    championEatFrames[index] = texture;
    return texture;
  }

  // Mouth sprite calibration: X=54, Y=46 (16x16, unscaled).
  // Diagnostic slot 32 frame remains fixed at (52,45).
  private static int GetChampionMouthFrame(double elapsed, double duration)
  {
    int phase = (int)(elapsed * 4.0 / duration);
    return phase == 1 || phase == 3 ? 1 : phase == 2 ? 0 : 2;
  }

  private void PaintChampionEatingAnimation(Color32[] pixels)
  {
    if (!championSheetVisible || pixels == null
        || pixels.Length != PreviewWidth * PreviewHeight)
      return;

    const int mouthX = 56;
    const int mouthY = 46;
    const int mouthSize = 16;

    int frameIndex = 2; // Wide-open mouth is the resting frame.
    if (championEatAnimationStarted >= 0)
    {
      double elapsed = EditorApplication.timeSinceStartup - championEatAnimationStarted;
      frameIndex = GetChampionMouthFrame(elapsed, championEatAnimationDurationSeconds);
    }

    Texture2D frame = GetChampionEatingFrame(frameIndex);
    if (frame == null)
      return; // GetChampionEatingFrame logs the missing/invalid asset.

    if (frame.width != mouthSize || frame.height != mouthSize)
    {
      LogMissingArtworkCyan("Champion eating animation ERROR: frame must be exactly 16x16: "
          + frame.name);
      return;
    }

    Color32[] source = frame.GetPixels32();
    // PNG pixels are bottom-up; the screen's Y origin is top-left.
    for (int sourceY = 0; sourceY < mouthSize; sourceY++)
    {
      int screenY = mouthY + (mouthSize - 1 - sourceY);
      int destinationRow = (PreviewHeight - 1 - screenY) * PreviewWidth;
      int sourceRow = sourceY * mouthSize;
      for (int sourceX = 0; sourceX < mouthSize; sourceX++)
      {
        Color32 colour = source[sourceRow + sourceX];
        if (colour.a == 0)
          continue;
        pixels[destinationRow + mouthX + sourceX] = colour;
      }
    }
  }

  private void PaintChampionFoodWaterPanel(Color32[] pixels)
  {
    if (pixels == null || pixels.Length != PreviewWidth * PreviewHeight)
    {
      return;
    }

    const int panelX = 104;
    const int panelY = 85;
    const int panelWidth = 115;
    const int panelHeight = 73;

    Color32 panel = new Color32(73, 73, 73, 255);
    Color32 border = new Color32(109, 109, 109, 255);
    FillChampionSheetRect(pixels, panelX, panelY, panelWidth, panelHeight, panel);
    FillChampionSheetRect(pixels, panelX, panelY, panelWidth, 1, border);
    FillChampionSheetRect(pixels, panelX, panelY + panelHeight - 1, panelWidth, 1, border);
    FillChampionSheetRect(pixels, panelX, panelY, 1, panelHeight, border);
    FillChampionSheetRect(pixels, panelX + panelWidth - 1, panelY, 1, panelHeight, border);

    // Initial recruitment state: the first recruited champion starts with
    // 100% FOOD and 100% WATER. Keep the fill width isolated here so later
    // gameplay code can replace 78 with a value derived from live food/water.
    const int fullBarWidth = 78;
    const int barHeight = 6;
    const int shadowHeight = 2;

    Color32 foodColour = new Color32(146, 73, 0, 255);
    Color32 waterColour = new Color32(0, 0, 255, 255);
    Color32 shadowColour = new Color32(0, 0, 0, 255);

    // FOOD: proportional coloured fill with an equally wide 2px black shadow.
    int currentFood = GetOrInitializeChampionFood(championSheetName);
    if (currentFood <= ChampionFoodVisualRedThreshold)
      foodColour = new Color32(255, 0, 0, 255);
    int foodFillWidth = Mathf.Clamp(Mathf.RoundToInt(fullBarWidth
        * Mathf.Clamp01((float)currentFood / ChampionMaximumFood)), 0, fullBarWidth);
    FillChampionSheetRect(pixels, 111, 102, foodFillWidth, barHeight, foodColour);
    FillChampionSheetRect(pixels, 111, 108, foodFillWidth, shadowHeight, shadowColour);

    // WATER: independently tracked value; shadow follows its fill width.
    int currentWater = GetChampionWater(championSheetName);
    int waterFillWidth = Mathf.Clamp(Mathf.RoundToInt(fullBarWidth
        * Mathf.Clamp01((float)currentWater / ChampionMaximumWater)), 0, fullBarWidth);
    FillChampionSheetRect(pixels, 111, 125, waterFillWidth, barHeight, waterColour);
    FillChampionSheetRect(pixels, 111, 131, waterFillWidth, shadowHeight, shadowColour);

    // The FOOD and WATER captions remain the original 48x9 PNGs placed
    // pixel-exact at their calibrated screen coordinates.
    Texture2D foodTexture = GetChampionFoodLabelTexture();
    Texture2D waterTexture = GetChampionWaterLabelTexture();
    if (foodTexture != null)
      PaintChampionSheetOverlayTexture(pixels, foodTexture, 110, 92, foodTexture.width, foodTexture.height);
    if (waterTexture != null)
      PaintChampionSheetOverlayTexture(pixels, waterTexture, 110, 115, waterTexture.width, waterTexture.height);

  }

  private void PaintChampionSheetOverlayTexture(
      Color32[] pixels,
      Texture2D texture,
      int screenLeft,
      int screenTop,
      int width,
      int height)
  {
    if (pixels == null
        || texture == null
        || pixels.Length != PreviewWidth * PreviewHeight)
    {
      return;
    }

    // Strict 1:1 pixel placement. Do not scale, resample, reconstruct,
    // recolour, or alpha-blend these overlay PNGs. Every visible source
    // pixel is copied verbatim from the PNG into the 320x200 buffer.
    Color32[] source = texture.GetPixels32();
    for (int sourceY = 0; sourceY < height; sourceY++)
    {
      int screenY = screenTop + (height - 1 - sourceY);
      if (screenY < 0 || screenY >= PreviewHeight)
        continue;

      int destinationY = PreviewHeight - 1 - screenY;
      int sourceRow = sourceY * width;
      int destinationRow = destinationY * PreviewWidth;

      for (int sourceX = 0; sourceX < width; sourceX++)
      {
        int screenX = screenLeft + sourceX;
        if (screenX < 0 || screenX >= PreviewWidth)
          continue;

        Color32 sourcePixel = source[sourceRow + sourceX];
        if (sourcePixel.a == 0)
          continue;

        pixels[destinationRow + screenX] = sourcePixel;
      }
    }
  }

  private Texture2D GetResurrectReincarnateTexture()
  {
    if (cachedResurrectReincarnateTexture != null
        && cachedResurrectReincarnateTexture.isReadable
        && cachedResurrectReincarnateTexture.width == 116
        && cachedResurrectReincarnateTexture.height == 73)
    {
      return cachedResurrectReincarnateTexture;
    }

    // The artwork may be organised anywhere below Assets. Resolve it by its
    // unique filename so moving interface art between Assets subfolders does
    // not break the Champion Mirror click screen.
    string[] matches = Directory.GetFiles(
        Application.dataPath,
        ResurrectReincarnateAssetFileName,
        SearchOption.AllDirectories);
    if (matches == null || matches.Length == 0)
    {
      LogMissingArtworkCyan(
          "Champion Sheet ERROR: required asset not found under Assets: "
          + ResurrectReincarnateAssetFileName);
      return null;
    }

    string absolutePath = matches[0];
    byte[] pngBytes = File.ReadAllBytes(absolutePath);
    Texture2D readableCopy = new Texture2D(2, 2, TextureFormat.RGBA32, false);
    readableCopy.name = "Resurrect_Reincarnate_116x73_ReadablePreview";
    readableCopy.filterMode = FilterMode.Point;
    readableCopy.wrapMode = TextureWrapMode.Clamp;
    readableCopy.hideFlags = HideFlags.HideAndDontSave;
    if (!readableCopy.LoadImage(pngBytes, false)
        || readableCopy.width != 116
        || readableCopy.height != 73)
    {
      LogMissingArtworkCyan(
          "Champion Sheet ERROR: " + ResurrectReincarnateAssetFileName
          + " must be exactly 116x73. Path: " + absolutePath);
      DestroyImmediate(readableCopy);
      return null;
    }

    cachedResurrectReincarnateTexture = readableCopy;
    return cachedResurrectReincarnateTexture;
  }

  private string GetPreviewChampionDisplayName(string originalName)
  {
    string key = NormalizeChampionAssetKey(originalName);
    return resurrectedChampionNames.Contains(key)
        ? EditorPrefs.GetString(PrefsReincarnatedNamePrefix + key, originalName)
        : originalName;
  }

  private static RectInt GetReincarnationKeyRect(int index)
  {
    if (index == ReincarnationKeys.Length) return new RectInt(106, 146, 70, 11);
    if (index == ReincarnationKeys.Length + 1) return new RectInt(196, 146, 21, 11);
    return new RectInt(106 + index % 11 * 10, 114 + index / 11 * 10, 10, 10);
  }

  private void ResetReincarnationCursorBlink()
  {
    reincarnationCursorLit = true;
    reincarnationCursorNextBlink = EditorApplication.timeSinceStartup + ReincarnationCursorBlinkSeconds;
  }

  private void UpdateReincarnationCursor()
  {
    if (!championSheetVisible || !reincarnationNaming)
    {
      EditorApplication.update -= UpdateReincarnationCursor;
      return;
    }
    double now = EditorApplication.timeSinceStartup;
    if (now < reincarnationCursorNextBlink) return;
    reincarnationCursorLit = !reincarnationCursorLit;
    reincarnationCursorNextBlink = now + ReincarnationCursorBlinkSeconds;
    PresentEditModePreviewToGameView();
  }

  private void BackspaceReincarnationName()
  {
    if (reincarnationEditingTitle && reincarnationTitle.Length > 0)
      reincarnationTitle = reincarnationTitle.Substring(0, reincarnationTitle.Length - 1);
    else if (reincarnationFirstName.Length > 0)
    {
      reincarnationEditingTitle = false;
      reincarnationFirstName = reincarnationFirstName.Substring(0, reincarnationFirstName.Length - 1);
    }
    ResetReincarnationCursorBlink();
    PresentEditModePreviewToGameView();
    Repaint();
  }

  private void AppendReincarnationCharacter(char character)
  {
    if (reincarnationEditingTitle)
    {
      if (reincarnationTitle.Length < 19 && (character != ' ' || reincarnationTitle.Length > 0))
        reincarnationTitle += character;
    }
    else if (reincarnationFirstName.Length < 7 && (character != ' ' || reincarnationFirstName.Length > 0))
    {
      reincarnationFirstName += character;
      if (reincarnationFirstName.Length == 7) reincarnationEditingTitle = true;
    }
    ResetReincarnationCursorBlink();
    PresentEditModePreviewToGameView();
    Repaint();
  }

  private void ConfirmReincarnationName()
  {
    string firstName = reincarnationFirstName.Trim();
    if (!System.Array.Exists(firstName.ToCharArray(), character => character >= 'A' && character <= 'Z')
        || recruitedChampionNames.Exists(name => IsPreviewChampionTaken(name)
            && string.Equals(GetPreviewChampionDisplayName(name),
                firstName, System.StringComparison.OrdinalIgnoreCase)))
      return;
    string key = NormalizeChampionAssetKey(championSheetName);
    EditorPrefs.SetString(PrefsReincarnatedNamePrefix + key, firstName);
    EditorPrefs.SetString(PrefsReincarnatedTitlePrefix + key, reincarnationTitle.Trim());
    EditorPrefs.SetBool(PrefsReincarnatedFlagPrefix + key, true);
    EditorPrefs.DeleteKey(ChampionThrowingExperienceKey(championSheetName));
    PlayEditorPreviewClip(AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Audio/Harpup.wav"));
    ConfirmChampionRecruitmentFromSheet(true);
  }

  private bool HandleReincarnationNamingClick(int x, int y)
  {
    if (x >= 103 && x < 219 && y >= 85 && y < 106)
      reincarnationEditingTitle = y >= 95 && reincarnationFirstName.Trim().Length > 0;

    Vector2Int pointer = new Vector2Int(x, y);
    for (int i = 0; i <= ReincarnationKeys.Length + 1; i++)
    {
      if (!GetReincarnationKeyRect(i).Contains(pointer)) continue;
      if (i == ReincarnationKeys.Length + 1 || (i < ReincarnationKeys.Length && ReincarnationKeys[i] == '\t'))
      {
        ConfirmReincarnationName();
        return true;
      }

      if (i == ReincarnationKeys.Length)
      {
        BackspaceReincarnationName();
        return true;
      }

      AppendReincarnationCharacter(ReincarnationKeys[i]);
      return true;
    }

    ResetReincarnationCursorBlink();
    PresentEditModePreviewToGameView();
    Repaint();
    return true;
  }

  private void PaintReincarnationArrow(Color32[] pixels, int x, int y, Color32 ink, bool down = false)
  {
    for (int row = 1; row <= 5; row++)
      for (int column = 0; column < 7; column++)
        if ((ReincarnationArrow[row] & (0x80 >> column)) != 0)
          SetChampionSheetPixel(pixels, x + (down ? 5 - row : column),
              y + (down ? column : row - 1), ink);
  }

  private void PaintReincarnationNamingPanel(Color32[] pixels)
  {
    var glyphs = BuildChampionSheetStatusGlyphs();
    Color32 panel = new Color32(73, 73, 73, 255);
    Color32 keyFill = new Color32(109, 109, 109, 255);
    Color32 gridLine = new Color32(182, 182, 182, 255);
    Color32 amber = DungeonViewportLightPalettes[0][9];
    Color32 white = new Color32(255, 255, 255, 255);
    FillChampionSheetRect(pixels, 103, 85, 116, 73, panel);
    DrawChampionSheetTextWithInk(pixels, glyphs, 104, 87, "FIRST NAME", DungeonViewportLightPalettes[0][11]);
    DrawChampionSheetTextWithInk(pixels, glyphs, 104, 98, "LAST NAME \\ TITLE", amber);
    Color32 guide = new Color32(182, 182, 182, 255);
    for (int i = reincarnationFirstName.Length; i < 7; i++)
      FillChampionSheetRect(pixels, 176 + i * 6, 91, 5, 1,
          reincarnationCursorLit && !reincarnationEditingTitle && i == reincarnationFirstName.Length
              ? amber : guide);
    for (int i = reincarnationTitle.Length; i < 19; i++)
      FillChampionSheetRect(pixels, 104 + i * 6, 111, 5, 1,
          reincarnationCursorLit && reincarnationEditingTitle && i == reincarnationTitle.Length
              ? amber : guide);

    PaintReincarnationArrow(pixels, 168, 87, amber);
    PaintReincarnationArrow(pixels, 210, 97, amber, down: true);

    DrawChampionSheetText(pixels, glyphs, 176, 87, reincarnationFirstName);
    DrawChampionSheetText(pixels, glyphs, 104, 106, reincarnationTitle);
    RectInt firstKey = GetReincarnationKeyRect(0);
    RectInt lastKey = GetReincarnationKeyRect(ReincarnationKeys.Length - 1);
    FillChampionSheetRect(pixels, lastKey.xMax, firstKey.y, 1, lastKey.yMax - firstKey.y, gridLine);
    FillChampionSheetRect(pixels, firstKey.x, lastKey.yMax, lastKey.xMax - firstKey.x + 1, 1, gridLine);

    for (int i = 0; i <= ReincarnationKeys.Length + 1; i++)
    {
      RectInt key = GetReincarnationKeyRect(i);
      bool backspace = i == ReincarnationKeys.Length;
      bool confirm = i == ReincarnationKeys.Length + 1;
      Color32 keyColor = backspace ? new Color32(255, 0, 0, 255)
          : confirm ? new Color32(0, 219, 0, 255) : gridLine;
      FillChampionSheetRect(pixels, key.x, key.y, key.width, key.height, keyColor);
      if (backspace || confirm)
      {
        Color32 fill = backspace ? new Color32(146, 73, 0, 255) : new Color32(0, 146, 0, 255);
        FillChampionSheetRect(pixels, key.x + 1, key.y + 1, key.width - 2, key.height - 2, fill);
      }
      else
        FillChampionSheetRect(pixels, key.x + 1, key.y + 1, key.width - 1, key.height - 1, keyFill);
      string label = backspace ? "BACKSPACE" : confirm ? "OK" : ReincarnationKeys[i].ToString();
      if (label == "\t")
      {
        // Return spans the two cells, with the arrow on the bottom row.
        if (i < 22) continue;
        PaintReincarnationArrow(pixels, key.x + 2, key.y + 1, amber, down: true);
        continue;
      }
      if (backspace || confirm)
      {
        int labelWidth = (label.Length - 1) * ChampionSheetGlyphAdvance + ChampionSheetGlyphWidth;
        int labelX = key.x + (key.width - labelWidth) / 2;
        int labelY = key.y + (key.height - ChampionSheetGlyphHeight) / 2;
        DrawChampionSheetTextWithInk(pixels, glyphs, labelX, labelY, label, white, preserveBackground: true);
      }
      else
        DrawChampionSheetTextWithInk(pixels, glyphs, key.x + 2, key.y + 2, label, white, preserveBackground: true);
    }
  }

  private void PaintResurrectReincarnateOverlay(Color32[] pixels)
  {
    if (pixels == null || pixels.Length != PreviewWidth * PreviewHeight)
      return;

    Texture2D texture = GetResurrectReincarnateTexture();
    if (texture == null)
      return;

    const int screenLeft = 103;
    const int screenTop = 85;
    const int width = 116;
    const int height = 73;
    Color32[] source = texture.GetPixels32();

    for (int sourceY = 0; sourceY < height; sourceY++)
    {
      int screenY = screenTop + (height - 1 - sourceY);
      if (screenY < 0 || screenY >= PreviewHeight)
        continue;

      int destinationY = PreviewHeight - 1 - screenY;
      int sourceRow = sourceY * width;
      int destinationRow = destinationY * PreviewWidth;

      for (int sourceX = 0; sourceX < width; sourceX++)
      {
        int screenX = screenLeft + sourceX;
        if (screenX < 0 || screenX >= PreviewWidth)
          continue;

        Color32 sourcePixel = source[sourceRow + sourceX];
        if (sourcePixel.a == 0)
          continue;

        // Pixel-exact 1:1 placement. Do not scale, resample, recolour,
        // reconstruct, or alpha-blend the artwork. Every visible source
        // pixel is copied verbatim from the PNG into the 320x200 buffer.
        int destinationIndex = destinationRow + screenX;
        pixels[destinationIndex] = sourcePixel;
      }
    }
  }

  private Texture2D GetChampionInventoryTexture()
  {
    if (cachedChampionInventoryTexture != null
        && cachedChampionInventoryTexture.isReadable
        && cachedChampionInventoryTexture.width == 224
        && cachedChampionInventoryTexture.height == 136)
    {
      return cachedChampionInventoryTexture;
    }

    string projectRoot = Path.GetDirectoryName(Application.dataPath);
    string absolutePath = string.IsNullOrEmpty(projectRoot)
        ? ChampionInventoryAssetPath
        : Path.Combine(projectRoot, ChampionInventoryAssetPath);
    if (!File.Exists(absolutePath))
      return null;

    byte[] pngBytes = File.ReadAllBytes(absolutePath);
    Texture2D readableCopy = new Texture2D(2, 2, TextureFormat.RGBA32, false);
    readableCopy.name = "ChampionInventory_ReadablePreview";
    readableCopy.filterMode = FilterMode.Point;
    readableCopy.wrapMode = TextureWrapMode.Clamp;
    readableCopy.hideFlags = HideFlags.HideAndDontSave;
    if (!readableCopy.LoadImage(pngBytes, false)
        || readableCopy.width != 224
        || readableCopy.height != 136)
    {
      DestroyImmediate(readableCopy);
      return null;
    }

    cachedChampionInventoryTexture = readableCopy;
    return cachedChampionInventoryTexture;
  }

  private void CopyInventoryRect(
      Color32[] pixels,
      Color32[] inventory,
      int inventoryWidth,
      int localX,
      int localY,
      int width,
      int height)
  {
    int inventoryHeight = 136;
    for (int row = 0; row < height; row++)
    {
      int sourceY = inventoryHeight - 1 - (localY + row);
      int screenY = ChampionSheetInventoryScreenTop + localY + row;
      for (int column = 0; column < width; column++)
      {
        int sourceIndex = sourceY * inventoryWidth + localX + column;
        if (sourceIndex < 0 || sourceIndex >= inventory.Length)
          continue;
        Color32 sourceColor = inventory[sourceIndex];
        // The blank inventory fill is flat grey. Keep the peach body
        // outline already on the sheet; the original (10,4) North empty
        // slots still show that silhouette.
        Color32 existing = GetChampionSheetPixel(
            pixels,
            localX + column,
            screenY);
        if (existing.r == 219 && existing.g == 146 && existing.b == 109
            && sourceColor.r == 73 && sourceColor.g == 73 && sourceColor.b == 73)
        {
          continue;
        }

        SetChampionSheetPixel(
            pixels,
            localX + column,
            screenY,
            sourceColor);
      }
    }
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

  private ChampionMirrorPlacement[] LoadChampionMirrorsForPreviewLevel(
      int level,
      string json,
      ChampionMirrorMapRoot mirrorRoot)
  {
    if (mirrorRoot != null
        && mirrorRoot.championMirrors != null
        && mirrorRoot.championMirrors.Length > 0)
    {
      return mirrorRoot.championMirrors;
    }

    if (level != 0)
      return new ChampionMirrorPlacement[0];

    ExtractedLevelChampionRoot extractedRoot =
        JsonUtility.FromJson<ExtractedLevelChampionRoot>(json);
    if (extractedRoot == null
        || extractedRoot.champions == null
        || extractedRoot.champions.Length == 0)
    {
      Debug.LogError(
          "ViewEdit: Level 0 map is missing both championMirrors and extracted champions.");
      return new ChampionMirrorPlacement[0];
    }

    List<ChampionMirrorPlacement> mirrors =
        new List<ChampionMirrorPlacement>(extractedRoot.champions.Length);

    for (int i = 0; i < extractedRoot.champions.Length; i++)
    {
      ExtractedLevelChampionPlacement champion = extractedRoot.champions[i];
      if (champion == null || string.IsNullOrEmpty(champion.name))
      {
        Debug.LogError(
            "ViewEdit: Level 0 champion entry " + i + " is missing a name.");
        continue;
      }

      if (previewMiniMap == null
          || !previewMiniMap.IsInside(champion.x, champion.y))
      {
        Debug.LogError(
            "ViewEdit: Champion location outside Level 0 map: "
            + champion.name + " (" + champion.x + "," + champion.y + ").");
        continue;
      }

      if (!TryResolveExtractedChampionMirrorWall(
              champion, out int wallX, out int wallY, out string wallSide))
      {
        // Diagnostic only: identify unresolved mirrors without guessing a
        // physical wall face or weakening the existing V17 occlusion rules.
        continue;
      }
      mirrors.Add(new ChampionMirrorPlacement
      {
        champion = champion.name,
        x = wallX,
        y = wallY,
        wall = wallSide,
        hasViewingFloor = true,
        viewingFloorX = champion.x,
        viewingFloorY = champion.y,
        viewingFloorDirection = champion.dir
      });
    }

    if (mirrors.Count == 0)
      Debug.LogError(
          "ViewEdit: Level 0 extracted champions were found, but no champion mirrors could be built.");

    return mirrors.ToArray();
  }

  // Champion records identify the floor cell where the champion is located.
  // The actual mirror is on its adjacent WALL tile, facing back toward that
  // floor cell. Do not treat the champion's x/y as wall coordinates.
  private bool TryResolveExtractedChampionMirrorWall(
      ExtractedLevelChampionPlacement champion,
      out int wallX,
      out int wallY,
      out string wallSide)
  {
    wallX = 0;
    wallY = 0;
    wallSide = null;
    if (champion == null || previewMiniMap == null)
      return false;

    List<ChampionMirrorPlacement> candidates = new List<ChampionMirrorPlacement>(4);
    CollectExtractedChampionMirrorWallCandidate(
        champion.x, champion.y - 1, "South", candidates);
    CollectExtractedChampionMirrorWallCandidate(
        champion.x + 1, champion.y, "West", candidates);
    CollectExtractedChampionMirrorWallCandidate(
        champion.x, champion.y + 1, "North", candidates);
    CollectExtractedChampionMirrorWallCandidate(
        champion.x - 1, champion.y, "East", candidates);

    if (candidates.Count == 1)
    {
      wallX = candidates[0].x;
      wallY = candidates[0].y;
      wallSide = candidates[0].wall;
      return true;
    }

    // Multiple adjacent walls: use only independently verified orientation
    // records from JSON, never guess based on ordering or default direction.
    if (TryGetVerifiedChampionMirrorAdjacentWall(champion.name, out string adjacentWall))
    {
      int dx = 0;
      int dy = 0;
      string expectedWallFace;
      switch (adjacentWall.ToUpperInvariant())
      {
        case "NORTH": dy = -1; expectedWallFace = "South"; break;
        case "EAST":  dx =  1; expectedWallFace = "West";  break;
        case "SOUTH": dy =  1; expectedWallFace = "North"; break;
        case "WEST":  dx = -1; expectedWallFace = "East";  break;
        default:
          Debug.LogError("ViewEdit: Invalid verified adjacent wall "
              + adjacentWall + " for " + champion.name);
          return false;
      }

      int selectedX = champion.x + dx;
      int selectedY = champion.y + dy;
      for (int i = 0; i < candidates.Count; i++)
      {
        if (candidates[i].x != selectedX || candidates[i].y != selectedY
            || !string.Equals(candidates[i].wall, expectedWallFace,
                System.StringComparison.OrdinalIgnoreCase))
          continue;
        wallX = selectedX;
        wallY = selectedY;
        wallSide = expectedWallFace;
        return true;
      }
      Debug.LogError("ViewEdit: Verified " + adjacentWall
          + " wall for champion " + champion.name + " at ("
          + champion.x + "," + champion.y
          + ") does not match any adjacent wall in the loaded map.");
      return false;
    }

    List<string> details = new List<string>(candidates.Count);
    for (int i = 0; i < candidates.Count; i++)
      details.Add(
          "(" + candidates[i].x + "," + candidates[i].y
          + ") " + candidates[i].wall);
    Debug.LogError(
        "ViewEdit: Champion mirror for " + champion.name
        + " at (" + champion.x + "," + champion.y + ") has "
        + candidates.Count + " adjacent wall candidates: "
        + string.Join(", ", details)
        + ". Verify the original mirror wall before adding an explicit placement.");
    return false;
  }

  private bool TryGetVerifiedChampionMirrorAdjacentWall(
      string championName,
      out string adjacentWall)
  {
    adjacentWall = null;
    if (!File.Exists(ChampionMirrorVerifiedFacesPath))
    {
      Debug.LogError("ViewEdit: Missing verified champion mirror faces: "
          + ChampionMirrorVerifiedFacesPath);
      return false;
    }

    ChampionMirrorVerifiedFaces records;
    try
    {
      records = JsonUtility.FromJson<ChampionMirrorVerifiedFaces>(
          File.ReadAllText(ChampionMirrorVerifiedFacesPath));
    }
    catch (System.Exception ex)
    {
      Debug.LogError("ViewEdit: Invalid champion mirror faces JSON: " + ex.Message);
      return false;
    }

    if (records == null || records.entries == null)
    {
      Debug.LogError("ViewEdit: Champion mirror verified faces JSON has no entries.");
      return false;
    }

    for (int i = 0; i < records.entries.Length; i++)
    {
      ChampionMirrorVerifiedFace record = records.entries[i];
      if (record == null || !string.Equals(record.champion, championName,
              System.StringComparison.OrdinalIgnoreCase))
        continue;
      adjacentWall = record.adjacentWall;
      return !string.IsNullOrEmpty(adjacentWall);
    }
    return false;
  }

  private void CollectExtractedChampionMirrorWallCandidate(
      int x,
      int y,
      string wallSide,
      List<ChampionMirrorPlacement> candidates)
  {
    if (previewMiniMap == null
        || !previewMiniMap.IsInside(x, y)
        || previewMiniMap.GetTile(x, y).Type != DungeonTileType.Wall)
      return;

    candidates.Add(new ChampionMirrorPlacement
    {
      x = x,
      y = y,
      wall = wallSide
    });
  }


  /// <summary>
  /// Mirror Horizontally toggled: capture per-pose flag, then force an immediate
  /// Edit Mode viewport + Console refresh (including (M) markers).
  /// </summary>
  private void ApplyMirrorHorizontallyChangeForCurrentPose()
  {
    if (Application.isPlaying || layout == null)
      return;

    EditorUtility.SetDirty(layout);

    // Same pose X/Y/Facing — clear dedupe so Console re-emits with new (M).
    ResetEditModeViewportLogCache();
    DestroyEditModePreviewTextureOnly();
    RefreshEditModePreview();
    RepaintGameViews();
    Repaint();
  }

  private bool TryGetFrontF1PreviewMirrorOverride(
      ViewportPiece piece,
      out bool mirror)
  {
    if (piece != null
        && previewMirrorOverrideByPiece.TryGetValue(piece, out mirror))
    {
      return true;
    }

    foreach (KeyValuePair<ViewportPiece, bool> entry in previewMirrorOverrideByPiece)
    {
      if (entry.Key == null || !IsFrontWallF1Card(entry.Key))
        continue;
      if (piece != null && ReferenceEquals(entry.Key, piece))
        continue;

      mirror = entry.Value;
      return true;
    }

    mirror = false;
    return false;
  }

  private bool TryGetFrontF3PreviewMirrorOverride(out bool value)
  {
    foreach (KeyValuePair<ViewportPiece, bool> entry in previewMirrorOverrideByPiece)
    {
      if (entry.Key == null || !IsFrontWallF3Card(entry.Key))
        continue;

      value = entry.Value;
      return true;
    }

    value = false;
    return false;
  }


  /// <summary>
  /// Stage-1 automatic wall resolver.
  /// Reads only the player-relative minimap cells and resolves F0/F1.
  /// No pose storage and no absolute map-coordinate exceptions.
  ///
  /// FrontF1:
  ///   F0L wall + F0R wall -> 160px centered at X=32
  ///   F0L wall + F0R open -> 192px mirrored, covering X=32..223
  ///   F0L open + F0R wall -> 192px normal, covering X=0..191
  ///   F0L open + F0R open -> 224px at X=0
  ///
  /// F1 side walls are visible only when F1 center is open.
  /// </summary>
  private static bool GetFrontF2LateralMirrorPhase(
      int playerX,
      int playerY,
      DungeonFacing facing)
  {
    return StraightF1WallLogic.GetFrontF2LateralMirrorPhase(
        playerX,
        playerY,
        facing);
  }

  /// <summary>
  /// Deterministic F0 side-wall mirror phase.
  /// Reference pose (1,3) South is Mirror OFF.
  /// Moving one map tile OR turning 90 degrees flips the phase.
  /// </summary>
  private bool GetSideWallMirrorFromPose()
  {
    int referenceParity =
        (1 + 3 + (int)DungeonFacing.South) & 1;
    int currentParity =
        (previewX + previewY + (int)previewFacing) & 1;

    return currentParity != referenceParity;
  }

  private bool GetF0MirrorFromPose()
  {
    return GetSideWallMirrorFromPose();
  }

  /// <summary>
  /// LeftD3 / RightD3 orientation from viewing direction. Outer D3 normally
  /// uses the FrontF1 brick phase. For LeftD3, when the outer-left leading
  /// strip is clipped away, the remaining visible face follows the side-wall
  /// phase instead. This preserves the verified full-strip LeftD3 cases while
  /// matching the clipped oblique-left geometry. RightD3 keeps its established
  /// near-left-side rule. No map coordinate is stored.
  /// </summary>
  private bool GetViewport17D3OuterMirror(bool rightOuter)
  {
    bool frontPhase = GetFrontF1MirrorFromPose();

    if (!rightOuter)
    {
      // When the tiny leading LeftD3 strip is hidden outside the viewport,
      // use the side-wall phase for the remaining visible oblique face.
      if (!HasLeftD3LeadingStripActiveTile())
        return GetSideWallMirrorFromPose();

      return frontPhase;
    }

    // D1-left solid means LeftF1 is the near-left side graphic. RightD3 must
    // share that side-wall phase (the complement of FrontF1). An open D1-left
    // keeps the FrontF1 phase, which is the verified (5,2) South case.
    if (IsViewport17Solid(SampleViewport17Cell(-1, 1)))
      return GetSideWallMirrorFromPose();

    return frontPhase;
  }

  /// <summary>
  /// Deterministic FrontF1 brick phase. Moving one map tile or turning 90
  /// degrees flips the phase. Even (X + Y + facing) parity is mirrored.
  /// FrontF2 keeps its separate lateral-coordinate phase.
  /// </summary>
  private bool GetFrontF1MirrorFromPose()
  {
    int parity =
        (previewX + previewY + (int)previewFacing) & 1;
    return parity == 0;
  }

  /// <summary>
  /// LeftF3 on a full D3 L+C+R front plane is the left third of that front
  /// wall, so it uses the FrontF1 brick phase. A partial D3 front keeps
  /// LeftF3 on the F0/F1 side-wall phase.
  /// </summary>
  private bool GetViewport17LeftF3Mirror()
  {
    bool d3FullFrontPlane =
        IsViewport17Solid(SampleViewport17Cell(-1, 3))
        && IsViewport17Solid(SampleViewport17Cell(0, 3))
        && IsViewport17Solid(SampleViewport17Cell(1, 3));

    if (d3FullFrontPlane)
      return GetFrontF1MirrorFromPose();

    return GetSideWallMirrorFromPose();
  }


  /// <summary>
  /// Ceiling mirror from (1,3) North = ON. Toggles once per tile step
  /// (forward/back/strafe) and once per 90° turn. Floor and walls unchanged.
  /// </summary>
  private void ApplyCeilingMirrorFromPose()
  {
    if (layout == null || layout.Pieces == null)
      return;

    bool mirrorOn =
        ((previewX + previewY + (int)previewFacing) & 1) == 0;

    for (int i = 0; i < layout.Pieces.Count; i++)
    {
      ViewportPiece piece = layout.Pieces[i];
      if (piece == null || piece.Name != "Ceiling")
        continue;

      piece.MirrorHorizontally = mirrorOn;
      return;
    }
  }

  /// <summary>
  /// Floor mirror from (1,3) North = OFF. Toggles once per tile step
  /// (forward/back/strafe) and once per 90° turn, opposite to the ceiling phase.
  /// No other piece is changed.
  /// </summary>
  private void ApplyFloorMirrorReferenceOverride()
  {
    if (layout == null || layout.Pieces == null)
      return;

    bool mirrorOn =
        ((previewX + previewY + (int)previewFacing) & 1) != 0;

    for (int i = 0; i < layout.Pieces.Count; i++)
    {
      ViewportPiece piece = layout.Pieces[i];
      if (piece == null || piece.Name != "Floor")
        continue;

      piece.MirrorHorizontally = mirrorOn;
      return;
    }
  }

  private void RecordPreviewPartyFootstep(int nextX, int nextY)
  {
    if (previewPartyFootsteps.Count == MaxPreviewPartyFootsteps)
      previewPartyFootsteps.RemoveAt(0);
    previewPartyFootsteps.Add((new Vector2Int(previewX, previewY), new Vector2Int(nextX, nextY),
        EditorApplication.timeSinceStartup, ++previewPartyFootstepSequence));
  }

  private MonsterStepResult TryFollowPreviewPartyFootstep(DosMonsterPlacementRow monster, double now)
  {
    var position = new Vector2Int(monster.x, monster.y);
    double lifetime = aggressiveMonsterAi ? AggressivePartyFootstepLifetime : PreviewPartyFootstepLifetime;
    for (int i = previewPartyFootsteps.Count - 1; i >= 0; i--)
    {
      var step = previewPartyFootsteps[i];
      if (step.sequence <= monster.lastFollowedFootstep || now - step.time > lifetime)
        break;
      if (step.from != position) continue;
      MonsterStepResult result = TryStepPreviewMonster(monster, step.to.x - monster.x, step.to.y - monster.y, now);
      if (result == MonsterStepResult.Moved) monster.lastFollowedFootstep = step.sequence;
      return result;
    }
    return MonsterStepResult.Blocked;
  }

  private bool IsPreviewPartyOnStairs()
  {
    return previewMiniMap != null && previewMiniMap.IsInside(previewX, previewY)
        && previewMiniMap.GetTile(previewX, previewY).TryGetStairsDirection(out _);
  }

  private bool TryBuildStrictDosChampionPortraitCanvas(string champion,
      Texture2D frame, WallOrnamentPlacement placement, out Texture2D canvas)
  {
    canvas = null;
    if (!StrictDosChampionPortraitFiles.TryGetValue(NormalizeChampionAssetKey(champion), out string file))
    {
      ReportStrictOrnamentMissing("ChampionMirror", "F1", "registered portrait for " + champion, placement);
      return false;
    }
    string path = ChampionArtFolder + "/" + file;
    Texture2D portrait = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    if (portrait == null || !portrait.isReadable || portrait.width != 32 || portrait.height != 29)
    {
      ReportStrictOrnamentMissing("ChampionMirror", "F1", "readable native portrait (32x29) at " + path, placement);
      return false;
    }
    // Derive the portrait aperture from the native frame's opaque cyan glass.
    // This is an artwork-derived placement, not yet a verified DOS code formula.
    Color32[] framePixels = frame.GetPixels32();
    int left = frame.width, bottom = frame.height, right = -1, top = -1;
    for (int y = 0; y < frame.height; y++)
    for (int x = 0; x < frame.width; x++)
    {
      Color32 p = framePixels[y * frame.width + x];
      if (p.a != 255 || p.r != 0 || p.g != 219 || p.b != 219) continue;
      left = Mathf.Min(left, x); right = Mathf.Max(right, x);
      bottom = Mathf.Min(bottom, y); top = Mathf.Max(top, y);
    }
    if (right - left + 1 != portrait.width || top - bottom + 1 != portrait.height)
    {
      ReportStrictOrnamentMissing("ChampionMirror", "F1", "native portrait aperture matching " + path, placement);
      return false;
    }
    // Preserve the native frame and its cyan surface wherever the portrait
    // is transparent. Both layers share the same frame-sized destination.
    Color32[] result = framePixels;
    Color32[] src = portrait.GetPixels32();
    for (int y = 0; y < portrait.height; y++)
    for (int x = 0; x < portrait.width; x++)
    {
      Color32 pixel = src[y * portrait.width + x];
      if (pixel.a != 0)
        result[(bottom + y) * frame.width + left + x] = pixel;
    }
    canvas = new Texture2D(frame.width, frame.height, TextureFormat.RGBA32, false);
    canvas.name = "DOS F1 Champion mirror composite " + champion;
    canvas.filterMode = FilterMode.Point;
    canvas.wrapMode = TextureWrapMode.Clamp;
    canvas.hideFlags = HideFlags.HideAndDontSave;
    canvas.SetPixels32(result);
    canvas.Apply(false, false);
    return true;
  }


  /// <summary>
  /// Automatic preview mirror for walls that have a V17 geometry/pose rule.
  /// LeftD3/RightD3 use the outer-D3 handedness plus pose phase. F0 uses the
  /// side-wall phase. A ViewEdit checkbox override still wins later.
  /// </summary>
  private bool GetPreviewMirror(ViewportPiece piece, DungeonMap poseMap)
  {
    if (piece == null)
      return false;

    // F0 side walls use the deterministic pose phase. F1/F2/F3 keep their
    // current imported orientation until their mirror rules are verified.
    if (IsWallF0LeftPiece(piece) || IsWallF0RightPiece(piece))
      return GetF0MirrorFromPose();

    if (IsLeftD3Piece(piece))
      return GetViewport17D3OuterMirror(false);

    if (IsRightD3Piece(piece))
      return GetViewport17D3OuterMirror(true);

    if (IsWallF1LeftPiece(piece)
        || IsWallF1RightPiece(piece)
        || IsWallF2LeftPiece(piece)
        || IsWallF2RightPiece(piece)
        || IsWallF3LeftPiece(piece)
        || IsWallF3RightPiece(piece))
      return false;

    return piece.MirrorHorizontally;
  }

  /// <summary>
  /// Automatic FrontF3 source-image mirror before any ViewEdit override.
  /// Center uses the pose brick phase. A surviving left-only strip stays
  /// unmirrored (dest 0..31). A surviving right-only strip stays mirrored
  /// (dest 192..223).
  /// </summary>
  private bool GetViewport17FrontF3DefaultMirror(
      bool frontLeft,
      bool frontCenter,
      bool frontRight)
  {
    if (frontCenter)
      return GetSideWallMirrorFromPose();

    return !frontLeft && frontRight;
  }

  private bool TryGetCurrentD1FrontChampion(out string championName)
  {
    championName = null;
    EnsurePreviewMiniMapLoaded();
    if (previewMiniMap == null
        || previewChampionMirrors == null
        || previewChampionMirrors.Length == 0)
    {
      return false;
    }

    DungeonMap.GetForwardOffset(
        previewFacing,
        out int forwardX,
        out int forwardY);

    int frontX = previewX + forwardX;
    int frontY = previewY + forwardY;
    if (!previewMiniMap.IsInside(frontX, frontY)
        || previewMiniMap.GetTile(frontX, frontY).Type != DungeonTileType.Wall)
    {
      return false;
    }

    string frontWallSide = FacingName(OppositePreviewFacing(previewFacing));
    for (int i = 0; i < previewChampionMirrors.Length; i++)
    {
      ChampionMirrorPlacement mirror = previewChampionMirrors[i];
      if (mirror != null && !IsChampionMirrorVisibleFromPlayerSide(mirror))
        continue;
      if (mirror != null
          && !IsPreviewFeatureEnabled(
              MakePreviewFeatureKey("ChampionMirror", mirror.x, mirror.y, mirror.wall)))
        continue;
      if (mirror == null
          || string.IsNullOrEmpty(mirror.wall)
          || string.IsNullOrEmpty(mirror.champion))
      {
        continue;
      }

      if (mirror.x == frontX
          && mirror.y == frontY
          && string.Equals(
              mirror.wall,
              frontWallSide,
              System.StringComparison.OrdinalIgnoreCase))
      {
        championName = mirror.champion;
        return true;
      }
    }

    return false;
  }

  private bool IsPreviewChampionTaken(string championName)
  {
    if (string.IsNullOrEmpty(championName))
      return false;

    string key = NormalizeChampionAssetKey(championName);
    return resurrectedChampionNames.Contains(key)
        && recruitedChampionNames != null
        && recruitedChampionNames.Exists(name => NormalizeChampionAssetKey(name) == key);
  }

  private bool IsChampionMirrorVisibleFromPlayerSide(ChampionMirrorPlacement mirror)
  {
    if (mirror == null || string.IsNullOrEmpty(mirror.wall))
      return false;

    // Champion mirrors live on physical solid-wall tiles, as do random
    // wall-tile ornaments. Never allow a view through a nearer wall.
    return IsSharedWallFeatureVisible(
        mirror.x, mirror.y, mirror.wall, true);
  }

  // A wall TWO lateral cells from the player can appear through an open
  // parallel lane at F3. This is a generic rotation-invariant projection:
  // use the actual solid wall face, never a champion name or absolute tile.
  // Paint during the far V17 feature stage so later near walls can occlude it.

  // ViewEdit counterpart of the extended F3 side-lane renderer. Use exactly
  // the same lane, wall-face and enable rules, and the same calibration key.
  private static string NormalizeChampionAssetKey(string value)
  {
    if (string.IsNullOrEmpty(value))
      return string.Empty;

    System.Text.StringBuilder builder = new System.Text.StringBuilder();
    for (int i = 0; i < value.Length; i++)
    {
      char c = value[i];
      if (char.IsLetterOrDigit(c))
        builder.Append(char.ToUpperInvariant(c));
    }

    return builder.ToString();
  }

  private bool IsResurrectedChampionMirrorItem(FloorItemPlacement item)
  {
    if (!item.inWallRecess || resurrectedChampionNames.Count == 0 || previewChampionMirrors == null)
      return false;
    string face = NormaliseFeatureFaceName(item.cell);
    return System.Array.Exists(previewChampionMirrors, mirror => mirror != null
        && mirror.x == item.x && mirror.y == item.y && mirror.wall == face
        && resurrectedChampionNames.Contains(NormalizeChampionAssetKey(mirror.champion)));
  }

  // Transfer Iaido's held equipment to an independent floor record. This
  // does not overwrite the champion item or alter immutable source data.
  private bool TryDropHeldChampionSword(float x, float y)
  {
    if (previewHeldChampionCursor == null || championSheetVisible
        || x < 0f || x >= 224f || y < 33f || y >= 169f)
      return false;
    if (!TryResolveManualF1Drop(x, y,
        out int dropX, out int dropY, out string dropCorner))
    {
      Debug.LogWarning("CHAMPION FLOOR DROP BLOCKED: hero="
          + (previewHeldChampionName ?? "<none>")
          + ", itemIndex=" + previewHeldChampionItemIndex
          + ", sheetVisible=" + championSheetVisible
          + ", click=(" + x + "," + y + ")"
          + ", playerLevel=" + previewDungeonLevel
          + ", tile=(" + previewX + "," + previewY + ")"
          + ", tileOpen=" + (previewMiniMap != null && PreviewTileIsOpen(previewX, previewY))
          + ". Expected a walkable tile and a click in the dungeon viewport."
          + " No item state changed.");
      return false;
    }
    return DropHeldChampionItemAt(dropX, dropY, dropCorner, inWallRecess: false);
  }

  private bool DropHeldChampionItemAt(int dropX, int dropY, string dropCorner, bool inWallRecess)
  {
    if (previewHeldChampionItemIndex < 0
        || string.IsNullOrEmpty(previewHeldChampionName))
    {
      Debug.LogError("CHAMPION FLOOR DROP BLOCKED: missing held champion identity."
          + " No item state changed.");
      return true;
    }
    HeroDefinition hero = HeroDatabase.GetByName(previewHeldChampionName);
    if (hero == null || hero.StartingItems == null
        || previewHeldChampionItemIndex >= hero.StartingItems.Count)
    {
      Debug.LogError("CHAMPION FLOOR DROP: invalid held champion item identity; item remains on cursor.");
      return true;
    }
    string itemName = GetChampionStartingItemName(
        hero.StartingItems[previewHeldChampionItemIndex]);
    // Only registered world art is eligible. F1 placement validation below
    // independently rejects types without verified screen coordinates.
    GroundArtworkEntry artwork = GetRegisteredGroundArtwork(GetChampionItemArtworkType(previewHeldChampionName, previewHeldChampionItemIndex, itemName));
    if (artwork == null)
    {
      LogMissingArtworkCyan("CHAMPION FLOOR DROP: no unique registered ground artwork for '"
          + itemName + "'; item remains on cursor. No fallback.");
      return true;
    }
    // Validate texture before transferring anything out of the cursor.
    var floorItem = new FloorItemPlacement
    {
      level = previewDungeonLevel,
      type = itemName,
      x = dropX,
      y = dropY,
      cell = dropCorner,
      inWallRecess = inWallRecess
    };
    ItemInstance droppedInstance = EnsureChampionItemInstance(
        previewHeldChampionName, previewHeldChampionItemIndex,
        itemName, previewHeldChampionSourceSlot);
    if (droppedInstance == null) return true;
    string id = droppedInstance.InstanceId;
    if (previewMovedFloorItems.ContainsKey(id)
        || previewChampionFloorIds.ContainsKey(id))
    {
      Debug.LogError("CHAMPION FLOOR DROP: duplicate instance ID; item remains on cursor.");
      return true;
    }
    floorItem.instanceId = id;
    if (GetFloorItemTexture(floorItem) == null) return true;
    previewChampionFloorIds.Add(id, new ChampionFloorIdentity
    {
      heroName = previewHeldChampionName,
      itemIndex = previewHeldChampionItemIndex,
      previousSlot = previewHeldChampionSourceSlot
    });
    previewMovedFloorItems.Add(id, floorItem);
    previewMovedFloorItemOrder.Add(id);
    MoveItemInstance(droppedInstance, "Floor", level: previewDungeonLevel,
        tileX: dropX, tileY: dropY, corner: dropCorner);
    previewHeldChampionName = null;
    previewHeldChampionItemIndex = -1;
    previewHeldChampionCursor = null;
    previewHeldChampionSourceSlot = new Vector2Int(-1, -1);
    HideHeldItemPointerOverlay();
    Cursor.SetCursor(null, Vector2.zero, CursorMode.Auto);
    RefreshEditModePreview();
    return true;
  }

  private static int WaterContainerCapacity(string itemType)
  {
    switch (NormalizeChampionAssetKey(itemType))
    {
      case "WATERSKIN":
      case "WATERSKINFULL":
      case "WATERSKINEMPTY": return 3;
      case "POTIONEMPTY":
      case "EMPTYFLASK":
      case "EMPTYPOTIONFLASK":
      case "EMPTYPOTION":
      case "WATERFLASK": return 1;
      default: return 0;
    }
  }

  private static int GetWaterServings(ItemInstance item)
  {
    if (item.WaterServings >= 0) return item.WaterServings;
    switch (NormalizeChampionAssetKey(item.ItemType))
    {
      case "WATERSKIN":
      case "WATERSKINFULL": return 3;
      case "WATERFLASK": return 1;
      default: return 0;
    }
  }

  private static string WaterContainerArtworkType(int capacity, int servings)
  {
    if (capacity == 3) return servings > 0 ? "Waterskin Full" : "Waterskin Empty";
    return servings > 0 ? "Water Flask" : "Potion Empty";
  }

  private string GetChampionItemArtworkType(string hero, int itemIndex, string authoredType)
  {
    previewChampionItemInstanceIds.TryGetValue(ChampionItemSourceKey(hero, itemIndex), out string id);
    return GetPhysicalItemArtworkType(id, authoredType);
  }

  private bool TryGetHeldWaterContainer(out ItemInstance item, out bool fromChampion, out int capacity)
  {
    fromChampion = previewHeldChampionCursor != null;
    string id = previewFloorPickupCompleted ? previewHeldFloorItemId : null;
    if (fromChampion)
      previewChampionItemInstanceIds.TryGetValue(ChampionItemSourceKey(
          previewHeldChampionName, previewHeldChampionItemIndex), out id);
    item = null;
    capacity = 0;
    if (string.IsNullOrEmpty(id) || !previewItemInstances.TryGetValue(id, out item)
        || item.Location != "Cursor") return false;
    capacity = WaterContainerCapacity(item.ItemType);
    return capacity != 0;
  }

  private bool TrySetHeldWaterServings(ItemInstance item, bool fromChampion, int capacity, int servings)
  {
    Texture2D texture = GetChampionInventoryItemTexture(WaterContainerArtworkType(capacity, servings));
    if (texture == null || !texture.isReadable || texture.width != 16 || texture.height != 16)
      return false;
    item.WaterServings = servings;
    if (fromChampion) previewHeldChampionCursor = texture;
    else previewHeldFloorItemCursor = texture;
    return true;
  }

  private bool TryDrinkHeldWater()
  {
    if (!TryGetHeldWaterContainer(out ItemInstance item, out bool fromChampion, out int capacity))
      return false;
    int servings = GetWaterServings(item);
    double now = EditorApplication.timeSinceStartup;
    if (servings == 0 || now < nextWaterDrinkTime || string.IsNullOrEmpty(championSheetName))
      return true;
    AudioClip swallow = AssetDatabase.LoadAssetAtPath<AudioClip>(WaterDrinkSoundPath);
    if (swallow == null)
    {
      LogMissingArtworkCyan("DRINK: missing audio " + WaterDrinkSoundPath + ".");
      return true;
    }
    if (!TrySetHeldWaterServings(item, fromChampion, capacity, servings - 1)) return true;

    previewChampionWater[championSheetName] = Mathf.Min(ChampionMaximumWater,
        GetChampionWater(championSheetName) + ContainerWaterPerDrink);
    championEatAnimationStarted = now;
    championEatAnimationDurationSeconds = System.Math.Max(0.01, swallow.length);
    nextWaterDrinkTime = now + System.Math.Max(WaterDrinkCooldownSeconds, championEatAnimationDurationSeconds);
    PlayEditorPreviewClip(swallow);
    PresentEditModePreviewToGameView();
    return true;
  }
}
