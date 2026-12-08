using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using DM.Dungeon;
using DM.Heroes;
using DM.Rendering;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

// Saves edits to the audio settings asset as soon as a field changes.
[CustomEditor(typeof(DungeonAudioSettings))]
public sealed class DungeonAudioSettingsAutoSaveInspector : Editor
{
  private string[] audioClipPaths;
  private string audioSearch = string.Empty;
  private bool audioLibraryExpanded;

  private void OnEnable()
  {
    EditorApplication.projectChanged += InvalidateAudioLibrary;
  }

  private void OnDisable()
  {
    EditorApplication.projectChanged -= InvalidateAudioLibrary;
  }

  private void InvalidateAudioLibrary()
  {
    audioClipPaths = null;
    Repaint();
  }

  protected override bool ShouldHideOpenButton() => true;

  public override void OnInspectorGUI()
  {
    serializedObject.Update();
    EditorGUI.BeginChangeCheck();
    SerializedProperty property = serializedObject.GetIterator();
    bool enterChildren = true;
    while (property.NextVisible(enterChildren))
    {
      enterChildren = false;
      if (property.name == "m_Script") continue;

      string labelText = property.displayName;
      if (property.name.StartsWith("champion", System.StringComparison.Ordinal)
          && labelText.StartsWith("Champion ", System.StringComparison.Ordinal))
        labelText = labelText.Substring("Champion ".Length);
      var label = new GUIContent(labelText, property.tooltip);

      if (property.propertyType == SerializedPropertyType.Float)
      {
        if (property.name == "itemImpactF1Volume")
        {
          EditorGUILayout.Space();
          EditorGUILayout.LabelField("Thrown Item Impact by Distance", EditorStyles.boldLabel);
        }
        Rect row = EditorGUILayout.GetControlRect();
        EditorGUI.BeginProperty(row, label, property);
        Rect valueRect = EditorGUI.PrefixLabel(row, label);
        valueRect.width = Mathf.Min(valueRect.width, 56f);
        float value = EditorGUI.DelayedFloatField(valueRect, property.floatValue);
        if (!Mathf.Approximately(value, property.floatValue))
          property.floatValue = Mathf.Clamp01(value);
        EditorGUI.EndProperty();
      }
      else
        EditorGUILayout.PropertyField(property, label,
            GUILayout.MaxWidth(EditorGUIUtility.labelWidth + 128f));
    }
    DrawAudioLibrary();
    bool changed = EditorGUI.EndChangeCheck();
    bool applied = serializedObject.ApplyModifiedProperties();
    if (changed || applied)
    {
      EditorUtility.SetDirty(target);
      AssetDatabase.SaveAssetIfDirty(target);
    }
  }

  private void DrawAudioLibrary()
  {
    EditorGUILayout.Space();
    audioLibraryExpanded = EditorGUILayout.Foldout(audioLibraryExpanded, "Audio Library", true);
    if (!audioLibraryExpanded) return;

    if (audioClipPaths == null)
    {
      string[] guids = AssetDatabase.FindAssets("t:AudioClip", new[] { "Assets/Audio" });
      audioClipPaths = System.Array.ConvertAll(guids, AssetDatabase.GUIDToAssetPath);
      System.Array.Sort(audioClipPaths, (left, right) =>
          System.StringComparer.OrdinalIgnoreCase.Compare(Path.GetFileName(left), Path.GetFileName(right)));
    }

    audioSearch = EditorGUILayout.TextField("Search clips", audioSearch);
    foreach (string path in audioClipPaths)
    {
      string name = Path.GetFileNameWithoutExtension(path);
      if (name.IndexOf(audioSearch, System.StringComparison.OrdinalIgnoreCase) < 0) continue;

      AudioClip original = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
      if (original == null) continue;
      SerializedProperty overrides = serializedObject.FindProperty("clipOverrides");
      int index = 0;
      while (index < overrides.arraySize
          && overrides.GetArrayElementAtIndex(index).FindPropertyRelative("source").objectReferenceValue != original)
        index++;
      SerializedProperty entry = index < overrides.arraySize ? overrides.GetArrayElementAtIndex(index) : null;
      var replacement = entry?.FindPropertyRelative("replacement").objectReferenceValue as AudioClip;
      float volume = entry?.FindPropertyRelative("volume").floatValue ?? 1f;

      Rect row = EditorGUILayout.GetControlRect();
      Rect preview = new Rect(row.xMax - 24f, row.y, 24f, row.height);
      Rect volumeField = new Rect(preview.xMin - 50f, row.y, 46f, row.height);
      Rect picker = new Rect(volumeField.xMin - 100f, row.y, 96f, row.height);
      row.xMax = picker.xMin - 4f;
      string displayName = name;
      var content = new GUIContent(displayName, path);
      while (displayName.Length > 0 && EditorStyles.label.CalcSize(content).x > row.width)
      {
        displayName = displayName.Substring(0, displayName.Length - 1);
        content.text = displayName + "…";
      }
      EditorGUI.LabelField(row, content);
      EditorGUI.BeginChangeCheck();
      var selected = EditorGUI.ObjectField(picker, replacement != null ? replacement : original,
          typeof(AudioClip), false) as AudioClip;
      float newVolume = Mathf.Clamp01(EditorGUI.DelayedFloatField(volumeField, volume));
      if (EditorGUI.EndChangeCheck())
      {
        if (selected == original) selected = null;
        if (selected == null && Mathf.Approximately(newVolume, 1f))
        {
          if (entry != null) overrides.DeleteArrayElementAtIndex(index);
        }
        else
        {
          if (entry == null)
          {
            overrides.InsertArrayElementAtIndex(index);
            entry = overrides.GetArrayElementAtIndex(index);
            entry.FindPropertyRelative("source").objectReferenceValue = original;
          }
          entry.FindPropertyRelative("replacement").objectReferenceValue = selected;
          entry.FindPropertyRelative("volume").floatValue = newVolume;
        }
      }
      if (GUI.Button(preview, new GUIContent("▶", "Preview " + name)))
      {
        serializedObject.ApplyModifiedProperties();
        ViewportLayoutEditor.PlayEditorPreviewClip(original);
      }
    }
  }
}
