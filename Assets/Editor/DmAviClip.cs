using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

// Reads an AVI for the AVI Frame Viewer: uncompressed (Alt+T recordings),
// DOSBox ZMBV and Motion JPEG. Plain C#. Frames are RGBA, 4 bytes a pixel, BOTTOM row first
// (the order of a Unity texture). An unchanged frame reuses the same array.
public sealed class DmAviClip
{
  public int Width, Height;
  public double Fps = 70;
  public readonly List<byte[]> Frames = new List<byte[]>();

  // 16 bit PCM sound, interleaved by channel; empty when the clip has none.
  public short[] Sound = new short[0];
  public int SoundChannels, SoundRate;

  private readonly MemoryStream soundBytes = new MemoryStream();
  private int audio = -1;
  private bool audioHeader;

  // Turns one JPEG picture into RGBA, bottom row first, of Width x Height.
  // The viewer sets it, because this file has no JPEG reader of its own.
  public static Func<byte[], int, int, byte[]> DecodeJpeg;

  private struct Chunk { public int Start, Length; }

  private byte[] file;
  private readonly List<Chunk> chunks = new List<Chunk>();
  private int bits;
  private bool topDown;
  private string codec;
  private int paletteStart;

  public static DmAviClip Load(string path, long maximumBytes = 1500L * 1024 * 1024)
  {
    var clip = new DmAviClip { file = File.ReadAllBytes(path) };
    clip.Parse();
    if ((long)clip.Width * clip.Height * 4 * clip.chunks.Count > maximumBytes)
      throw new InvalidDataException("The clip is too long to hold in memory.");
    if (clip.codec == "RGB") clip.DecodeRgb();
    else if (clip.codec.ToUpperInvariant() == "ZMBV") clip.DecodeZmbv();
    else if (clip.codec.ToUpperInvariant() == "MJPG" && DecodeJpeg != null) clip.DecodeMjpg();
    else throw new InvalidDataException("Unsupported video format: " + clip.codec);
    if (clip.SoundChannels > 0)
    {
      byte[] raw = clip.soundBytes.ToArray();
      clip.Sound = new short[raw.Length / 2 / clip.SoundChannels * clip.SoundChannels];
      Buffer.BlockCopy(raw, 0, clip.Sound, 0, clip.Sound.Length * 2);
    }
    clip.file = null;
    return clip;
  }

  private string FourCC(int at) =>
      new string(new[] { (char)file[at], (char)file[at + 1], (char)file[at + 2], (char)file[at + 3] });

  private void Parse()
  {
    if (file.Length < 12 || FourCC(0) != "RIFF" || FourCC(8) != "AVI ")
      throw new InvalidDataException("This is not an AVI file.");
    int streams = 0, video = -1;
    bool videoHeader = false;
    Walk(0, file.Length, ref streams, ref video, ref videoHeader);
    if (chunks.Count == 0 || Width <= 0 || Height <= 0)
      throw new InvalidDataException("No video frames found.");
  }

