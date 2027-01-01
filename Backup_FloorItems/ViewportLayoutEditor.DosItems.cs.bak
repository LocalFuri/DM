using System.Collections.Generic;
using DM.Champions;
using DM.Dos;
using DM.Heroes;
using UnityEditor;
using UnityEngine;

// Part of ViewportLayoutEditor (partial class). Owner 2027-01-01: Copy DOS to
// Unity also copies what each champion carries and his place in the party.
// Items lying in the dungeon, a chest's contents and a scroll's text are not
// copied.
public partial class ViewportLayoutEditor
{
  // Sheet slot of each of the 30 DOS slots (see DosChampion.Items).
  private static Vector2Int DosSheetSlot(int dosSlot)
  {
    switch (dosSlot)
    {
      case 0: return new Vector2Int(ChampionSheetLeftHandX, ChampionSheetLeftHandY);
      case 1: return new Vector2Int(ChampionSheetRightHandX, ChampionSheetRightHandY);
      case 2: return new Vector2Int(33, 25);  // head
      case 3: return new Vector2Int(33, 45);  // torso
      case 4: return new Vector2Int(33, 65);  // legs
      case 5: return new Vector2Int(33, 85);  // feet
      case 6: return new Vector2Int(5, 89);   // pouch 2
      case 7: return new Vector2Int(78, 72);  // quiver 2
      case 8: return new Vector2Int(61, 89);  // quiver 3
      case 9: return new Vector2Int(78, 89);  // quiver 4
      case 10: return new Vector2Int(5, 32);  // neck
      case 11: return new Vector2Int(5, 72);  // pouch 1
      case 12: return new Vector2Int(61, 72); // quiver 1
      case 13: return new Vector2Int(65, 32); // first backpack place
      default: // 14-21 upper row, 22-29 lower row
        return new Vector2Int(82 + (dosSlot - 14) % 8 * ChampionSheetBackpackPitch,
            15 + (dosSlot - 14) / 8 * ChampionSheetBackpackPitch);
    }
  }

  public bool DosCopyMustWait => HasAnyItemOnCursor();

  // For the status rows of Tools > Copy DOS to Unity.
  public int DosRefUnityLightStage => previewDungeonLightStage;

  public int GetDosRefPlace(int slot) => partyFormationPositions[slot];

  public string DosRefUnityPosition => "LEVEL " + previewDungeonLevel + " - " + previewX + ","
      + previewY + " - " + previewFacing.ToString().ToUpperInvariant();

  // Empty: nothing in that place. dosSlot as in DosChampion.Items.
  public string GetDosRefItemName(int slot, int dosSlot)
  {
    HeroDefinition hero = GetResurrectedPartyChampion(slot);
    if (hero == null) return string.Empty;
    Vector2Int at = DosSheetSlot(dosSlot);
    return GetActionHandItemName(hero, at.x, at.y) ?? string.Empty;
  }

  public static bool SameDosRefItem(string first, string second) =>
      NormalizeChampionAssetKey(first) == NormalizeChampionAssetKey(second);

  // The D level (1-6) of the save, from its torches, Illumulets and spell
  // light. 0: not known.
  public int GetDosRefSavedLightStage(DosChampion[] champions)
  {
    if (champions.Length == 0) return 0;
    int multiplier = GetDosLevelExperienceMultiplier(champions[0].PartyLevel);
    if (multiplier < 0) return 0;
    if (multiplier == 0) return 1;
    var torches = new int[8];
    int light = champions[0].MagicLight;
    for (int i = 0; i < champions.Length && i < 4; i++)
    {
      DosItem[] items = champions[i].Items;
      if (items == null) return 0;
      for (int hand = 0; hand < 2; hand++) // action hand (1), then ready hand (0)
        if (items[1 - hand]?.Name == "Torch")
          torches[i * 2 + hand] = Mathf.Clamp(items[1 - hand].Charges, 0, 15);
      if (items[10]?.Name == "Illumulet") light += DosLightPowerToLightAmount[2];
    }
    return DosPaletteForLight(light + DosLightOfTorches(torches)) + 1;
  }

  // False: the items could not be read; nothing carried was changed.
  private bool CopyDosItemsAndPlaces(DosChampion[] champions)
  {
    var places = new int[] { -1, -1, -1, -1 };
    bool readable = true;
    for (int slot = 0; slot < 4; slot++)
    {
      HeroDefinition hero = GetResurrectedPartyChampion(slot);
      if (hero == null) continue;
      DosChampion dos = System.Array.Find(champions,
          c => string.Equals(c.Name, hero.Name, System.StringComparison.OrdinalIgnoreCase));
      if (dos == null) continue;
      places[slot] = dos.Position;
      if (dos.Items == null)
      {
        readable = false;
        continue;
      }
      EmptyCarriedItems(hero);
      for (int i = 0; i < dos.Items.Length; i++)
        if (dos.Items[i] != null) GiveDosItem(hero, DosSheetSlot(i), dos.Items[i]);
    }

    // Slots without a DOS champion take the places nobody else has.
    var free = new List<int> { 0, 1, 2, 3 };
    foreach (int place in places) free.Remove(place);
    for (int slot = 0; slot < 4; slot++)
      if (places[slot] < 0 && free.Count > 0)
      {
        places[slot] = free[0];
        free.RemoveAt(0);
      }
    SetFormation(places);
    SaveItemSession();
    return readable;
  }

