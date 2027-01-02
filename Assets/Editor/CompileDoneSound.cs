using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using UnityEditor;

// Owner 2027-01-02: a short tone when Claude writes its "done" file, not on a
// Unity compile. The file is
// checked on a timer thread, so it does not depend on Unity having the focus.
[InitializeOnLoad]
internal static class CompileDoneSound
{
  [DllImport("kernel32.dll")]
  private static extern bool Beep(uint frequency, uint milliseconds);

  private static readonly string DoneFile = Path.GetFullPath("Library/ClaudeDone.txt");
  private static DateTime lastDone = File.GetLastWriteTimeUtc(DoneFile);
  private static readonly Timer timer;

  static CompileDoneSound()
  {
    timer = new Timer(_ => CheckDoneFile(), null, 1000, 1000);
    AssemblyReloadEvents.beforeAssemblyReload += () => timer.Dispose();
  }

  private static void Play() => Beep(165, 400);

  private static void CheckDoneFile()
  {
    DateTime written = File.GetLastWriteTimeUtc(DoneFile);
    if (written == lastDone) return;
    lastDone = written;
    Play();
  }
}
