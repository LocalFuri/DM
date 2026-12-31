using DM.Champions;
using DM.Dungeon;
using UnityEditor;
using UnityEngine;

// Part of ViewportLayoutEditor (partial class). Owner 2026-12-31: a thrown Club
// is drawn with the original projectile pictures.
public partial class ViewportLayoutEditor
{
  private const string ClubProjectileFolder = "Assets/Art/Weapons/Projectiles/";

  private static readonly string[] ClubProjectileNames =
  {
    "Wooden_projectile_angled_A_38x43", "Wooden_projectile_angled_B_28x45",
    "Wooden_projectile_side_44x45"
  };

  // The six flight pictures DOS draws, measured in the DOS clips (right side):
  // size, centre x, and the screen row below the picture. The sizes of the
  // angled pictures A and B are measured pixel sizes. The side picture (and B in
  // the sixth step) is not measured and uses the size in 32nds.
  // From the seventh step on DOS does not show the flying Club (F4 clip).
  private static readonly int[] ClubStageSize32 = { 32, 27, 21, 18, 14, 12 };
  private static readonly int[] ClubStageWidthA = { 38, 32, 25, 21, 16, 14 };
  private static readonly int[] ClubStageHeightA = { 43, 36, 28, 24, 19, 16 };
  private static readonly int[] ClubStageWidthB = { 28, 24, 18, 16, 12 };
  private static readonly int[] ClubStageHeightB = { 45, 38, 29, 25, 19 };
  private static readonly float[] ClubStageCenterX = { 158f, 148f, 140f, 136f, 132f, 129f };
  private static readonly int[] ClubStageBottom = { 81, 81, 81, 81, 80, 81 };

  // True when the item is a Club, drawn or not.
  private bool TryBlitClubFlight(Color32[] pixels, SuspendedThrownItem item)
  {
    if (NormalizeChampionAssetKey(item.itemType) != "CLUB") return false;
    if (item.flightStage < 0 || item.flightStage >= ClubStageSize32.Length) return true;

    int partyFacing = (int)previewFacing;
    DungeonMap.GetForwardOffset(previewFacing, out int forwardX, out int forwardY);
    int side = (item.tileX - previewX) * -forwardY + (item.tileY - previewY) * forwardX;
    int relative = (ThrowCornerIndex(item.landingCorner) - partyFacing) & 3;
    ThrownClubRules.Choose(partyFacing, (int)item.direction, item.tileX, item.tileY,
        relative, System.Math.Sign(side), out int picture, out bool flip, out bool mirror);

    string path = ClubProjectileFolder + ClubProjectileNames[picture] + ".png";
    Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    if (texture == null || !texture.isReadable)
    {
      LogMissingArtworkCyan("CLUB FLIGHT: missing or unreadable " + path);
      return true;
    }

    int stage = item.flightStage;
    int width = (texture.width * ClubStageSize32[stage] + 16) / 32;
    int height = (texture.height * ClubStageSize32[stage] + 16) / 32;
    if (picture == ThrownClubRules.AngledA)
    {
      width = ClubStageWidthA[stage];
      height = ClubStageHeightA[stage];
    }
    else if (picture == ThrownClubRules.AngledB && stage < ClubStageWidthB.Length)
    {
      width = ClubStageWidthB[stage];
      height = ClubStageHeightB[stage];
    }
    int left = Mathf.FloorToInt(ClubStageCenterX[stage] - width * 0.5f);
    if (!item.right) left = 224 - left - width;
    int top = ClubStageBottom[stage] - height;

    Color32[] source = texture.GetPixels32(); // rows run bottom up
    for (int sy = 0; sy < height; sy++)
    {
      int dy = PreviewHeight - top - height + sy;
      if (dy < 0 || dy >= PreviewHeight) continue;
      // Sample the middle of each pixel, counting rows from the top.
      int row = (2 * (height - 1 - sy) + 1) * texture.height / (2 * height);
      if (!flip) row = texture.height - 1 - row;
      for (int sx = 0; sx < width; sx++)
      {
        int dx = left + sx;
        if (dx < 0 || dx >= 224) continue;
        int column = (2 * sx + 1) * texture.width / (2 * width);
        if (mirror) column = texture.width - 1 - column;
        Color32 c = source[row * texture.width + column];
        if (c.a == 0) continue;
        // From the fifth picture on DOS draws the far Club in the darker brown only.
        if (stage >= 4 && c.r == 146 && c.g == 73 && c.b == 0) { c.r = 109; c.g = 36; }
        pixels[dy * PreviewWidth + dx] = c;
      }
    }
    return true;
  }
}
