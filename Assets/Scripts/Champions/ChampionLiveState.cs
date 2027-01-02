using System.Collections.Generic;

namespace DM.Champions
{
  public enum ChampionAttribute { Strength, Dexterity, Wisdom, Vitality }

  // Live values of the champions, by champion name. Plain C# for editor and
  // build. A missing entry means full (health, stamina, mana) or none.
  // Capture and Restore below put them into a save slot.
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
    // DOS temporary experience per champion and skill 0-19: counts for the
    // mastery and drops by 1 every ExperienceRules.TemporaryDecayTicks.
    public readonly Dictionary<(string, int), int> TemporaryExperience =
        new Dictionary<(string, int), int>();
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

    // ---------------------------------------------------------------- experience

    public int GetTemporaryExperience(string champion, int skill)
    {
      return TemporaryExperience.TryGetValue((champion, skill), out int value) ? value : 0;
    }

    public void AddTemporaryExperience(string champion, int skill, int experience)
    {
      int current = GetTemporaryExperience(champion, skill);
      int gain = ExperienceRules.TemporaryGain(current, experience);
      if (gain > 0) TemporaryExperience[(champion, skill)] = current + gain;
    }

    public void DecayTemporaryExperience()
    {
      foreach (var key in new List<(string, int)>(TemporaryExperience.Keys))
        if (TemporaryExperience[key] > 1) TemporaryExperience[key]--;
        else TemporaryExperience.Remove(key);
    }

    public void ClearTemporaryExperience(string champion)
    {
      for (int skill = 0; skill < 20; skill++) TemporaryExperience.Remove((champion, skill));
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

    // ---------------------------------------------------------------- DOS copy

    // Copy DOS to Unity: poison and shield are replaced by those of the save.
    public void ClearPoisonAndShield(string champion)
    {
      CurePoison(champion);
      Shield.Remove(champion);
      timers.RemoveAll(timer => timer.kind == TimerKind.Shield
          && string.Equals(timer.champion, champion, System.StringComparison.OrdinalIgnoreCase));
    }

    // A poisoning already under way: its next damage is due at dueTick.
    public void AddRunningPoison(string champion, int strength, long dueTick)
    {
      if (strength <= 0) return;
      Poisoned.Add(champion);
      AddTimer(TimerKind.Poison, champion, strength, dueTick);
    }

    public void AddRunningShield(string champion, int amount, long dueTick)
    {
      Shield.TryGetValue(champion, out int shield);
      Shield[champion] = shield + amount;
      AddTimer(TimerKind.Shield, champion, amount, dueTick);
    }

    // ---------------------------------------------------------------- save game

    [System.Serializable] public struct Value { public string name; public int value; }
    [System.Serializable] public struct Boost { public string name; public int attribute, value; }
    [System.Serializable] public struct SavedTimer
    {
      public int kind;
      public string champion;
      public int value;
      public long ticksLeft;
    }

    [System.Serializable] public sealed class Snapshot
    {
      public List<Value> health = new List<Value>(), stamina = new List<Value>(),
          mana = new List<Value>(), food = new List<Value>(), water = new List<Value>(),
          shield = new List<Value>();
      public List<string> poisoned = new List<string>();
      public List<Boost> boosts = new List<Boost>();
      public List<SavedTimer> timers = new List<SavedTimer>();
      public List<Boost> temporary = new List<Boost>(); // attribute = skill
    }

    public Snapshot Capture(long tick)
    {
      var saved = new Snapshot();
      void Copy(Dictionary<string, int> from, List<Value> to)
      {
        foreach (var pair in from) to.Add(new Value { name = pair.Key, value = pair.Value });
      }
      Copy(Health, saved.health);
      Copy(Stamina, saved.stamina);
      Copy(Mana, saved.mana);
      Copy(Food, saved.food);
      Copy(Water, saved.water);
      Copy(Shield, saved.shield);
      saved.poisoned.AddRange(Poisoned);
      foreach (var pair in AttributeBonus)
        saved.boosts.Add(new Boost
          { name = pair.Key.Item1, attribute = (int)pair.Key.Item2, value = pair.Value });
      foreach (var pair in TemporaryExperience)
        saved.temporary.Add(new Boost
          { name = pair.Key.Item1, attribute = pair.Key.Item2, value = pair.Value });
      foreach (Timer timer in timers)
        saved.timers.Add(new SavedTimer
        {
          kind = (int)timer.kind, champion = timer.champion, value = timer.value,
          ticksLeft = timer.dueTick - tick
        });
      return saved;
    }

    public void Restore(Snapshot saved, long tick)
    {
      void Copy(List<Value> from, Dictionary<string, int> to)
      {
        to.Clear();
        foreach (Value entry in from) to[entry.name] = entry.value;
      }
      Copy(saved.health, Health);
      Copy(saved.stamina, Stamina);
      Copy(saved.mana, Mana);
      Copy(saved.food, Food);
      Copy(saved.water, Water);
      Copy(saved.shield, Shield);
      Poisoned.Clear();
      foreach (string name in saved.poisoned) Poisoned.Add(name);
      AttributeBonus.Clear();
      foreach (Boost boost in saved.boosts)
        AttributeBonus[(boost.name, (ChampionAttribute)boost.attribute)] = boost.value;
      TemporaryExperience.Clear();
      foreach (Boost entry in saved.temporary)
        TemporaryExperience[(entry.name, entry.attribute)] = entry.value;
      timers.Clear();
      foreach (SavedTimer timer in saved.timers)
        AddTimer((TimerKind)timer.kind, timer.champion, timer.value, tick + timer.ticksLeft);
    }

    private static Dictionary<string, int> NewByName()
    {
      return new Dictionary<string, int>(System.StringComparer.OrdinalIgnoreCase);
    }
  }
}
