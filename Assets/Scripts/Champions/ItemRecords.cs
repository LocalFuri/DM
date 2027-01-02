using UnityEngine;

namespace DM.Champions
{
  // Item records, shared by the editor preview and the future game.
  // Generic runtime identity shared by champion equipment, floor items and torches.
  // A transfer changes only Location; InstanceId and mutable state survive.
  // SourceChampion/SourceIndex are historical provenance, NOT current ownership.
  [System.Serializable]
  public sealed class ItemInstance
  {
    public string InstanceId;
    public string ItemType;
    public string Location; // ChampionSlot, Cursor, Floor, Holder, Flight, Chest
    public string ContainerId; // Chest: instance ID of the chest; SlotX is the place
    public string OwnerChampion;
    public int SlotX = -1, SlotY = -1;
    public int Level = -1, TileX = -1, TileY = -1;
    public string FloorCorner;
    public string SourceChampion;
    public int SourceIndex = -1;
    // Torch fuel is per physical instance.  Starting torches receive the
    // original full charge once; moving a torch never reinitializes it.
    public bool HasTorchState;
    public bool IsBurning;
    public int RemainingFuel;
    public int WaterServings = -1; // Negative means use the authored container state.
  }

  // Cross-champion ownership of existing physical item identities.
  public sealed class ChampionReceivedItem
  {
    public string sourceHero;
    public int sourceIndex;
    public string ownerHero;
    public Vector2Int slot;
  }

  // World-origin weapons use the SAME physical instance ID in a champion hand.
  // Their original floor placement is retained only for later cursor/drop logic.
  public sealed class WorldWeaponInHand
  {
    public string itemId;
    public string ownerHero;
    public Vector2Int slot;
    public FloorItemPlacement originalFloor;
  }

  [System.Serializable]
  public sealed class FloorItemPlacement
  {
    public int level;
    public string type;
    public int x;
    public int y;
    public string cell;
    public string instanceId;
    public bool inWallRecess;
  }
}
