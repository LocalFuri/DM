using UnityEditor;
using UnityEngine;

// Part of ViewportLayoutEditor (partial class). Tools > Wizard: sets the wizard
// class level (0-15) of every champion, to compare DOS and Unity spells at the
// same level. Added 2026-12-15 (owner request). Fighter, ninja and priest are
// not affected. "Real skills" switches the override off. Not stored: a script
// reload switches it off, like Raise Skills.
public partial class ViewportLayoutEditor
{
  // -1 = off (real skills, or Raise Skills). 0-15 = wizard class level.
  private static int previewWizardLevel = -1;

  private static void SetWizardLevel(int level)
  {
    previewWizardLevel = level;
    string message = level < 0
        ? "WIZARD: REAL SKILLS"
        : "WIZARD LEVEL " + level + (level > 0 ? " " + DM.Champions.ChampionRules.RankName(level) : " (NONE)");
    Debug.Log(message + ".");
    ShowInfo(message);
    foreach (ViewportLayoutEditor window in Resources.FindObjectsOfTypeAll<ViewportLayoutEditor>())
    {
      window.RefreshEditModePreview();
      window.Repaint();
    }
  }

  private static void CheckWizardMenu(string path, int level)
  {
    Menu.SetChecked(path, previewWizardLevel == level);
  }

  [MenuItem("Tools/Wizard/Real skills", false, 140)]
  private static void WizardLevelReal() { SetWizardLevel(-1); }
  [MenuItem("Tools/Wizard/Real skills", true, 140)]
  private static bool WizardLevelRealValidate() { CheckWizardMenu("Tools/Wizard/Real skills", -1); return true; }

  [MenuItem("Tools/Wizard/0 - None", false, 141)]
  private static void WizardLevel0() { SetWizardLevel(0); }
  [MenuItem("Tools/Wizard/0 - None", true, 141)]
  private static bool WizardLevel0Validate() { CheckWizardMenu("Tools/Wizard/0 - None", 0); return true; }

  [MenuItem("Tools/Wizard/1 - Neophyte", false, 142)]
  private static void WizardLevel1() { SetWizardLevel(1); }
  [MenuItem("Tools/Wizard/1 - Neophyte", true, 142)]
  private static bool WizardLevel1Validate() { CheckWizardMenu("Tools/Wizard/1 - Neophyte", 1); return true; }

  [MenuItem("Tools/Wizard/2 - Novice", false, 143)]
  private static void WizardLevel2() { SetWizardLevel(2); }
  [MenuItem("Tools/Wizard/2 - Novice", true, 143)]
  private static bool WizardLevel2Validate() { CheckWizardMenu("Tools/Wizard/2 - Novice", 2); return true; }

  [MenuItem("Tools/Wizard/3 - Apprentice", false, 144)]
  private static void WizardLevel3() { SetWizardLevel(3); }
  [MenuItem("Tools/Wizard/3 - Apprentice", true, 144)]
  private static bool WizardLevel3Validate() { CheckWizardMenu("Tools/Wizard/3 - Apprentice", 3); return true; }

  [MenuItem("Tools/Wizard/4 - Journeyman", false, 145)]
  private static void WizardLevel4() { SetWizardLevel(4); }
  [MenuItem("Tools/Wizard/4 - Journeyman", true, 145)]
  private static bool WizardLevel4Validate() { CheckWizardMenu("Tools/Wizard/4 - Journeyman", 4); return true; }

  [MenuItem("Tools/Wizard/5 - Craftsman", false, 146)]
  private static void WizardLevel5() { SetWizardLevel(5); }
  [MenuItem("Tools/Wizard/5 - Craftsman", true, 146)]
  private static bool WizardLevel5Validate() { CheckWizardMenu("Tools/Wizard/5 - Craftsman", 5); return true; }

  [MenuItem("Tools/Wizard/6 - Artisan", false, 147)]
  private static void WizardLevel6() { SetWizardLevel(6); }
  [MenuItem("Tools/Wizard/6 - Artisan", true, 147)]
  private static bool WizardLevel6Validate() { CheckWizardMenu("Tools/Wizard/6 - Artisan", 6); return true; }

  [MenuItem("Tools/Wizard/7 - Adept", false, 148)]
  private static void WizardLevel7() { SetWizardLevel(7); }
  [MenuItem("Tools/Wizard/7 - Adept", true, 148)]
  private static bool WizardLevel7Validate() { CheckWizardMenu("Tools/Wizard/7 - Adept", 7); return true; }

  [MenuItem("Tools/Wizard/8 - Expert", false, 149)]
  private static void WizardLevel8() { SetWizardLevel(8); }
  [MenuItem("Tools/Wizard/8 - Expert", true, 149)]
  private static bool WizardLevel8Validate() { CheckWizardMenu("Tools/Wizard/8 - Expert", 8); return true; }

  [MenuItem("Tools/Wizard/9 - Lo Master", false, 150)]
  private static void WizardLevel9() { SetWizardLevel(9); }
  [MenuItem("Tools/Wizard/9 - Lo Master", true, 150)]
  private static bool WizardLevel9Validate() { CheckWizardMenu("Tools/Wizard/9 - Lo Master", 9); return true; }

  [MenuItem("Tools/Wizard/10 - Um Master", false, 151)]
  private static void WizardLevel10() { SetWizardLevel(10); }
  [MenuItem("Tools/Wizard/10 - Um Master", true, 151)]
  private static bool WizardLevel10Validate() { CheckWizardMenu("Tools/Wizard/10 - Um Master", 10); return true; }

  [MenuItem("Tools/Wizard/11 - On Master", false, 152)]
  private static void WizardLevel11() { SetWizardLevel(11); }
  [MenuItem("Tools/Wizard/11 - On Master", true, 152)]
  private static bool WizardLevel11Validate() { CheckWizardMenu("Tools/Wizard/11 - On Master", 11); return true; }

  [MenuItem("Tools/Wizard/12 - Ee Master", false, 153)]
  private static void WizardLevel12() { SetWizardLevel(12); }
  [MenuItem("Tools/Wizard/12 - Ee Master", true, 153)]
  private static bool WizardLevel12Validate() { CheckWizardMenu("Tools/Wizard/12 - Ee Master", 12); return true; }

  [MenuItem("Tools/Wizard/13 - Pal Master", false, 154)]
  private static void WizardLevel13() { SetWizardLevel(13); }
  [MenuItem("Tools/Wizard/13 - Pal Master", true, 154)]
  private static bool WizardLevel13Validate() { CheckWizardMenu("Tools/Wizard/13 - Pal Master", 13); return true; }

  [MenuItem("Tools/Wizard/14 - Mon Master", false, 155)]
  private static void WizardLevel14() { SetWizardLevel(14); }
  [MenuItem("Tools/Wizard/14 - Mon Master", true, 155)]
  private static bool WizardLevel14Validate() { CheckWizardMenu("Tools/Wizard/14 - Mon Master", 14); return true; }

  [MenuItem("Tools/Wizard/15 - Archmaster", false, 156)]
  private static void WizardLevel15() { SetWizardLevel(15); }
  [MenuItem("Tools/Wizard/15 - Archmaster", true, 156)]
  private static bool WizardLevel15Validate() { CheckWizardMenu("Tools/Wizard/15 - Archmaster", 15); return true; }
}
