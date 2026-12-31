using System.Collections.Generic;
using DM.Heroes;
using PreviewAttribute = DM.Champions.ChampionAttribute;
using UnityEditor;

// Part of ViewportLayoutEditor (partial class). Owner 2026-12-31: when a
// champion puts on the Cloak of Night, the raised Dexterity shows green for
// 30 seconds. Game time. Not stored over a script reload.
public partial class ViewportLayoutEditor
{
  private const double CloakGreenSeconds = 30.0;

  // Champion name -> whether the cloak was worn, and when the green ends.
  private static readonly Dictionary<string, (bool worn, double end)> s_cloakStates =
      new Dictionary<string, (bool, double)>();

  private int WornItemAttributeBonus(HeroDefinition hero, PreviewAttribute attribute)
  {
    if (attribute != PreviewAttribute.Dexterity) return 0;
    return DM.Champions.ItemAttributeRules.WornDexterityBonus(
        NormalizeChampionAssetKey(GetActionHandItemName(hero, 5, 32)),    // neck
        NormalizeChampionAssetKey(GetActionHandItemName(hero, 33, 45)));  // torso
  }

  private bool IsWornItemBonusNew(HeroDefinition hero) =>
      s_cloakStates.TryGetValue(NormalizeChampionAssetKey(hero.Name), out var state)
      && state.worn && GameTime < state.end;

  // Called before each redraw. The first look at a champion only records the
  // state, so a cloak he already wears does not turn green.
  private void NoteWornItemBonuses()
  {
    for (int slot = 0; slot < 4; slot++)
    {
      HeroDefinition hero = GetResurrectedPartyChampion(slot);
      if (hero == null) continue;
      string key = NormalizeChampionAssetKey(hero.Name);
      bool worn = WornItemAttributeBonus(hero, PreviewAttribute.Dexterity) > 0;
      bool known = s_cloakStates.TryGetValue(key, out var state);
      if (known && state.worn == worn) continue;
      double end = known && worn ? GameTime + CloakGreenSeconds : 0.0;
      s_cloakStates[key] = (worn, end);
      if (end > 0.0)
      {
        // Tells the player what the item changes (owner 2026-12-31).
        ShowDosMessageAreaLine(GetPreviewChampionDisplayName(hero.Name).ToUpperInvariant()
            + " DEXTERITY +" + WornItemAttributeBonus(hero, PreviewAttribute.Dexterity),
            GetDosChampionColor(slot));
        EditorApplication.update -= UpdateWornItemGreen;
        EditorApplication.update += UpdateWornItemGreen;
      }
    }
  }

  // Redraws once when the 30 seconds run out.
  private void UpdateWornItemGreen()
  {
    if (this == null)
    {
      EditorApplication.update -= UpdateWornItemGreen;
      return;
    }

    var ended = new List<string>();
    bool running = false;
    foreach (var pair in s_cloakStates)
    {
      if (pair.Value.end <= 0.0) continue;
      if (GameTime >= pair.Value.end) ended.Add(pair.Key);
      else running = true;
    }
    foreach (string key in ended) s_cloakStates[key] = (s_cloakStates[key].worn, 0.0);
    if (!running) EditorApplication.update -= UpdateWornItemGreen;
    if (ended.Count == 0) return;
    PresentEditModePreviewToGameView();
    Repaint();
    RepaintGameViews();
  }
}