  private void Walk(int at, int end, ref int streams, ref int video, ref bool videoHeader)
  {
    while (at + 8 <= end)
    {
      string id = FourCC(at);
      int size = BitConverter.ToInt32(file, at + 4);
      if (size < 0) return;
      int data = at + 8;
      if (id == "RIFF" || id == "LIST")
      {
        // A recording that was not stopped has size 0: read to the end.
        int stop = size > 0 ? (int)Math.Min(end, (long)data + size) : end;
        Walk(at + 12, stop, ref streams, ref video, ref videoHeader);
        at = stop + (size & 1);
        continue;
      }
      int length = Math.Min(size, file.Length - data);
      if (id == "strh")
      {
        videoHeader = FourCC(data) == "vids" && video < 0;
        audioHeader = FourCC(data) == "auds" && audio < 0;
        if (audioHeader) audio = streams;
        if (videoHeader)
        {
          video = streams;
          int scale = BitConverter.ToInt32(file, data + 20);
          int rate = BitConverter.ToInt32(file, data + 24);
          if (scale > 0 && rate > 0) Fps = (double)rate / scale;
        }
        streams++;
      }
      else if (id == "strf" && videoHeader && codec == null)
      {
        Width = BitConverter.ToInt32(file, data + 4);
        int height = BitConverter.ToInt32(file, data + 8);
        topDown = height < 0;
        Height = Math.Abs(height);
        bits = BitConverter.ToInt16(file, data + 14);
        codec = BitConverter.ToInt32(file, data + 16) == 0 ? "RGB" : FourCC(data + 16);
        paletteStart = data + 40;
      }
      else if (id == "strf" && audioHeader && SoundChannels == 0)
      {
        // Only 16 bit PCM is played.
        if (BitConverter.ToInt16(file, data) == 1 && BitConverter.ToInt16(file, data + 14) == 16)
        {
          SoundChannels = BitConverter.ToInt16(file, data + 2);
          SoundRate = BitConverter.ToInt32(file, data + 4);
        }
      }
      else if (audio >= 0 && id == audio.ToString("00") + "wb")
        soundBytes.Write(file, data, length);
      else if (video >= 0 && (id == video.ToString("00") + "dc" || id == video.ToString("00") + "db"))
        chunks.Add(new Chunk { Start = data, Length = length });
      long next = (long)data + size + (size & 1);
      if (next > end) return;
      at = (int)next;
    }
  }

  private void DecodeRgb()
  {
    if (bits != 8 && bits != 24 && bits != 32)
      throw new InvalidDataException("Unsupported bit depth " + bits);
    int bytes = bits / 8, stride = (Width * bits + 31) / 32 * 4;
    byte[] previous = new byte[Width * Height * 4];
    foreach (Chunk chunk in chunks)
    {
      if (chunk.Length >= stride * Height)
      {
        var frame = new byte[Width * Height * 4];
        for (int y = 0; y < Height; y++) // y counts from the bottom
        {
          int row = chunk.Start + (topDown ? Height - 1 - y : y) * stride;
          for (int x = 0; x < Width; x++)
          {
            int source = row + x * bytes;
            if (bytes == 1) source = paletteStart + file[source] * 4;
            int i = (y * Width + x) * 4;
            frame[i] = file[source + 2];
            frame[i + 1] = file[source + 1];
            frame[i + 2] = file[source];
            frame[i + 3] = 255;
          }
        }
        previous = frame;
      }
      Frames.Add(previous);
    }
  }

  // Motion JPEG: every chunk is a whole picture; an empty one repeats the last.
  private void DecodeMjpg()
  {
    byte[] shown = new byte[Width * Height * 4];
    foreach (Chunk chunk in chunks)
    {
      if (chunk.Length > 0)
      {
        var jpeg = new byte[chunk.Length];
        Buffer.BlockCopy(file, chunk.Start, jpeg, 0, chunk.Length);
        shown = DecodeJpeg(jpeg, Width, Height);
      }
      Frames.Add(shown);
    }
  }