  private void SetFormation(int[] places)
  {
    if (places == null) return;
    for (int i = 0; i < partyFormationPositions.Length && i < places.Length; i++)
      partyFormationPositions[i] = places[i];
  }

  private void EmptyCarriedItems(HeroDefinition hero)
  {
    bool Owns(string owner) =>
        string.Equals(owner, hero.Name, System.StringComparison.OrdinalIgnoreCase);

    foreach (ItemInstance item in new List<ItemInstance>(previewItemInstances.Values))
    {
      if (item.Location != "ChampionSlot" || !Owns(item.OwnerChampion)) continue;
      MoveItemInstance(item, "Consumed");
      // Items of an earlier copy are not kept; Undo copy has its own record.
      if (!item.InstanceId.StartsWith("dos-item:", System.StringComparison.Ordinal)) continue;
      previewItemInstances.Remove(item.InstanceId);
      previewItemCharges.Remove(item.InstanceId);
      previewPotionPower?.Remove(item.InstanceId);
    }
    foreach (var pair in new List<KeyValuePair<string, WorldWeaponInHand>>(itemState.WorldItems))
      if (Owns(pair.Value.ownerHero)) itemState.TakeWorldItem(pair.Key);
    foreach (var pair in new List<KeyValuePair<string, ChampionReceivedItem>>(itemState.ReceivedItems))
      if (Owns(pair.Value.ownerHero)) itemState.TakeReceivedItem(pair.Key);
    if (hero.StartingItems != null)
      for (int i = 0; i < hero.StartingItems.Count; i++)
        itemState.TakeStartingItem(hero.Name, i);
    itemState.StartingItemSlots.Remove(hero.Name);
  }

  private void GiveDosItem(HeroDefinition hero, Vector2Int slot, DosItem item)
  {
    string id = "dos-item:" + (++previewItemInstanceSerial);
    ItemInstance instance = EnsureWorldItemInstance(id, item.Name, "Floor",
        previewDungeonLevel, previewX, previewY, "N");
    if (instance == null) return;
    itemState.PlaceWorldItem(id, hero.Name, slot, new FloorItemPlacement {
      level = previewDungeonLevel, type = item.Name, x = previewX,
      y = previewY, cell = "N", instanceId = id
    });
    MoveItemInstance(instance, "ChampionSlot", hero.Name, slot.x, slot.y);
    if (item.Name == "Torch")
    {
      instance.HasTorchState = true;
      instance.RemainingFuel = item.Charges;
      instance.IsBurning = item.Lit;
    }
    else if (item.Charges >= 0) previewItemCharges[id] = item.Charges;
    if (item.WaterServings >= 0) instance.WaterServings = item.WaterServings;
    if (item.PotionPower >= 0 && (item.Name.EndsWith(" Potion", System.StringComparison.Ordinal)
            || item.Name.EndsWith(" Bomb", System.StringComparison.Ordinal)))
    {
      previewPotionPower ??= new Dictionary<string, int>();
      previewPotionPower[id] = item.PotionPower;
    }
  }

  // For Undo copy: what the champions carry, as a text.
  private string CaptureDosCarried()
  {
    var saved = new SavedItemState();
    saved.CaptureCarried(itemState);
    foreach (var pair in previewItemCharges)
      saved.charges.Add(new SavedItemState.Number { key = pair.Key, value = pair.Value });
    if (previewPotionPower != null)
      foreach (var pair in previewPotionPower)
        saved.potionPowers.Add(new SavedItemState.Number { key = pair.Key, value = pair.Value });
    return JsonUtility.ToJson(saved);
  }

  private void RestoreDosCarried(string json)
  {
    if (string.IsNullOrEmpty(json)) return;
    var saved = JsonUtility.FromJson<SavedItemState>(json);
    saved.RestoreCarried(itemState);
    previewItemCharges.Clear();
    foreach (var n in saved.charges) previewItemCharges[n.key] = n.value;
    previewPotionPower = new Dictionary<string, int>();
    foreach (var n in saved.potionPowers) previewPotionPower[n.key] = n.value;
    SaveItemSession();
  }
}
