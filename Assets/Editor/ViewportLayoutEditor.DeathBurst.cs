using DM.Champions;
using UnityEngine;

// Part of ViewportLayoutEditor (partial class). Screamer scream burst before the
// death cloud, "Monster +" mode only (owner request 2026-12-29, not in DOS).
public partial class ViewportLayoutEditor
{
  private const double ScreamerBurstFrameSeconds = 0.06;
  private const int ScreamerBurstFrames = 12;
  private const int ScreamerScreamFrames = 3; // intact, core glowing
  private const float ScreamerBurstSpread = 0.8f;  // of the drawn width
  private const float ScreamerBurstGravity = 0.35f; // of the drawn height

  // Null = no burst; the death cloud starts as before.
  private ScreamerBurstPicture CaptureScreamerBurst(int monsterType, Color32[] source,
      int sourceWidth, int sourceHeight, int left, int top, int width, int height,
      int depth, int stepX, int stepY, bool mirror)
  {
    if (!aggressiveMonsterAi || monsterType != MonsterAttackRules.ScreamerType) return null;
    var picture = new ScreamerBurstPicture
    {
      left = left, top = top, width = width, height = height,
      pixels = new Color32[width * height]
    };
    for (int y = 0; y < height; y++)
    {
      int sourceY = depth == 1 ? y : DosSixBitSample(stepY, y, sourceHeight);
      int sourceRow = (sourceHeight - 1 - sourceY) * sourceWidth;
      for (int x = 0; x < width; x++)
      {
        int sampleX = mirror ? width - 1 - x : x;
        int sourceX = depth == 1 ? sampleX : DosSixBitSample(stepX, sampleX, sourceWidth);
        picture.pixels[y * width + x] = source[sourceRow + sourceX];
      }
    }
    return picture;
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
    ScreamerBurstPicture picture = cloud.scream;
    int frame = cloud.screamFrame;
    int chunk = cloud.depth == 1 ? 3 : 2;
    Vector2 core = new Vector2(picture.width * 0.5f, picture.height * 0.55f);
    // 0 while screaming, then up to 1 in the last frame.
    float t = Mathf.Max(0, frame - ScreamerScreamFrames + 1)
        / (float)(ScreamerBurstFrames - ScreamerScreamFrames);
    float glow = picture.width * 0.12f * (Mathf.Min(frame, ScreamerScreamFrames) + 1);

    int number = 0;
    for (int chunkY = 0; chunkY < picture.height; chunkY += chunk)
    for (int chunkX = 0; chunkX < picture.width; chunkX += chunk)
    {
      number++;
      Vector2 move = Vector2.zero;
      if (t > 0)
      {
        if (t > 0.3f + 0.8f * ScreamerBurstNoise(number, 1)) continue; // chunk gone
        Vector2 away = (new Vector2(chunkX, chunkY) - core).normalized
            + new Vector2(ScreamerBurstNoise(number, 2) - 0.5f,
                ScreamerBurstNoise(number, 3) - 0.5f);
        float reach = picture.width * ScreamerBurstSpread
            * (0.35f + 0.65f * ScreamerBurstNoise(number, 4));
        move = away * (reach * t);
        move.y += picture.height * ScreamerBurstGravity * t * t; // y runs down
      }
      for (int y = chunkY; y < Mathf.Min(chunkY + chunk, picture.height); y++)
      for (int x = chunkX; x < Mathf.Min(chunkX + chunk, picture.width); x++)
      {
        Color32 pixel = picture.pixels[y * picture.width + x];
        if (pixel.a == 0) continue;
        if (frame <= ScreamerScreamFrames)
        {
          float distance = Vector2.Distance(new Vector2(x, y), core);
          if (distance < glow * 0.5f) pixel = new Color32(255, 255, 255, 255);
          else if (distance < glow) pixel = new Color32(255, 255, 0, 255);
        }
        int screenX = picture.left + x + Mathf.RoundToInt(move.x);
        int screenY = picture.top + y + Mathf.RoundToInt(move.y);
        if (screenX < 0 || screenX >= DungeonViewportWidth
            || screenY < 0 || screenY >= DungeonViewportHeight) continue;
        int index = (PreviewHeight - 1 - 33 - screenY) * PreviewWidth + screenX;
        if (!IsFloorPixelOccluded(index, cloud.depth + 1)) pixels[index] = pixel;
      }
    }
  }

  // Fixed pseudo-random 0..1, so a chunk keeps its path from frame to frame.
  private static float ScreamerBurstNoise(int number, int channel)
  {
    return Mathf.Repeat(Mathf.Sin(number * 12.9898f + channel * 78.233f) * 43758.5453f, 1f);
  }
}
