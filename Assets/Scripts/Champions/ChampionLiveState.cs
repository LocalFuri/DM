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

    // ---------------------------------------------------------------- timers

    private enum TimerKind { Poison, AttributeBoost, Shield }

    private sealed class Timer
    {
      internal long dueTick;
      internal TimerKind kind;
      internal string champion;
      internal int value; // poison strength, attribute or shield amount
    }

    private readonly List<Timer> timers = new List<Timer>();

    private void AddTimer(TimerKind kind, string champion, int value, long dueTick)
    {
      timers.Add(new Timer
        { kind = kind, champion = champion, value = value, dueTick = dueTick });
    }

    // Runs what is due at this game tick. True when a value changed.
    public bool RunDueTimers(long tick, System.Func<string, int> maximumHealth)
    {
      bool changed = false;
      for (int i = 0; i < timers.Count; i++)
      {
        Timer timer = timers[i];
        if (timer.dueTick > tick) continue;
        timers.RemoveAt(i--);
        switch (timer.kind)
        {
          case TimerKind.Poison:
            changed |= PoisonStep(timer.champion, timer.value,
                maximumHealth(timer.champion), tick);
            break;
          case TimerKind.AttributeBoost:
            changed |= DropAttributeBoost(timer.champion, (ChampionAttribute)timer.value, tick);
            break;
          case TimerKind.Shield:
            Shield[timer.champion] -= timer.value;
            changed = true;
            break;
        }
      }
      return changed;
    }

    // ---------------------------------------------------------------- poison

    // CSBwin PoisonCharacter: damage max(1, strength / 64), strength drops by 1,
    // repeats every 36 ticks. Poisonings run side by side. There is no champion
    // death yet, so health stops at 1.
    public bool PoisonStep(string champion, int strength, int maximumHealth, long tick)
    {
      if (strength <= 0) return false;
      int health = Health.TryGetValue(champion, out int stored)
          ? System.Math.Max(0, System.Math.Min(stored, maximumHealth)) : maximumHealth;
      if (health <= 0) return false;
      Health[champion] = System.Math.Max(1, health - PotionRules.PoisonDamage(strength));
      Poisoned.Add(champion);
      if (strength > 1)
        AddTimer(TimerKind.Poison, champion, strength - 1, tick + PotionRules.PoisonIntervalTicks);
      else if (PoisonStrength(champion) == 0)
        Poisoned.Remove(champion);
      return true;
    }

    private static bool IsPoisonOf(Timer timer, string champion)
    {
      return timer.kind == TimerKind.Poison
          && string.Equals(timer.champion, champion, System.StringComparison.OrdinalIgnoreCase);
    }

    public int PoisonStrength(string champion)
    {
      int total = 0;
      foreach (Timer timer in timers)
        if (IsPoisonOf(timer, champion)) total += timer.value;
      return total;
    }

    // Returns the poison strength still left after a partial cure.
    public int ReducePoison(string champion, int amount)
    {
      for (int i = timers.Count - 1; i >= 0 && amount > 0; i--)
      {
        Timer timer = timers[i];
        if (!IsPoisonOf(timer, champion)) continue;
        int taken = System.Math.Min(amount, timer.value);
        timer.value -= taken;
        amount -= taken;
        if (timer.value == 0) timers.RemoveAt(i);
      }
      int left = PoisonStrength(champion);
      if (left == 0) Poisoned.Remove(champion);
      return left;
    }

    public bool CurePoison(string champion)
    {
      timers.RemoveAll(timer => IsPoisonOf(timer, champion));
      return Poisoned.Remove(champion);
    }

    // ---------------------------------------------------------------- boosts

    // Returns the new current value. One drop timer per boosted attribute.
    public int BoostAttribute(string champion, ChampionAttribute attribute, int baseValue,
        int amount, long tick)
    {
      var key = (champion, attribute);
      bool running = AttributeBonus.TryGetValue(key, out int bonus);
      int current = PotionRules.BoostedAttribute(baseValue + bonus, amount);
      AttributeBonus[key] = current - baseValue;
      if (!running)
        AddTimer(TimerKind.AttributeBoost, champion, (int)attribute,
            tick + PotionRules.AttributeDropTicks);
      return current;
    }

    private bool DropAttributeBoost(string champion, ChampionAttribute attribute, long tick)
    {
      var key = (champion, attribute);
      if (!AttributeBonus.TryGetValue(key, out int bonus)) return false;
      if (bonus > 1)
      {
        AttributeBonus[key] = bonus - 1;
        AddTimer(TimerKind.AttributeBoost, champion, (int)attribute,
            tick + PotionRules.AttributeDropTicks);
      }
      else AttributeBonus.Remove(key);
      return true;
    }

    public void ClearAttributeBoosts(string champion)
    {
      foreach (ChampionAttribute attribute in System.Enum.GetValues(typeof(ChampionAttribute)))
        AttributeBonus.Remove((champion, attribute));
      timers.RemoveAll(timer =>
          timer.kind == TimerKind.AttributeBoost && timer.champion == champion);
    }

    // ---------------------------------------------------------------- shield

    // Ya potion. Returns the amount gained; it lasts gain * gain ticks.
    public int DrinkShield(string champion, int power, long tick)
    {
      Shield.TryGetValue(champion, out int shield);
      int gain = PotionRules.ShieldGain(power, shield);
      Shield[champion] = shield + gain;
      AddTimer(TimerKind.Shield, champion, gain, tick + (long)gain * gain);
      return gain;
    }

    private static Dictionary<string, int> NewByName()
    {
      return new Dictionary<string, int>(System.StringComparer.OrdinalIgnoreCase);
    }
  }
}
