// Shows the level, coordinates and facing of the original DOS Dungeon Master
// (dm.exe of this installation) in the DOSBox title bar. It only reads
// DOSBox's memory and sets the window title. C# 5, so the compiler that comes
// with Windows can build it.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

static class DosCoords
{
  static readonly string[] Facings = { "NORTH", "EAST", "SOUTH", "WEST" };

  // The game's class names are the landmark. The distances to the party's
  // variables come from three memory copies at known positions (2027-01-01).
  static readonly byte[] Landmark = Encoding.ASCII.GetBytes("FIGHTER\0NINJA\0PRIEST\0WIZARD\0");
  const int FacingAt = 0x29CC, XAt = 0x29CE, YAt = 0x2A1A;
  // Followed the party over the stairs (2027-01-01 log).
  const int LevelAt = 0x29C4;

  [StructLayout(LayoutKind.Sequential)]
  struct MemoryInfo
  {
    public IntPtr BaseAddress, AllocationBase;
    public uint AllocationProtect;
    public IntPtr RegionSize;
    public uint State, Protect, Type;
  }

  [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, int id);
  [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
  [DllImport("kernel32.dll")]
  static extern IntPtr VirtualQueryEx(IntPtr process, IntPtr address, out MemoryInfo info, IntPtr length);
  [DllImport("kernel32.dll")]
  static extern bool ReadProcessMemory(IntPtr process, IntPtr address, byte[] buffer, IntPtr size, out IntPtr read);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)]
  static extern bool SetWindowText(IntPtr window, string text);

  class Game
  {
    public IntPtr Process, Landmark;
  }

  static string logPath;

  static void Log(string line)
  {
    try { File.AppendAllText(logPath, DateTime.Now.ToString("HH:mm:ss ") + line + Environment.NewLine); }
    catch (IOException) { }
  }

  static byte[] Bytes(IntPtr process, IntPtr address, int count)
  {
    var data = new byte[count];
    IntPtr read;
    return ReadProcessMemory(process, address, data, (IntPtr)count, out read)
        && read.ToInt64() == count ? data : null;
  }

  // -1 when it cannot be read.
  static int Word(Game game, int offset)
  {
    byte[] data = Bytes(game.Process, (IntPtr)(game.Landmark.ToInt64() + offset), 2);
    return data == null ? -1 : data[0] | data[1] << 8;
  }

  static int IndexOf(byte[] data, byte[] wanted)
  {
    for (int at = 0; at + wanted.Length <= data.Length; at++)
    {
      int k = 0;
      while (k < wanted.Length && data[at + k] == wanted[k]) k++;
      if (k == wanted.Length) return at;
    }
    return -1;
  }

  // The landmark in the first megabyte of one of DOSBox's large memory blocks
  // (the DOS machine's RAM). Zero while the game is not loaded.
  static IntPtr Find(IntPtr process)
  {
    long address = 0x10000;
    var size = (IntPtr)Marshal.SizeOf(typeof(MemoryInfo));
    while (address < 0x7fff0000L)
    {
      MemoryInfo info;
      if (VirtualQueryEx(process, (IntPtr)address, out info, size) == IntPtr.Zero) break;
      long start = info.BaseAddress.ToInt64(), length = info.RegionSize.ToInt64();
      if (length <= 0) break;
      // Committed, private, readable and writable.
      if (info.State == 0x1000 && info.Type == 0x20000 && info.Protect == 0x04
          && length >= 4 * 1024 * 1024)
      {
        byte[] data = Bytes(process, info.BaseAddress, 0x110000);
        int at = data == null ? -1 : IndexOf(data, Landmark);
        if (at >= 0) return (IntPtr)(start + at);
      }
      address = start + length;
    }
    return IntPtr.Zero;
  }

  // Null when the values are not a party position.
  static string Read(Game game)
  {
    int facing = Word(game, FacingAt), x = Word(game, XAt), y = Word(game, YAt);
    if (facing < 0 || facing > 3 || x < 0 || x > 31 || y < 0 || y > 31) return null;
    int level = Word(game, LevelAt);
    if (level < 0 || level > 13) return null;
    return "LEVEL " + level + " - " + x + "," + y + " - " + Facings[facing];
  }

  static int Main()
  {
    bool only;
    using (var mutex = new Mutex(true, "DosCoords", out only))
    {
      if (!only) return 0;
      logPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "DosCoords.log");
      File.WriteAllText(logPath, string.Empty);
      try { Run(); }
      catch (Exception e) { Log("STOPPED: " + e); return 1; }
    }
    return 0;
  }

  static void Run()
  {
    Log("started");
    var games = new Dictionary<int, Game>();
    DateTime lastSeen = DateTime.Now, lastSearch = DateTime.MinValue;

    while (true)
    {
      var running = System.Diagnostics.Process.GetProcessesByName("DOSBox");
      if (running.Length > 0) lastSeen = DateTime.Now;
      else if ((DateTime.Now - lastSeen).TotalMinutes >= 2) break;

      bool search = (DateTime.Now - lastSearch).TotalSeconds >= 3;
      if (search) lastSearch = DateTime.Now;

      var alive = new List<int>();
      foreach (var p in running) alive.Add(p.Id);
      foreach (int id in new List<int>(games.Keys))
        if (!alive.Contains(id))
        {
          CloseHandle(games[id].Process);
          games.Remove(id);
        }

      foreach (var p in running)
      {
        Game game;
        if (!games.TryGetValue(p.Id, out game))
        {
          // Query information and read memory only.
          IntPtr handle = OpenProcess(0x0400 | 0x0010, false, p.Id);
          if (handle == IntPtr.Zero) continue;
          games[p.Id] = game = new Game { Process = handle };
        }
        // Check the landmark each time: the DOSBox may have left the game.
        if (game.Landmark != IntPtr.Zero)
        {
          byte[] there = Bytes(game.Process, game.Landmark, Landmark.Length);
          if (there == null || IndexOf(there, Landmark) != 0) game.Landmark = IntPtr.Zero;
        }
        if (game.Landmark == IntPtr.Zero && search)
        {
          game.Landmark = Find(game.Process);
          if (game.Landmark != IntPtr.Zero) Log("Dungeon Master found in DOSBox " + p.Id);
        }
        if (game.Landmark != IntPtr.Zero)
        {
          string text = Read(game);
          if (text != null && p.MainWindowHandle != IntPtr.Zero)
            SetWindowText(p.MainWindowHandle, text);
        }
        p.Dispose();
      }
      Thread.Sleep(200);
    }
    Log("DOSBox closed, stopping");
  }
}
