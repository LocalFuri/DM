using System;
using System.Globalization;
using System.IO;

// Owner 2027-01-02: every transfer from the DOS save keeps a copy of it in the
// project's DosSaves folder, named "DosSave yyyy.MM.dd v01.dat" (v02, v03 ... that day).
namespace DM.Dos
{
  public static class DosSaveCopy
  {
    // Returns the copy's path. A save equal to the day's newest copy is not
    // copied a second time.
    public static string Keep(string savePath, string projectFolder)
    {
      byte[] save;
      using (var stream = new FileStream(savePath, FileMode.Open, FileAccess.Read,
          FileShare.ReadWrite))
      using (var copy = new MemoryStream())
      {
        stream.CopyTo(copy);
        save = copy.ToArray();
      }

      string folder = Path.Combine(projectFolder, "DosSaves");
      Directory.CreateDirectory(folder);
      string start = "DosSave " + DateTime.Now.ToString("yyyy.MM.dd", CultureInfo.InvariantCulture)
          + " v";
      int newest = 0;
      foreach (string file in Directory.GetFiles(folder, start + "*.dat"))
        if (int.TryParse(Path.GetFileNameWithoutExtension(file).Substring(start.Length),
                out int number))
          newest = Math.Max(newest, number);

      string Named(int number) => Path.Combine(folder, start + number.ToString("00") + ".dat");
      if (newest > 0 && Same(Named(newest), save)) return Named(newest);
      string path = Named(newest + 1);
      using (var stream = new FileStream(path, FileMode.CreateNew)) // never overwrites
        stream.Write(save, 0, save.Length);
      return path;
    }

    private static bool Same(string path, byte[] save)
    {
      if (!File.Exists(path)) return false;
      byte[] old = File.ReadAllBytes(path);
      if (old.Length != save.Length) return false;
      for (int i = 0; i < old.Length; i++)
        if (old[i] != save[i]) return false;
      return true;
    }
  }
}
