using DM.Champions;
using DM.Heroes;
using PreviewAttribute = DM.Champions.ChampionAttribute;

// Part of ViewportLayoutEditor (partial class). Runs RecoveryRules for the party
// from the preview game clock. There is no sleeping in ViewEdit yet.
public partial class ViewportLayoutEditor
{
  [System.NonSerialized] private long previewLastPartyMoveTick;

  private void RecoverPreviewParty()
  {
    bool changed = false;
    for (int slot = 0; slot < 4; slot++)
    {
      HeroDefinition hero = GetResurrectedPartyChampion(slot);
      if (hero?.Resources == null || GetPreviewChampionHealth(hero) <= 0) continue;

      int health = GetPreviewChampionHealth(hero);
      int stamina = GetChampionStaminaTenths(hero);
      int mana = GetPreviewChampionMana(hero);
      var champion = new RecoveryRules.Champion
      {
        Health = health,
        MaximumHealth = GetPreviewChampionMaximumHealth(hero),
        Stamina = stamina,
        MaximumStamina = GetPreviewChampionMaximumStamina(hero),
        Mana = mana,
        MaximumMana = GetPreviewChampionMaximumMana(hero),
        Food = GetOrInitializeChampionFood(hero.Name),
        Water = GetChampionWater(hero.Name),
        Wisdom = GetPreviewChampionAttribute(hero, PreviewAttribute.Wisdom),
        Vitality = GetPreviewChampionAttribute(hero, PreviewAttribute.Vitality),
        MagicMastery = GetDosSkillMastery(hero, 2) + GetDosSkillMastery(hero, 3),
        EkkhardCross = NormalizeChampionAssetKey(
            GetActionHandItemName(hero, 5, 32)) == "EKKHARDCROSS" // neck slot
      };
      int food = champion.Food, water = champion.Water;
      RecoveryRules.Update(champion, previewGameTick, false,
          previewGameTick - previewLastPartyMoveTick);

      // A value without a stored entry means full: store only what changed.
      if (champion.Health != health) previewChampionHealth[hero.Name] = champion.Health;
      if (champion.Stamina != stamina) previewChampionStamina[hero.Name] = champion.Stamina;
      if (champion.Mana != mana) previewChampionMana[hero.Name] = champion.Mana;
      previewChampionFood[hero.Name] = champion.Food;
      previewChampionWater[hero.Name] = champion.Water;
      changed |= champion.Health != health || champion.Stamina != stamina
          || champion.Mana != mana || champion.Food != food || champion.Water != water;
    }
    if (!changed) return;
    PresentEditModePreviewToGameView();
    Repaint();
  }
}
