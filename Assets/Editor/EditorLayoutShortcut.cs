using System.IO;
using UnityEditor;
using UnityEngine;

// Loads the project's editor window layout from EditorLayouts/CodeRed.wlt
// (next to Assets, so it is committed with the project). To update it,
// arrange the windows and use Window > Layouts > Save Layout to File...
// with the same file.
public static class EditorLayoutShortcut
{
  private const string LayoutRelativePath = "EditorLayouts/CodeRed.wlt";

  [MenuItem("Tools/Load CodeRed Layout")]
  private static void LoadCodeRedLayout()
  {
    string fullPath = Path.GetFullPath(
        Path.Combine(Application.dataPath, "..", LayoutRelativePath));
    if (!File.Exists(fullPath))
    {
      Debug.LogError("Load CodeRed Layout: file not found: " + fullPath);
      return;
    }

    EditorUtility.LoadWindowLayout(fullPath);
  }
}
