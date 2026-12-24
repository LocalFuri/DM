using System.Collections.Generic;
using DM.Champions;
using DM.Heroes;
using UnityEditor;
using UnityEngine;

// Part of ViewportLayoutEditor (partial class). Tools > Next Test Weapon
// (testing tool, owner 2026-12-24): puts the next of the 46 DOS weapon types
// into the leader's action hand (right hand on screen) and reports in the
// Console which actions the menu shows and which still need more skill. It only
// ever removes weapons it created itself.
public partial class ViewportLayoutEditor
{
  private const string TestWeaponIdPrefix = "test-weapon:";
  private const int DosWeaponTypeCount = 46;
  private static int previewTestWeaponType = -1;

  private static readonly string[] DosSkillNames =
  {
    "Fighter", "Ninja", "Priest", "Wizard", "Swing", "Thrust", "Club", "Parry",
    "Steal", "Fight", "Throw", "Shoot", "Identify", "Heal", "Influence", "Defend",
    "Fire", "Air", "Earth", "Water"
  };

  [MenuItem("Tools/Next Test Weapon &w", false, 134)]
  private static void NextTestWeaponMenu()
  {
    foreach (ViewportLayoutEditor window in Resources.FindObjectsOfTypeAll<ViewportLayoutEditor>())
    {
      window.GiveNextTestWeapon();
      return;
    }
    ShowInfo("TEST WEAPON: open ViewEdit first");
  }

  [MenuItem("Tools/Next Test Weapon &w", true, 134)]
  private static bool CanNextTestWeaponMenu() => !Application.isPlaying;

  private void GiveNextTestWeapon()
  {
    HeroDefinition hero = GetResurrectedPartyChampion(partyLeaderIndex);
    if (hero == null)
    {
      ReportTestWeaponProblem("resurrect a champion first");
      return;
    }
    var hand = new Vector2Int(ChampionSheetRightHandX, ChampionSheetRightHandY);
    SlotItem held = GetChampionSlotItem(hero, hand.x, hand.y);
    bool testWeaponHeld = held.World != null
        && held.World.itemId.StartsWith(TestWeaponIdPrefix, System.StringComparison.Ordinal);
    if (!testWeaponHeld && !IsChampionHandEmpty(hero.Name, hand.x, hand.y))
    {
      ReportTestWeaponProblem("empty " + hero.Name + "'s right hand first");
      return;
    }

    int type = (previewTestWeaponType + 1) % DosWeaponTypeCount;
    string name = DungeonOriginalItemLoader.DecodeFloorItemName("Weapon", type);
    string id = TestWeaponIdPrefix + (++previewItemInstanceSerial);
    ItemInstance instance = EnsureWorldItemInstance(id, name, "ChampionSlot",
        previewDungeonLevel, -1, -1, null);
    if (instance == null) return;
    if (name == "Torch")
    {
      instance.HasTorchState = true;
      instance.RemainingFuel = 15;
    }
    if (testWeaponHeld)
    {
      string oldId = held.World.itemId;
      itemState.TakeWorldItem(oldId);
      previewItemInstances.Remove(oldId);
    }
    MoveItemInstance(instance, "ChampionSlot", hero.Name, hand.x, hand.y);
    itemState.PlaceWorldItem(id, hero.Name, hand, new FloorItemPlacement {
      level = previewDungeonLevel, type = name, x = previewX, y = previewY,
      cell = string.Empty, instanceId = id
    });
    previewTestWeaponType = type;
    // Ready to click at once: close an open menu and end a running cooldown.
    previewActingChampionSlot = -1;
    previewActionDisabledUntil.Remove(hero.Name);

    ReportTestWeapon(hero, type, name);
    RefreshEditModePreview();
    Repaint();
  }

  private void ReportTestWeapon(HeroDefinition hero, int type, string name)
  {
    string title = "TEST WEAPON " + (type + 1) + "/" + DosWeaponTypeCount + ": " + name;
    string[] shown = GetPreviewActionMenuActions(hero);
    var locked = new List<string>();
    if (PreviewWeaponActionMenus.TryGetValue(NormalizeChampionAssetKey(name), out string[] all))
      for (int row = 0; row < all.Length; row++)
      {
        if (shown != null && System.Array.IndexOf(shown, all[row]) >= 0) continue;
        int skill = PreviewActionSkill[all[row]];
        int needed = GetPreviewActionMinimumMastery(all, row);
        locked.Add(all[row] + " (" + DosSkillNames[skill] + " "
            + ChampionRules.RankName(needed - 1) + ")");
      }
    Debug.Log(title + ". " + hero.Name + " sees: "
        + (shown == null ? "no menu" : string.Join(", ", shown))
        + (locked.Count == 0 ? "" : ". Needs more skill: " + string.Join(", ", locked)) + ".");
    ShowInfo(title);
  }

  private static void ReportTestWeaponProblem(string problem)
  {
    Debug.LogWarning("TEST WEAPON: " + problem + ".");
    ShowInfo("TEST WEAPON: " + problem);
  }
}
