using System.Collections.Generic;

namespace DM.Champions
{
  public enum ChampionAttribute { Strength, Dexterity, Wisdom, Vitality }

  // Live values of the champions, by champion name. Plain C# for editor and
  // build. A missing entry means full (health, stamina, mana) or none.
  // Not saved yet.
  public sealed class ChampionLiveState
  {
    public readonly Dictionary<string, int> Health = NewByName();
    public readonly Dictionary<string, int> Stamina = NewByName(); // tenths
    public readonly Dictionary<string, int> Mana = NewByName();
    public readonly Dictionary<string, int> Food = NewByName();
    public readonly Dictionary<string, int> Water = NewByName();
    public readonly HashSet<string> Poisoned =
        new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);
    // Current attribute above the champion's own value (potions).
    public readonly Dictionary<(string, ChampionAttribute), int> AttributeBonus =
        new Dictionary<(string, ChampionAttribute), int>();
    // Ya potion shield.
    public readonly Dictionary<string, int> Shield = new Dictionary<string, int>();

    private static Dictionary<string, int> NewByName()
    {
      return new Dictionary<string, int>(System.StringComparer.OrdinalIgnoreCase);
    }
  }
}
