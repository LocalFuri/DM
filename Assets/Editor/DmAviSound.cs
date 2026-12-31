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
  // sound next to each frame. The original stays if anything fails.
  public static void AddTrack(string path, short[] pcm, int width, int height, int videoFrames, int fps)
  {
    int frameBytes = width * height * 3;
    int samples = Rate / fps;       // sample pairs per video frame
    int soundBytes = samples * 4;
    string temporary = path + ".tmp";
    using (var source = new BinaryReader(File.OpenRead(path)))
    using (var target = new BinaryWriter(File.Create(temporary)))
    {
      Action<string> cc = text => { foreach (char c in text) target.Write((byte)c); };
      Action<int[]> ints = values => { foreach (int v in values) target.Write(v); };

      cc("RIFF"); target.Write(0); cc("AVI ");
      cc("LIST"); target.Write(4 + 64 + 124 + 100); cc("hdrl");
      cc("avih"); target.Write(56);
      ints(new[] { 1000000 / fps, (frameBytes + soundBytes) * fps, 0, 0x10, videoFrames, 0, 2,
          frameBytes, width, height, 0, 0, 0, 0 });

      cc("LIST"); target.Write(116); cc("strl");
      cc("strh"); target.Write(56); cc("vids");
      ints(new[] { 0, 0, 0, 0, 1, fps, 0, videoFrames, frameBytes, -1, 0 });
      target.Write((short)0); target.Write((short)0);
      target.Write((short)width); target.Write((short)height);
      cc("strf"); target.Write(40);
      ints(new[] { 40, width, height });
      target.Write((short)1); target.Write((short)24);
      ints(new[] { 0, frameBytes, 0, 0, 0, 0 });

      cc("LIST"); target.Write(92); cc("strl");
      cc("strh"); target.Write(56); cc("auds");
      ints(new[] { 0, 0, 0, 0, 1, Rate, 0, videoFrames * samples, soundBytes, -1, 4, 0, 0 });
      cc("strf"); target.Write(16);
      target.Write((short)1); target.Write((short)2);
      ints(new[] { Rate, Rate * 4 });
      target.Write((short)4); target.Write((short)16);

      cc("LIST");
      int moviSize = 4 + videoFrames * (16 + frameBytes + soundBytes);
      target.Write(moviSize); cc("movi");
      int movi = (int)target.BaseStream.Position - 4;
      var offsets = new int[videoFrames * 2];
      source.BaseStream.Position = 224;
      var sound = new byte[soundBytes];
      for (int f = 0; f < videoFrames; f++)
      {
        source.BaseStream.Position += 8;
        byte[] picture = source.ReadBytes(frameBytes);
        if (picture.Length != frameBytes) throw new EndOfStreamException("Recording is cut off.");
        offsets[f * 2] = (int)target.BaseStream.Position - movi;
        cc("00db"); target.Write(frameBytes); target.Write(picture);
        Buffer.BlockCopy(pcm, f * soundBytes, sound, 0, soundBytes);
        offsets[f * 2 + 1] = (int)target.BaseStream.Position - movi;
        cc("01wb"); target.Write(soundBytes); target.Write(sound);
      }
      cc("idx1"); target.Write(videoFrames * 32);
      for (int i = 0; i < offsets.Length; i++)
      {
        cc(i % 2 == 0 ? "00db" : "01wb");
        ints(new[] { 0x10, offsets[i], i % 2 == 0 ? frameBytes : soundBytes });
      }
      int end = (int)target.BaseStream.Position;
      target.BaseStream.Position = 4;
      target.Write(end - 8);
    }
    File.Delete(path);
    File.Move(temporary, path);
  }
}
