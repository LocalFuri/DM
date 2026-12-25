namespace DM.Champions
{
  // Extra maximum mana from items (owner 2026-12-25). The values are those in
  // the item table's notes. Weapons count in the action hand; the Moonstone
  // counts in the neck slot (ReDMCSB as remembered, unconfirmed). Keys are
  // names as ItemSlotRules.NormalizeChampionAssetKey writes them.
  public static class ItemManaRules
  {
    public static int ActionHandBonus(string key)
    {
      switch (key)
      {
        case "THECONDUIT":
        case "SERPENTSTAFF": return 16;
        case "STAFFOFMANAR":
        case "STAFFOFIRRA": return 10;
        case "SNAKESTAFF":
        case "CROSSOFNETA": return 8;
        case "DRAGONSPIT": return 7;
        case "TEOWAND": return 6;
        case "SCEPTREOFLYF": return 5;
        case "STAFFOFCLAWS":
        case "STAFFOFCLAWSFULL":
        case "STAFFOFCLAWSEMPTY":
        case "VORPALBLADE":
        case "YEWSTAFF": return 4;
        case "STAFF":
        case "THEINQUISITOR":
        case "DRAGONFANG": return 2;
        case "DELTA":
        case "SIDESPLITTER":
        case "WAND": return 1;
        default: return 0;
      }
    }

    public static int NeckBonus(string key) => key == "MOONSTONE" ? 3 : 0;
  }
}
