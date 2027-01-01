using DM.Champions;
using UnityEditor;
using UnityEngine;

// Part of ViewportLayoutEditor (partial class). Screamer scream burst before
// the death cloud, "Monster +" mode only (owner request 2026-12-29, not in DOS).
// Plays the PNG frames in ScreamerBurstFolder; they can be retouched by hand.
public partial class ViewportLayoutEditor
{
  private const string ScreamerBurstFolder = "Assets/Art/Monster/Screamer_Burst/";
  private const double ScreamerBurstFrameSeconds = 0.17; // owner 2026-12-29
  // PNG numbers that are played; add or remove numbers to change the length.
  private static readonly int[] ScreamerBurstSequence = { 1, 3, 5, 7 };
  private static int ScreamerBurstFrames => ScreamerBurstSequence.Length;
  // Mummy collapse (owner 2026-12-30, not in DOS): "Monster +" only, in place
  // of the death cloud. The last picture is the head alone.
  private const string MummyBurstFolder = "Assets/Art/Monster/Mummy_Burst/";
  private static readonly int[] MummyBurstSequence = { 1, 2, 3, 4, 5, 6, 7, 8 };
  // Off (owner 2026-12-30): the collapse is the whole death, no cloud after it.
  private static readonly bool MummyCloudAfterBurst = false;
  // Off (owner 2026-12-29): the Screamer dies like the original, with the
  // death cloud; only the slices still fall from mid-wall. Set true to try the
  // burst again.
  // TESTING (owner 2026-12-29): switched on again. The burst is "Monster +" only.
  private static readonly bool ScreamerBurstSwitch = true;
  private bool BurstEnabled(bool mummy) => ScreamerBurstSwitch && !MonsterTuningStore.IsDos(
      mummy ? MonsterAttackRules.MummyType : MonsterAttackRules.ScreamerType);
  // After the death cloud the slices fall from mid height to the floor.
  private const double ScreamerDropStepSeconds = 0.03;
  private const int ScreamerDropSteps = 5; // a 0.15 s fall (owner 2026-12-29)
  // TESTING (owner 2026-12-29): no death cloud after the burst. Set false to restore it.
  private static readonly bool ScreamerSkipDeathCloudForTest = true;
  // TESTING (owner 2026-12-29): shortest time between the Screamer's cloud frames.
  private const double ScreamerCloudFrameSeconds = 0.03;
  // Where the 64x60 Screamer sprite sits inside each frame (frames are 64x60).
  private const int ScreamerBurstOriginX = 0;
  private const int ScreamerBurstOriginY = 0;

  private sealed class ScreamerBurstFrame
  {
    public int width, height;
    public Color32[] pixels; // rows bottom up, as Unity reads them
  }

  [System.NonSerialized] private ScreamerBurstFrame[] screamerBurstFrames;
  [System.NonSerialized] private ScreamerBurstFrame[] mummyBurstFrames;

  // Null = no burst; the death cloud is shown as before.
  private ScreamerBurstPicture CaptureScreamerBurst(DosMonsterPlacementRow monster, int left, int top, float scale,
      int depth, bool mirror, DosMonsterPreviewRoot data, DosMonsterDescriptorRow descriptor,
      DosMonsterArtworkRow art, int spriteWidth, int spriteHeight)
  {
    // Owner 2026-12-29: cloud, then falling slices, in both modes. The burst
    // itself (when switched on) stays "Monster +" only and needs its frames.
    bool mummy = monster.type == MonsterAttackRules.MummyType;
    if (!mummy && monster.type != MonsterAttackRules.ScreamerType) return null;
    if (mummy && !BurstEnabled(mummy)) return null; // original: plain death cloud
    if (BurstEnabled(mummy) && !TryLoadBurstFrames(mummy)) return null;
    return new ScreamerBurstPicture
    {
      mummy = mummy, frameCount = mummy ? MummyBurstSequence.Length : ScreamerBurstFrames,
      spriteWidth = spriteWidth, spriteHeight = spriteHeight,
      left = left, top = top, scale = scale, depth = depth, mirror = mirror,
      data = data, descriptor = descriptor, art = art,
      level = monster.level, x = monster.x, y = monster.y,
      firstDropSerial = previewItemInstanceSerial + 1
    };
  }

