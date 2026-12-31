namespace DM.Champions
{
  // Extra attribute points from worn items. Keys are names as
  // ItemSlotRules.NormalizeChampionAssetKey writes them.
  public static class ItemAttributeRules
  {
    // Cloak of Night: Dexterity +8, worn on the neck or torso.
    public static int WornDexterityBonus(string neckKey, string torsoKey) =>
        neckKey == "CLOAKOFNIGHT" || torsoKey == "CLOAKOFNIGHT" ? 8 : 0;
  }
}