  // ZMBV: one zlib stream runs from each key frame to the next one.
  private void DecodeZmbv()
  {
    DeflateStream inflate = null;
    int format = 0, blockWidth = 0, blockHeight = 0, pixel = 0;
    bool compressed = false;
    var palette = new byte[768];
    byte[] previous = null;
    byte[] shown = new byte[Width * Height * 4];
    for (int n = 0; n < chunks.Count; n++)
    {
      Chunk chunk = chunks[n];
      if (chunk.Length == 0) { Frames.Add(shown); continue; }
      int flags = file[chunk.Start];
      bool key = (flags & 1) != 0;
      MemoryStream plain = null;
      if (key)
      {
        compressed = file[chunk.Start + 3] == 1;
        format = file[chunk.Start + 4];
        blockWidth = file[chunk.Start + 5];
        blockHeight = file[chunk.Start + 6];
        pixel = format == 4 ? 1 : format == 5 || format == 6 ? 2 : format == 8 ? 4 : 0;
        if (pixel == 0) throw new InvalidDataException("Unsupported ZMBV pixel format " + format);
        if (compressed)
        {
          var joined = new MemoryStream();
          joined.Write(file, chunk.Start + 9, chunk.Length - 9); // 7 header + 2 zlib
          for (int m = n + 1; m < chunks.Count; m++)
          {
            if (chunks[m].Length == 0) continue;
            if ((file[chunks[m].Start] & 1) != 0) break;
            joined.Write(file, chunks[m].Start + 1, chunks[m].Length - 1);
          }
          joined.Position = 0;
          inflate?.Dispose();
          inflate = new DeflateStream(joined, CompressionMode.Decompress);
        }
      }
      if (pixel == 0) throw new InvalidDataException("The clip does not start with a key frame.");
      if (!compressed)
      {
        int skip = key ? 7 : 1;
        plain = new MemoryStream(file, chunk.Start + skip, chunk.Length - skip);
      }
      Stream input = compressed ? (Stream)inflate : plain;

      var current = new byte[Width * Height * pixel];
      if (key)
      {
        if (pixel == 1) Read(input, palette, 0, 768);
        Read(input, current, 0, current.Length);
      }
      else
      {
        if ((flags & 2) != 0)
        {
          var change = new byte[768];
          Read(input, change, 0, 768);
          for (int i = 0; i < 768; i++) palette[i] ^= change[i];
        }
        int columns = (Width + blockWidth - 1) / blockWidth;
        int rows = (Height + blockHeight - 1) / blockHeight;
        var vectors = new byte[(columns * rows * 2 + 3) & ~3];
        Read(input, vectors, 0, vectors.Length);
        var difference = new byte[blockWidth * blockHeight * pixel];
        int v = 0;
        for (int top = 0; top < Height; top += blockHeight)
          for (int left = 0; left < Width; left += blockWidth)
          {
            int first = (sbyte)vectors[v], second = (sbyte)vectors[v + 1];
            v += 2;
            bool xor = (first & 1) != 0;
            int dx = first >> 1, dy = second >> 1;
            int w = Math.Min(blockWidth, Width - left), h = Math.Min(blockHeight, Height - top);
            if (xor) Read(input, difference, 0, w * h * pixel);
            int d = 0;
            for (int y = top; y < top + h; y++)
              for (int x = left; x < left + w; x++)
              {
                int sx = x + dx, sy = y + dy;
                bool inside = sx >= 0 && sx < Width && sy >= 0 && sy < Height;
                for (int k = 0; k < pixel; k++)
                {
                  int value = inside ? previous[(sy * Width + sx) * pixel + k] : 0;
                  if (xor) value ^= difference[d++];
                  current[(y * Width + x) * pixel + k] = (byte)value;
                }
              }
          }
      }
      previous = current;
      shown = ToRgba(current, pixel, format, palette);
      Frames.Add(shown);
    }
    inflate?.Dispose();
  }

  private byte[] ToRgba(byte[] source, int pixel, int format, byte[] palette)
  {
    var frame = new byte[Width * Height * 4];
    for (int y = 0; y < Height; y++)
      for (int x = 0; x < Width; x++)
      {
        int s = (y * Width + x) * pixel;
        int i = ((Height - 1 - y) * Width + x) * 4;
        if (pixel == 1)
        {
          int c = source[s] * 3;
          frame[i] = palette[c]; frame[i + 1] = palette[c + 1]; frame[i + 2] = palette[c + 2];
        }
        else if (pixel == 4)
        {
          frame[i] = source[s + 2]; frame[i + 1] = source[s + 1]; frame[i + 2] = source[s];
        }
        else
        {
          int c = source[s] | source[s + 1] << 8;
          bool six = format == 6;
          frame[i] = (byte)(((c >> (six ? 11 : 10)) & 31) * 255 / 31);
          frame[i + 1] = (byte)(six ? ((c >> 5) & 63) * 255 / 63 : ((c >> 5) & 31) * 255 / 31);
          frame[i + 2] = (byte)((c & 31) * 255 / 31);
        }
        frame[i + 3] = 255;
      }
    return frame;
  }

  private static void Read(Stream input, byte[] buffer, int offset, int count)
  {
    while (count > 0)
    {
      int got = input.Read(buffer, offset, count);
      if (got <= 0) throw new EndOfStreamException("The clip is cut off.");
      offset += got;
      count -= got;
    }
  }
}
