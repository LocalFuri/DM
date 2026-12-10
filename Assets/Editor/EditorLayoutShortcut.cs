using System;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;

// Loads the project's editor window layout from EditorLayouts/CodeRed.wlt
// (next to Assets, so it is committed with the project). To update it,
// arrange the windows and use Window > Layouts > Save Layout to File...
// with the same file.
//
// Also selects the '!Coder_View' fixed resolution (320x200 screen + ViewEdit
// info panel) after loading the layout and via Tools > Select Coder Game View
// Size. At startup and after every recompile, DungeonMasterStartup selects
// developmentDefaults.gameView from Progression.json (keep it 490x200). Custom
// Game View sizes live in the user's Unity preferences, not in the project,
// so the size is added there if it is missing. Uses Unity's internal
// GameViewSizes/GameView API through reflection; on failure it only logs.
public static class EditorLayoutShortcut
{
  private const string LayoutRelativePath = "EditorLayouts/CodeRed.wlt";
  private const string CoderSizeLabel = "!Coder_View";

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
    EditorApplication.delayCall += SelectCoderGameViewSize;
  }

  [MenuItem("Tools/Select Coder Game View Size")]
  private static void SelectCoderGameViewSize()
  {
    int width = ViewportLayoutEditor.CoderGameViewWidth;
    int height = ViewportLayoutEditor.CoderGameViewHeight;
    try
    {
      Assembly editor = typeof(Editor).Assembly;
      Type sizesType = editor.GetType("UnityEditor.GameViewSizes");
      Type sizeType = editor.GetType("UnityEditor.GameViewSize");
      Type sizeKindType = editor.GetType("UnityEditor.GameViewSizeType");
      Type gameViewType = editor.GetType("UnityEditor.GameView");
      if (sizesType == null || sizeType == null || sizeKindType == null || gameViewType == null)
      {
        Debug.LogWarning("Coder Game View size: Unity's internal Game View types were not found.");
        return;
      }

      Type singleton = typeof(ScriptableSingleton<>).MakeGenericType(sizesType);
      object sizes = singleton.GetProperty("instance").GetValue(null, null);
      object groupType = sizesType.GetProperty("currentGroupType").GetValue(null, null);
      object group = sizesType.GetMethod("GetGroup").Invoke(sizes, new[] { groupType });
      Type groupClass = group.GetType();

      // Find an existing fixed resolution of this size (any label).
      object fixedKind = Enum.Parse(sizeKindType, "FixedResolution");
      int count = (int)groupClass.GetMethod("GetTotalCount").Invoke(group, null);
      MethodInfo getSize = groupClass.GetMethod("GetGameViewSize");
      int index = -1;
      for (int i = 0; i < count; i++)
      {
        object size = getSize.Invoke(group, new object[] { i });
        if ((int)sizeType.GetProperty("width").GetValue(size, null) == width
            && (int)sizeType.GetProperty("height").GetValue(size, null) == height
            && Equals(sizeType.GetProperty("sizeType").GetValue(size, null), fixedKind))
        {
          index = i;
          break;
        }
      }

      if (index < 0)
      {
        object newSize = Activator.CreateInstance(
            sizeType, fixedKind, width, height, CoderSizeLabel);
        groupClass.GetMethod("AddCustomSize").Invoke(group, new[] { newSize });
        sizesType.GetMethod("SaveToHDD")?.Invoke(sizes, null);
        index = (int)groupClass.GetMethod("GetTotalCount").Invoke(group, null) - 1;
      }

      EditorWindow gameView = EditorWindow.GetWindow(gameViewType, false, null, false);
      PropertyInfo selected = gameViewType.GetProperty("selectedSizeIndex",
          BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
      if (selected != null && selected.CanWrite)
        selected.SetValue(gameView, index, null);
      else
        gameViewType.GetMethod("SizeSelectionCallback",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            ?.Invoke(gameView, new object[] { index, null });
      gameView.Repaint();
    }
    catch (Exception e)
    {
      Debug.LogWarning("Coder Game View size: could not select " + width + "x" + height
          + " (" + e.GetType().Name + ": " + e.Message + ").");
    }
  }
}
