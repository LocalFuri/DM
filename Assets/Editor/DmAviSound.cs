using System;
using System.Collections.Generic;
using System.IO;

// Sound for the Alt+T recording. Plain C#. Sound is 44100 Hz, 16 bit, stereo.
public static class DmAviSound
{
  public const int Rate = 44100;

  public struct Event
  {
    public double Time;     // seconds from the start of the recording
    public float[] Samples; // stereo, 44100 Hz
  }

  // The editor preview player plays one clip at a time, so a new sound cuts the
  // one before it off.
  public static short[] Mix(List<Event> events, int videoFrames, int fps)
  {
    var mix = new short[(long)videoFrames * Rate / fps * 2];
    for (int n = 0; n < events.Count; n++)
    {
      long start = (long)(events[n].Time * Rate) * 2;
      long stop = n + 1 < events.Count ? (long)(events[n + 1].Time * Rate) * 2 : mix.Length;
      long end = Math.Min(Math.Min(mix.Length, stop), start + events[n].Samples.Length);
      for (long i = Math.Max(0, start); i < end; i++)
        mix[i] = (short)Math.Max(-32768, Math.Min(32767,
            (int)Math.Round(events[n].Samples[i - start] * 32767f)));
    }
    return mix;
  }

  // Rewrites a video-only recording (224 byte header, then the frames) with the
  // sound next to each frame, leaving out the frames before firstFrame. The
  // original stays if anything fails.
  public static void AddTrack(string path, short[] pcm, int width, int height, int videoFrames, int fps,
      int firstFrame = 0)
  {
    int frameBytes = width * height * 3;
    string temporary = path + ".tmp";
    using (var source = new BinaryReader(File.OpenRead(path)))
    {
      Write(temporary, f =>
      {
        source.BaseStream.Position = 224 + (long)(firstFrame + f) * (frameBytes + 8) + 8;
        byte[] picture = source.ReadBytes(frameBytes);
        if (picture.Length != frameBytes) throw new EndOfStreamException("Recording is cut off.");
        return picture;
      }, videoFrames - firstFrame, width, height, fps * 1000, pcm, 2, Rate);
    }
    File.Delete(path);
    File.Move(temporary, path);
  }

  // Saves a loaded clip from firstFrame on as an uncompressed AVI with its sound.
  public static void SaveFrom(string path, DmAviClip clip, int firstFrame)
  {
    int width = clip.Width, height = clip.Height, stride = (width * 3 + 3) & ~3;
    int channels = clip.SoundChannels > 0 ? clip.SoundChannels : 2;
    int rate = clip.SoundRate > 0 ? clip.SoundRate : Rate;
    int frames = clip.Frames.Count - firstFrame;
    var pcm = new short[(long)(frames * rate / clip.Fps) * channels];
    long from = (long)(firstFrame * rate / clip.Fps) * channels;
    long copy = Math.Min(pcm.Length, clip.Sound.Length - from);
    if (copy > 0) Array.Copy(clip.Sound, from, pcm, 0, copy);
    Write(path, f =>
    {
      byte[] rgba = clip.Frames[firstFrame + f]; // bottom up, as AVI stores it
      var picture = new byte[stride * height];
      for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
          int i = (y * width + x) * 4, o = y * stride + x * 3;
          picture[o] = rgba[i + 2]; picture[o + 1] = rgba[i + 1]; picture[o + 2] = rgba[i];
        }
      return picture;
    }, frames, width, height, (int)Math.Round(clip.Fps * 1000), pcm, channels, rate);
  }

  // Frame rate is framesPer1000Seconds / 1000.
  private static void Write(string path, Func<int, byte[]> picture, int videoFrames, int width, int height,
      int framesPer1000Seconds, short[] pcm, int channels, int rate)
  {
    int frameBytes = ((width * 3 + 3) & ~3) * height;
    int align = channels * 2;
    double fps = framesPer1000Seconds / 1000.0;
    int samples = pcm.Length / channels;
    // Sound of frame f: sample sets At(f) up to At(f + 1).
    Func<int, int> at = f => f >= videoFrames ? samples
        : (int)Math.Min(samples, (long)(f * (double)rate / fps));
    int largest = (int)Math.Ceiling(rate / fps) * align;
    using (var target = new BinaryWriter(File.Create(path)))
    {
      Action<string> cc = text => { foreach (char c in text) target.Write((byte)c); };
      Action<int[]> ints = values => { foreach (int v in values) target.Write(v); };

      cc("RIFF"); target.Write(0); cc("AVI ");
      cc("LIST"); target.Write(4 + 64 + 124 + 100); cc("hdrl");
      cc("avih"); target.Write(56);
      ints(new[] { (int)Math.Round(1000000 / fps), (int)(frameBytes * fps) + rate * align, 0, 0x10,
          videoFrames, 0, 2, frameBytes, width, height, 0, 0, 0, 0 });

      cc("LIST"); target.Write(116); cc("strl");
      cc("strh"); target.Write(56); cc("vids");
      ints(new[] { 0, 0, 0, 0, 1000, framesPer1000Seconds, 0, videoFrames, frameBytes, -1, 0 });
      target.Write((short)0); target.Write((short)0);
      target.Write((short)width); target.Write((short)height);
      cc("strf"); target.Write(40);
      ints(new[] { 40, width, height });
      target.Write((short)1); target.Write((short)24);
      ints(new[] { 0, frameBytes, 0, 0, 0, 0 });

      cc("LIST"); target.Write(92); cc("strl");
      cc("strh"); target.Write(56); cc("auds");
      ints(new[] { 0, 0, 0, 0, 1, rate, 0, samples, largest, -1, align, 0, 0 });
      cc("strf"); target.Write(16);
      target.Write((short)1); target.Write((short)channels);
      ints(new[] { rate, rate * align });
      target.Write((short)align); target.Write((short)16);

      cc("LIST");
      long moviSizeAt = target.BaseStream.Position;
      target.Write(0); cc("movi");
      int movi = (int)target.BaseStream.Position - 4;
      var offsets = new int[videoFrames * 2];
      var sizes = new int[videoFrames * 2];
      for (int f = 0; f < videoFrames; f++)
      {
        byte[] frame = picture(f);
        offsets[f * 2] = (int)target.BaseStream.Position - movi;
        sizes[f * 2] = frame.Length;
        cc("00db"); target.Write(frame.Length); target.Write(frame);
        var sound = new byte[(at(f + 1) - at(f)) * align];
        Buffer.BlockCopy(pcm, at(f) * align, sound, 0, sound.Length);
        offsets[f * 2 + 1] = (int)target.BaseStream.Position - movi;
        sizes[f * 2 + 1] = sound.Length;
        cc("01wb"); target.Write(sound.Length); target.Write(sound);
      }
      int moviEnd = (int)target.BaseStream.Position;
      cc("idx1"); target.Write(videoFrames * 32);
      for (int i = 0; i < offsets.Length; i++)
      {
        cc(i % 2 == 0 ? "00db" : "01wb");
        ints(new[] { 0x10, offsets[i], sizes[i] });
      }
      int end = (int)target.BaseStream.Position;
      target.BaseStream.Position = 4;
      target.Write(end - 8);
      target.BaseStream.Position = moviSizeAt;
      target.Write(moviEnd - movi);
    }
  }
}
