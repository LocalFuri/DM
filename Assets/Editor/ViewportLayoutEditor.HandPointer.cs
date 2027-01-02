using HeroDefinition = DM.Heroes.HeroDefinition;
using UnityEditor;
using UnityEngine;

// Part of ViewportLayoutEditor (partial class). The DOS hand and arrow, drawn
// by the held item overlay (ChampionEquipment.cs). Where each shows follows
// CSBwin CreateCursorBitmap.
public partial class ViewportLayoutEditor
{
  private const string HandPointerPath = "Assets/Art/Interface/Cursor_Hand_16x16.png";
  private const string ArrowPointerPath = "Assets/Art/Interface/Cursor_Arrow_16x16.png";
  [System.NonSerialized] private Texture2D handPointerArt, arrowPointerArt;

  // Nothing held: one of the two DOS pointers.
  private bool HasDosPointer => !HasAnyItemOnCursor() && partyFormationCursor == null;

  // The hand needs a party leader; otherwise and outside its zone the arrow.
  private Texture2D GetDosPointerTexture(EditorWindow gameView, Vector2 pointerPosition)
  {
    if (handPointerArt == null)
      handPointerArt = AssetDatabase.LoadAssetAtPath<Texture2D>(HandPointerPath);
    if (arrowPointerArt == null)
      arrowPointerArt = AssetDatabase.LoadAssetAtPath<Texture2D>(ArrowPointerPath);
    bool hand = partyLeaderIndex >= 0
        && GetResurrectedPartyChampion(partyLeaderIndex) != null
        && TryGetLogical320x200FromGameView(gameView, pointerPosition, out Vector2 logical)
        && IsHandPointerZone(logical);
    return hand ? handPointerArt : arrowPointerArt;
  }

  // 320 x 200.
  private bool IsHandPointerZone(Vector2 logical)
  {
    int x = (int)logical.x, y = (int)logical.y;
    if (y >= 169 || x >= 274) return false;
    if (y > 28) return x < 224; // dungeon view and inventory
    // Champion bar: arrow on a name and on the box whose inventory is open.
    HeroDefinition hero = GetResurrectedPartyChampion(x / 69);
    if (hero == null || x % 69 > 42) return true;
    bool open = championSheetVisible && string.Equals(hero.Name, championSheetName,
        System.StringComparison.OrdinalIgnoreCase);
    return !open && y > 6;
  }
}
