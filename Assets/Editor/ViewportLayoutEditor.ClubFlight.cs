using System.Collections.Generic;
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

  // Owner 2027-01-01: Falchion and Sword, same picture order (angled A, B, side).
  private static readonly string[] BladeProjectileNames =
  {
    "Blade_projectile_angled_A_34x17", "Blade_projectile_angled_B_38x18",
    "Blade_projectile_side_84x18"
  };

  // Blade middle height per step (screen rows). Steps 1-3 measured in the DOS
  // clip "Blade F2 cut.avi"; steps 4-6 are estimates.
  private static readonly int[] BladeStageCenterY = { 72, 73, 75, 76, 77, 78 };

  // Steps 2, 4 and 5 flying away: cut from the DOS clips "Blade F2 cut.avi" and
  // "blade f3.avi", with their place on screen (right side; left is mirrored).
  private static readonly Dictionary<int, (string name, int left, int top)> BladeAwaySteps =
      new Dictionary<int, (string, int, int)>
  {
    { 1, ("Blade_projectile_away_step2_26x15", 138, 66) },
    { 3, ("Blade_projectile_away_step4_17x9", 129, 71) },
    { 4, ("Blade_projectile_away_step5_12x7", 128, 72) }
  };

  // Time per blade picture. Lower than the Club's 16/70 s: our recordings showed
  // each blade picture about 3 frames longer than in DOS (owner 2027-01-01).
  private const double BladePictureSeconds = 13.0 / 70.0;

  // Owner 2027-01-01, DOS clip "Dagger F2.avi": the Dagger flying away, seen
  // from behind, with its place on screen (right side; left is mirrored).
  private static readonly (string name, int left, int top)[] DaggerAwaySteps =
  {
    ("Dagger_projectile_away_step1_17x11", 151, 70),
    ("Dagger_projectile_away_step2_14x9", 142, 72),
    ("Dagger_projectile_away_step3_11x5", 135, 75)
  };

  // Owner 2027-01-01, DOS clip "Armor F2.avi": the Leather Jerkin flying away.
  // Left side: the place is mirrored, the picture is not.
  private static readonly (string name, int left, int top)[] JerkinAwaySteps =
  {
    ("Leather_Jerkin_projectile_away_step1_64x16", 126, 65),
    ("Leather_Jerkin_projectile_away_step2_52x13", 123, 68),
    ("Leather_Jerkin_projectile_away_step3_42x10", 119, 71)
  };

  // Owner 2027-01-01, DOS clip "Apple.avi": the Apple flying away, darker with
  // distance. Left side: the place is mirrored, the picture is not.
  private static readonly (string name, int left, int top)[] AppleAwaySteps =
  {
    ("Apple_projectile_away_step1_19x13", 148, 68),
    ("Apple_projectile_away_step2_16x11", 140, 70),
    ("Apple_projectile_away_step3_12x8", 134, 73),
    ("Apple_projectile_away_step4_10x6", 131, 75),
    ("Apple_projectile_away_step5_6x5", 128, 75),
    ("Apple_projectile_away_step6_6x5", 125, 76)
  };

  // False: no pictures for this item flying away, or a picture is missing.
  private bool TryBlitDaggerFlight(Color32[] pixels, SuspendedThrownItem item)
  {
    string key = NormalizeChampionAssetKey(item.itemType);
    bool dagger = key == "DAGGER";
    if ((!dagger && key != "LEATHERJERKIN" && key != "APPLE")
        || (int)item.direction != (int)previewFacing || item.flightStage < 0) return false;

    // From the fourth step on the clip shows nothing: the first picture is
    // scaled in 32nds, an estimate.
    var steps = dagger ? DaggerAwaySteps
        : key == "APPLE" ? AppleAwaySteps : JerkinAwaySteps;
    bool cut = item.flightStage < steps.Length;
    if (!cut && item.flightStage >= ClubStageSize32.Length) return true;
    var step = steps[cut ? item.flightStage : 0];
    string path = ClubProjectileFolder + step.name + ".png";
    Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    if (texture == null || !texture.isReadable)
    {
      LogMissingArtworkCyan("ITEM FLIGHT: missing or unreadable " + path);
      return false;
    }

    int width = texture.width;
    int height = texture.height;
    int left = step.left;
    int top = step.top;
    if (!cut)
    {
      width = (texture.width * ClubStageSize32[item.flightStage] + 16) / 32;
      height = (texture.height * ClubStageSize32[item.flightStage] + 16) / 32;
      left = Mathf.FloorToInt(ClubStageCenterX[item.flightStage] - width * 0.5f);
      top = BladeStageCenterY[item.flightStage] - height / 2;
    }
    if (!item.right) left = 224 - left - width;

    Color32[] source = texture.GetPixels32(); // rows run bottom up
    for (int sy = 0; sy < height; sy++)
    {
      int dy = PreviewHeight - top - height + sy;
      if (dy < 0 || dy >= PreviewHeight) continue;
      int row = (2 * sy + 1) * texture.height / (2 * height);
      for (int sx = 0; sx < width; sx++)
      {
        int dx = left + sx;
        if (dx < 0 || dx >= 224) continue;
        int column = (2 * sx + 1) * texture.width / (2 * width);
        if (dagger && !item.right) column = texture.width - 1 - column;
        Color32 c = source[row * texture.width + column];
        if (c.a != 0) pixels[dy * PreviewWidth + dx] = c;
      }
    }
    return true;
  }

  private static double ProjectilePictureSeconds(string itemType)
  {
    return NormalizeChampionAssetKey(itemType) == "CLUB"
        ? ThrownClubRules.PictureSeconds : BladePictureSeconds;
  }

  // Items with their own projectile pictures, the Club's kind of timing and its
  // landing corner. Owner 2027-01-01: the Dagger, Leather Jerkin
  // and Apple too.
  private static bool UsesProjectilePictures(string itemType)
  {
    string key = NormalizeChampionAssetKey(itemType);
    return key == "CLUB" || key == "FALCHION" || key == "SWORD" || key == "DAGGER"
        || key == "LEATHERJERKIN" || key == "APPLE";
  }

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

  // True when the item is a Club, Falchion or Sword, drawn or not.
  private bool TryBlitClubFlight(Color32[] pixels, SuspendedThrownItem item)
  {
    string key = NormalizeChampionAssetKey(item.itemType);
    bool blade = key == "FALCHION" || key == "SWORD";
    if (!blade && key != "CLUB") return false;
    if (item.flightStage < 0 || item.flightStage >= ClubStageSize32.Length) return true;

    int partyFacing = (int)previewFacing;
    DungeonMap.GetForwardOffset(previewFacing, out int forwardX, out int forwardY);
    int side = (item.tileX - previewX) * -forwardY + (item.tileY - previewY) * forwardX;
    int relative = (ThrowCornerIndex(item.landingCorner) - partyFacing) & 3;
    ThrownClubRules.Choose(partyFacing, (int)item.direction, item.tileX, item.tileY,
        relative, System.Math.Sign(side), out int picture, out bool flip, out bool mirror);

    // Owner 2027-01-01, DOS clip: flying away a blade keeps picture B, upright,
    // on every square (the Club alternates). Toward the party is not compared.
    if (blade && picture != ThrownClubRules.Side)
    {
      picture = ThrownClubRules.AngledB;
      flip = false;
    }

    int stage = item.flightStage;
    (string name, int left, int top) exact = default;
    bool cut = blade && picture != ThrownClubRules.Side
        && BladeAwaySteps.TryGetValue(stage, out exact);
    string path = ClubProjectileFolder
        + (cut ? exact.name : (blade ? BladeProjectileNames : ClubProjectileNames)[picture]) + ".png";
    Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    if (texture == null || !texture.isReadable)
    {
      LogMissingArtworkCyan("CLUB FLIGHT: missing or unreadable " + path);
      return true;
    }

    int width = (texture.width * ClubStageSize32[stage] + 16) / 32;
    int height = (texture.height * ClubStageSize32[stage] + 16) / 32;
    // The measured sizes below belong to the Club; blades use the size in 32nds.
    if (!blade && picture == ThrownClubRules.AngledA)
    {
      width = ClubStageWidthA[stage];
      height = ClubStageHeightA[stage];
    }
    else if (!blade && picture == ThrownClubRules.AngledB && stage < ClubStageWidthB.Length)
    {
      width = ClubStageWidthB[stage];
      height = ClubStageHeightB[stage];
    }
    if (cut) { width = texture.width; height = texture.height; } // drawn as it is
    int left = cut ? exact.left : Mathf.FloorToInt(ClubStageCenterX[stage] - width * 0.5f);
    if (!item.right) left = 224 - left - width;
    int top = ClubStageBottom[stage] - height;
    if (blade) top = cut ? exact.top : BladeStageCenterY[stage] - height / 2;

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