  // Owner 2026-12-29: the slices appear after the death cloud, in mid air,
  // and fall. They exist from the kill on (so saves keep them); only the
  // drawing waits. Returns the death this slice belongs to while it is running.
  private MonsterDeathCloud FindScreamerBurstOfDrop(FloorItemPlacement item)
  {
    const string prefix = "monster-drop:";
    string id = GetFloorItemInstanceId(item);
    if (id == null || !id.StartsWith(prefix, System.StringComparison.Ordinal)
        || !int.TryParse(id.Substring(prefix.Length), out int serial)) return null;
    // Two deaths on one tile: the slice belongs to the latest one that began
    // before it was made, not to the first cloud still running.
    MonsterDeathCloud found = null;
    foreach (MonsterDeathCloud cloud in monsterDeathClouds)
    {
      ScreamerBurstPicture burst = cloud.scream;
      if (burst != null && serial >= burst.firstDropSerial && burst.level == item.level
          && burst.x == item.x && burst.y == item.y
          && (found == null || burst.firstDropSerial > found.scream.firstDropSerial)) found = cloud;
    }
    return found;
  }

  private bool IsDropHidden(MonsterDeathCloud cloud)
  {
    return cloud != null && cloud.dropStart <= 0;
  }

  // Draws the slice at its floor place, then lifts that picture: from the
  // middle of the burst down to the floor, faster as it falls.
  private void BlitFallingScreamerDrop(Color32[] pixels, FloorItemPlacement item,
      Texture2D texture, int pileOrder, MonsterDeathCloud cloud)
  {
    var itemPixels = new Color32[pixels.Length];
    BlitNativeDosFloorItem(itemPixels, item, texture, pileOrder, maskByWalls: true);
    int lowest = 0;
    while (lowest < itemPixels.Length && itemPixels[lowest].a == 0) lowest++;
    if (lowest >= itemPixels.Length) return;

    ScreamerBurstPicture picture = cloud.scream;
    int startRow = PreviewHeight - 1 - 33 - picture.top - Mathf.RoundToInt(30f * picture.scale);
    float t = (cloud.screamFrame - ScreamerBurstFrames) / (float)ScreamerDropSteps;
    int lift = Mathf.RoundToInt(Mathf.Max(0, startRow - lowest / PreviewWidth) * (1f - 0.5f * t - 0.5f * t * t));
    int offset = lift * PreviewWidth; // rows run bottom up
    for (int i = lowest; i + offset < itemPixels.Length; i++)
      if (itemPixels[i].a != 0) pixels[i + offset] = itemPixels[i];
  }

  // Read straight from the file, so texture import settings cannot blur or
  // resize the frames. Read again after every script recompile.
  private bool TryLoadBurstFrames(bool mummy)
  {
    if ((mummy ? mummyBurstFrames : screamerBurstFrames) != null) return true;
    int[] sequence = mummy ? MummyBurstSequence : ScreamerBurstSequence;
    string stem = mummy ? MummyBurstFolder + "Mummy_burst_" : ScreamerBurstFolder + "Screamer_burst_";
    var frames = new ScreamerBurstFrame[sequence.Length];
    for (int i = 0; i < sequence.Length; i++)
    {
      string path = stem + sequence[i].ToString("00") + ".png";
      if (!System.IO.File.Exists(path))
      {
        ReportDosMonsterPreview("missing death burst frame " + path);
        return false;
      }
      var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
      bool loaded = texture.LoadImage(System.IO.File.ReadAllBytes(path));
      if (loaded)
        frames[i] = new ScreamerBurstFrame
        {
          width = texture.width, height = texture.height, pixels = texture.GetPixels32()
        };
      DestroyImmediate(texture);
      if (!loaded)
      {
        ReportDosMonsterPreview("unreadable death burst frame " + path);
        return false;
      }
    }
    if (mummy) mummyBurstFrames = frames;
    else screamerBurstFrames = frames;
    return true;
  }

  private bool IsScreamerBurstShowing(MonsterDeathCloud cloud)
  {
    return cloud.scream != null && cloud.screamFrame < cloud.scream.frameCount && cloud.dropStart <= 0;
  }

