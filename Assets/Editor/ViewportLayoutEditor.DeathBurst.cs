using DM.Champions;
using UnityEngine;

// Part of ViewportLayoutEditor (partial class). Screamer scream burst before the
// death cloud, "Monster +" mode only (owner request 2026-12-29, not in DOS).
// Plays the PNG frames in ScreamerBurstFolder; they can be retouched by hand.
public partial class ViewportLayoutEditor
{
  private const string ScreamerBurstFolder = "Assets/Art/Monster/Screamer_Burst/";
  private const double ScreamerBurstFrameSeconds = 0.06;
  private const int ScreamerBurstFrames = 12;
  // Where the 64x60 Screamer sprite sits inside each 176x134 frame.
  private const int ScreamerBurstOriginX = 56;
  private const int ScreamerBurstOriginY = 34;

  private sealed class ScreamerBurstFrame
  {
    public int width, height;
    public Color32[] pixels; // rows bottom up, as Unity reads them
  }

  [System.NonSerialized] private ScreamerBurstFrame[] screamerBurstFrames;

  // Null = no burst; the death cloud starts as before.
  private ScreamerBurstPicture CaptureScreamerBurst(int monsterType, int left, int top, float scale,
      int depth, bool mirror, DosMonsterPreviewRoot data, DosMonsterDescriptorRow descriptor,
      DosMonsterArtworkRow art)
  {
    if (!aggressiveMonsterAi || monsterType != MonsterAttackRules.ScreamerType) return null;
    if (!TryLoadScreamerBurstFrames()) return null;
    return new ScreamerBurstPicture
    {
      left = left, top = top, scale = scale, depth = depth, mirror = mirror,
      data = data, descriptor = descriptor, art = art
    };
  }

  // Read straight from the file, so texture import settings cannot blur or
  // resize the frames. Read again after every script recompile.
  private bool TryLoadScreamerBurstFrames()
  {
    if (screamerBurstFrames != null) return true;
    var frames = new ScreamerBurstFrame[ScreamerBurstFrames];
    for (int i = 0; i < ScreamerBurstFrames; i++)
    {
      string path = ScreamerBurstFolder + "Screamer_burst_" + (i + 1).ToString("00") + ".png";
      if (!System.IO.File.Exists(path))
      {
        ReportDosMonsterPreview("missing Screamer burst frame " + path);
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
        ReportDosMonsterPreview("unreadable Screamer burst frame " + path);
        return false;
      }
    }
    screamerBurstFrames = frames;
    return true;
  }

  // True when the picture changed. Starts the cloud's time when the burst ends.
  private bool AdvanceScreamerBurst(MonsterDeathCloud cloud, double now)
  {
    if (cloud.screamStart <= 0)
    {
      cloud.screamStart = now;
      return true;
    }
    int frame = (int)((now - cloud.screamStart) / ScreamerBurstFrameSeconds);
    if (frame >= ScreamerBurstFrames)
    {
      cloud.scream = null;
      cloud.nextTick = now + MonsterDeathCloudTickSeconds;
      return true;
    }
    if (frame == cloud.screamFrame) return false;
    cloud.screamFrame = frame;
    return true;
  }

  private void BlitScreamerBurst(Color32[] pixels, MonsterDeathCloud cloud)
  {
    if (!TryLoadScreamerBurstFrames()) return;
    ScreamerBurstPicture picture = cloud.scream;
    ScreamerBurstFrame frame = screamerBurstFrames[cloud.screamFrame];
    Color32[] source = (Color32[])frame.pixels.Clone();
    // Same distance colours as the living monster.
    if (picture.depth > 1 && !TryRemapDosMonsterDistance(picture.data, picture.descriptor,
        picture.depth, picture.art, source)) return;

    int width = Mathf.RoundToInt(frame.width * picture.scale);
    int height = Mathf.RoundToInt(frame.height * picture.scale);
    int left = picture.left - Mathf.RoundToInt(ScreamerBurstOriginX * picture.scale);
    int top = picture.top - Mathf.RoundToInt(ScreamerBurstOriginY * picture.scale);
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
