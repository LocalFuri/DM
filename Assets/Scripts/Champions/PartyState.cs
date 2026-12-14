using System;
using System.Collections.Generic;
using UnityEngine;
using DM.Heroes;

namespace DM.Champions
{
  // The runtime party: who is in it, what they carry and wear, and how long a
  // step takes. Plain C# apart from Vector2Int. Step delay follows
  // PartyMovementRules (Boots of Speed take 1 tick off the wearer).
  public sealed class PartyState
  {
    public const int MaximumMembers = 4;

    public readonly ChampionItemState Items = new ChampionItemState();
    public readonly ChampionLiveState Live = new ChampionLiveState();
    private readonly List<HeroDefinition> members = new List<HeroDefinition>();

    // Weight in tenths of a kilogram of a dungeon item, by name. The game
    // supplies it (the editor reads the item table); missing means 0.
    public Func<string, int> WorldItemWeightTenths = name => 0;
    // 0 none, 1 one leg wounded, 2 both. No wound system exists yet.
    public Func<HeroDefinition, int> LegInjury = hero => 0;
    public Action<string> LogError = message => Debug.LogError(message);

    public IReadOnlyList<HeroDefinition> Members => members;

    public bool Add(HeroDefinition hero)
    {
      if (hero == null || members.Count >= MaximumMembers
          || members.Contains(hero)) return false;
      members.Add(hero);
      return true;
    }

    public bool Remove(HeroDefinition hero) => members.Remove(hero);

    // Same key the editor uses for a starting item.
    public static string SourceKey(string heroName, int itemIndex) =>
        heroName + ":" + itemIndex;

    public bool IsAlive(HeroDefinition hero) =>
        !Live.Health.TryGetValue(hero.Name, out int health) || health > 0;

    // Default sheet slot of each starting item the sheet places by name.
    private static List<KeyValuePair<int, Vector2Int>> DefaultStartingSlots(
        HeroDefinition hero)
    {
      var slots = new List<KeyValuePair<int, Vector2Int>>();
      if (hero.StartingItems == null) return slots;
      bool hand = false, quiver = false;
      for (int i = 0; i < hero.StartingItems.Count; i++)
      {
        HeroStartingItem item = hero.StartingItems[i];
        if (item == null || string.IsNullOrEmpty(item.ObjectType)) continue;
        if (ItemSlotRules.TryGetChampionSheetEquipSlot(
                item.ObjectType, ref hand, ref quiver, out int x, out int y))
          slots.Add(new KeyValuePair<int, Vector2Int>(i, new Vector2Int(x, y)));
      }
      return slots;
    }

    // Name of the item on the champion's feet, or empty.
    public string FeetItemName(HeroDefinition hero)
    {
      var feet = new Vector2Int(ItemSlotRules.ChampionFeetSlotX,
          ItemSlotRules.ChampionFeetSlotY);
      SlotItem slot = Items.ItemAt(hero.Name, feet, DefaultStartingSlots(hero));
      if (slot.World != null) return slot.World.originalFloor?.type ?? string.Empty;
      if (slot.Received != null)
      {
        HeroDefinition source = HeroDatabase.GetByName(slot.Received.sourceHero);
        int index = slot.Received.sourceIndex;
        return source?.StartingItems != null && index >= 0
            && index < source.StartingItems.Count
            ? source.StartingItems[index].ObjectType : string.Empty;
      }
      if (slot.StartingIndex >= 0 && hero.StartingItems != null
          && slot.StartingIndex < hero.StartingItems.Count)
        return hero.StartingItems[slot.StartingIndex].ObjectType;
      return string.Empty;
    }

    public bool WearsBootsOfSpeed(HeroDefinition hero) =>
        ItemSlotRules.NormalizeChampionAssetKey(FeetItemName(hero))
            == "BOOTSOFSPEED";

    private int StrengthOf(HeroDefinition hero)
    {
      Live.AttributeBonus.TryGetValue((hero.Name, ChampionAttribute.Strength),
          out int bonus);
      return hero.Attributes.Strength + bonus;
    }

    public int StepDelay(HeroDefinition hero)
    {
      int maxStamina = hero.Resources.Stamina;
      int stamina = Live.Stamina.TryGetValue(hero.Name, out int current)
          ? current : maxStamina;
      int maxLoad = ChampionRules.MaximumLoadTenths(
          StrengthOf(hero), stamina, maxStamina);
      int load = Items.CurrentLoadTenths(hero, SourceKey,
          WorldItemWeightTenths, LogError);
      return PartyMovementRules.StepDelay(load, maxLoad, LegInjury(hero),
          WearsBootsOfSpeed(hero));
    }

    // Ticks the party waits after a step: its slowest living champion.
    public int StepDelayTicks()
    {
      var delays = new List<int>();
      foreach (HeroDefinition hero in members)
        if (IsAlive(hero)) delays.Add(StepDelay(hero));
      return PartyMovementRules.PartyStepDelay(delays.ToArray());
    }
  }
}