  // Burst pictures, and later the fall of the slices; the death cloud between
  // the two runs on its own ticks. True when the picture changed.
  private bool AdvanceScreamerBurst(MonsterDeathCloud cloud, double now)
  {
    if (cloud.screamStart <= 0)
    {
      cloud.screamStart = now;
      return true;
    }
    int frame;
    if (cloud.dropStart > 0)
    {
      int step = (int)((now - cloud.dropStart) / ScreamerDropStepSeconds);
      if (step >= ScreamerDropSteps)
      {
        cloud.scream = null;
        PlayEditorPreviewClip(AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Audio/Wooden_Thud.wav")); // landed
        return true;
      }
      frame = ScreamerBurstFrames + step;
    }
    else
    {
      frame = (int)((now - cloud.screamStart) / ScreamerBurstFrameSeconds);
      if (frame >= cloud.scream.frameCount)
      {
        if (cloud.scream.mummy)
        {
          cloud.scream = null; // no falling slices
          cloud.nextTick = now + MonsterDeathCloudTickSeconds; // the cloud's time starts now
          return true;
        }
        if (ScreamerSkipDeathCloudForTest)
        {
          cloud.dropStart = now; // no cloud: the slices show mid-air first
          cloud.screamFrame = ScreamerBurstFrames;
          return true;
        }
        cloud.screamFrame = ScreamerBurstFrames;
        cloud.nextTick = cloud.screamStart + ScreamerBurstFrames * ScreamerBurstFrameSeconds
            + ScreamerCloudFrameSeconds;
        return true;
      }
    }
    if (frame == cloud.screamFrame) return false;
    cloud.screamFrame = frame;
    return true;
  }

  // Over the spell pictures, so a fireball explosion does not hide the burst.
  private void BlitScreamerBursts(Color32[] pixels)
  {
    if (previewDisableAllWalls) return; // Hide Walls: ceiling and floor only
    foreach (MonsterDeathCloud cloud in monsterDeathClouds)
      if (IsScreamerBurstShowing(cloud) && cloud.level == previewDungeonLevel
          && cloud.facing == previewFacing && cloud.playerTile.x == previewX
          && cloud.playerTile.y == previewY)
        BlitScreamerBurst(pixels, cloud);
  }

  private void BlitScreamerBurst(Color32[] pixels, MonsterDeathCloud cloud)
  {
    int number = cloud.screamFrame;
    ScreamerBurstPicture picture = cloud.scream;
    if (!TryLoadBurstFrames(picture.mummy)) return;
    ScreamerBurstFrame frame = (picture.mummy ? mummyBurstFrames : screamerBurstFrames)[number];
    Color32[] source = (Color32[])frame.pixels.Clone();
    // Same distance colours as the living monster.
    if (picture.depth > 1 && !TryRemapDosMonsterDistance(picture.data, picture.descriptor,
        picture.depth, picture.art, source)) return;

    int width = Mathf.RoundToInt(frame.width * picture.scale);
    int height = Mathf.RoundToInt(frame.height * picture.scale);
    int left = picture.left - Mathf.RoundToInt(ScreamerBurstOriginX * picture.scale);
    int top = picture.top - Mathf.RoundToInt(ScreamerBurstOriginY * picture.scale);
    if (picture.mummy) // side and back art differ in size: centre on it, feet on its floor line
    {
      left = picture.left + (picture.spriteWidth - width) / 2;
      top = picture.top + picture.spriteHeight - height;
    }
    for (int y = Mathf.Max(0, -top); y < Mathf.Min(height, DungeonViewportHeight - top); y++)
    {
      int sourceY = Mathf.Min(frame.height - 1, (int)(y / picture.scale));
      int sourceRow = (frame.height - 1 - sourceY) * frame.width;
      int targetRow = (PreviewHeight - 1 - 33 - top - y) * PreviewWidth;
      for (int x = Mathf.Max(0, -left); x < Mathf.Min(width, DungeonViewportWidth - left); x++)
      {
        int sampleX = picture.mirror ? width - 1 - x : x;
        Color32 pixel = source[sourceRow + Mathf.Min(frame.width - 1, (int)(sampleX / picture.scale))];
        int index = targetRow + left + x;
        if (pixel.a != 0 && !IsFloorPixelOccluded(index, cloud.depth + 1)) pixels[index] = pixel;
      }
    }
  }
}
