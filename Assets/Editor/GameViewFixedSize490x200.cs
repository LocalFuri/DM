#if UNITY_EDITOR
using System;
using System.Reflection;
using UnityEditor;
using UnityEngine;

// Keeps the Game view on the fixed size "!Coder_View (490x200)" after every
// script recompile, domain reload and play-mode change. The size is created
// when it does not exist yet and corrected when its resolution was changed.
[InitializeOnLoad]
public static class GameViewFixedSize490x200
{
  private const string SizeName = "!Coder_View";
  private const int SizeWidth = 490;
  private const int SizeHeight = 200;

  static GameViewFixedSize490x200()
  {
    // Run after the editor layout (and its Game view) exists.
    EditorApplication.delayCall += Apply;
    EditorApplication.playModeStateChanged += state =>
    {
      if (state == PlayModeStateChange.EnteredEditMode
          || state == PlayModeStateChange.EnteredPlayMode)
        EditorApplication.delayCall += Apply;
    };
  }

  [MenuItem("Tools/Game View 490x200", false, 107)]
  public static void Apply()
  {
    try
    {
      Assembly editorAssembly = typeof(Editor).Assembly;
      Type gameViewType = editorAssembly.GetType("UnityEditor.GameView");
      Type sizesType = editorAssembly.GetType("UnityEditor.GameViewSizes");
      Type sizeType = editorAssembly.GetType("UnityEditor.GameViewSize");
      Type sizeKindType = editorAssembly.GetType("UnityEditor.GameViewSizeType");
      if (gameViewType == null || sizesType == null || sizeType == null || sizeKindType == null)
        return;

      Type singletonType = typeof(ScriptableSingleton<>).MakeGenericType(sizesType);
      object sizes = singletonType.GetProperty("instance",
          BindingFlags.Public | BindingFlags.Static).GetValue(null);
      object groupType = sizesType.GetProperty("currentGroupType",
          BindingFlags.Public | BindingFlags.Instance).GetValue(sizes);
      object group = sizesType.GetMethod("GetGroup").Invoke(sizes, new[] { groupType });
      Type groupClass = group.GetType();

      int count = (int)groupClass.GetMethod("GetTotalCount").Invoke(group, null);
      MethodInfo getSize = groupClass.GetMethod("GetGameViewSize");
      int index = -1;
      for (int i = 0; i < count; i++)
      {
        object size = getSize.Invoke(group, new object[] { i });
        string name = (string)sizeType.GetProperty("baseText").GetValue(size);
        if (name != SizeName) continue;
        index = i;
        PropertyInfo width = sizeType.GetProperty("width");
        PropertyInfo height = sizeType.GetProperty("height");
        if ((int)width.GetValue(size) != SizeWidth || (int)height.GetValue(size) != SizeHeight)
        {
          width.SetValue(size, SizeWidth);
          height.SetValue(size, SizeHeight);
        }
        break;
      }

      if (index < 0)
      {
        object fixedKind = Enum.Parse(sizeKindType, "FixedResolution");
        object newSize = Activator.CreateInstance(sizeType,
            new object[] { fixedKind, SizeWidth, SizeHeight, SizeName });
        groupClass.GetMethod("AddCustomSize").Invoke(group, new[] { newSize });
        index = (int)groupClass.GetMethod("GetTotalCount").Invoke(group, null) - 1;
      }

      PropertyInfo selected = gameViewType.GetProperty("selectedSizeIndex",
          BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
      if (selected == null) return;
      foreach (UnityEngine.Object view in Resources.FindObjectsOfTypeAll(gameViewType))
      {
        if (!(view is EditorWindow window)) continue;
        if ((int)selected.GetValue(window) == index) continue;
        selected.SetValue(window, index);
        window.Repaint();
      }
    }
    catch (Exception ex)
    {
      Debug.LogWarning("GameViewFixedSize490x200: could not set the Game view size: " + ex.Message);
    }
  }
}
#endif
