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

  // Screen position (320x200) of the picture's centre at release on the right
  // side, measured in the DOS clip. Later stages shrink toward the same
  // vanishing point as other thrown items; they are not compared with DOS.
  private const float ClubStartCenterX = 158f;
  private const float ClubStartCenterY = 59.5f;

  // The first three flight pictures as measured in the DOS clip (right side):
  // size in 32nds of the picture, centre x, and the screen row below the picture.
  private static readonly int[] ClubStageSize32 = { 32, 27, 21 };
  private static readonly float[] ClubStageCenterX = { 158f, 148f, 139.5f };
  private const int ClubStageBottom = 81;

  // True when the item is a Club, drawn or not.
  private bool TryBlitClubFlight(Color32[] pixels, SuspendedThrownItem item)
  {
    if (NormalizeChampionAssetKey(item.itemType) != "CLUB") return false;
    if (item.flightStage < 0) return true;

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

    int stage = Mathf.Clamp(item.flightStage, 0, DosAppleFlightW.Length - 1);
    float scale = DosAppleFlightW[stage] / (float)DosAppleFlightW[0];
    int width = Mathf.Max(1, Mathf.RoundToInt(texture.width * scale));
    int height = Mathf.Max(1, Mathf.RoundToInt(texture.height * scale));
    float centerX = DosAppleVanishingX + (ClubStartCenterX - DosAppleVanishingX) * scale;
    float centerY = DosAppleVanishingY + (ClubStartCenterY - DosAppleVanishingY) * scale;
    if (!item.right) centerX = 224f - centerX;
    int left = Mathf.RoundToInt(centerX - width * 0.5f);
    int top = Mathf.RoundToInt(centerY - height * 0.5f);
    if (stage < ClubStageSize32.Length)
    {
      width = (texture.width * ClubStageSize32[stage] + 16) / 32;
      height = (texture.height * ClubStageSize32[stage] + 16) / 32;
      left = Mathf.FloorToInt(ClubStageCenterX[stage] - width * 0.5f);
      if (!item.right) left = 224 - left - width;
      top = ClubStageBottom - height;
    }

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
        pixels[dy * PreviewWidth + dx] = c;
      }
    }
    return true;
  }
}
