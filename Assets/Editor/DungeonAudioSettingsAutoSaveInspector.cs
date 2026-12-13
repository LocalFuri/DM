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
  private static readonly (string category, string label, string clip, string volume)[] EventSounds =
  {
    ("Champion Mirror", "Exit Sound", "championExitSound", "championExitVolume"),
    ("Champion Mirror", "Resurrect Sound", "championResurrectSound", "championResurrectVolume"),
    ("Consuming", "Apple", "appleEatingSound", "appleEatingVolume"),
    ("Consuming", "Bread", "breadEatingSound", "breadEatingVolume"),
    ("Consuming", "Swallow", "swallowEatingSound", "swallowEatingVolume"),
    ("Magic", "Spell Cast", "spellCastSound", "spellCastVolume"),
    ("Dungeon", "Floor Switch", "switchSound", "switchVolume"),
    ("Items", "Throw", "itemThrowSound", "itemThrowVolume"),
    ("Items", "Weapon Impact", "weaponImpactSound", "weaponImpactVolume"),
    ("Items", "Other Item Impact", "otherItemImpactSound", "otherItemImpactVolume")
  };

  private string[] audioClipPaths;
  private string audioSearch = string.Empty;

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
    Rect searchRow = EditorGUILayout.GetControlRect();
    Rect searchField = EditorGUI.PrefixLabel(searchRow, new GUIContent("Search Clips"));
    searchField.width = Mathf.Min(searchField.width, searchRow.width * 0.25f);
    audioSearch = EditorGUI.TextField(searchField, audioSearch);
    EditorGUILayout.Space();

    EditorGUI.BeginChangeCheck();
    DrawSoundCategories();
    if (string.IsNullOrEmpty(audioSearch))
    {
      EditorGUILayout.Space();
      EditorGUILayout.LabelField("Impact by Distance", EditorStyles.boldLabel);
      DrawDistanceVolume("F1", "itemImpactF1Volume");
      DrawDistanceVolume("F2", "itemImpactF2Volume");
      DrawDistanceVolume("F3", "itemImpactF3Volume");
    }

    bool changed = EditorGUI.EndChangeCheck();
    bool applied = serializedObject.ApplyModifiedProperties();
    if (changed || applied)
    {
      EditorUtility.SetDirty(target);
      AssetDatabase.SaveAssetIfDirty(target);
    }
  }

  private void DrawEventSoundRow(string text, string clipName, string volumeName)
  {
    SerializedProperty clip = serializedObject.FindProperty(clipName);
    SerializedProperty volume = serializedObject.FindProperty(volumeName);
    var row = DrawCompactSoundRow(text, clip.tooltip);
    clip.objectReferenceValue = EditorGUI.ObjectField(row.picker, clip.objectReferenceValue, typeof(AudioClip), false);
    volume.floatValue = Mathf.Clamp01(EditorGUI.DelayedFloatField(row.volume, volume.floatValue));
    using (new EditorGUI.DisabledScope(clip.objectReferenceValue == null))
    {
      if (GUI.Button(row.preview, new GUIContent("▶", "Preview " + text)))
        ViewportLayoutEditor.PlayEditorPreviewClip(clip.objectReferenceValue as AudioClip, volume.floatValue);
    }
  }

  private void DrawDistanceVolume(string text, string propertyName)
  {
    SerializedProperty volume = serializedObject.FindProperty(propertyName);
    var row = GetSoundRowRects();
    DrawSoundLabel(row.label, text, volume.tooltip);
    volume.floatValue = Mathf.Clamp01(EditorGUI.DelayedFloatField(row.volume, volume.floatValue));
  }

  private static (Rect label, Rect picker, Rect volume, Rect preview) GetSoundRowRects()
  {
    Rect row = EditorGUILayout.GetControlRect();
    row.width = Mathf.Min(row.width, 440f);
    Rect preview = new Rect(row.xMax - 24f, row.y, 24f, row.height);
    Rect volume = new Rect(preview.xMin - 50f, row.y, 46f, row.height);
    Rect picker = new Rect(volume.xMin - 100f, row.y, 96f, row.height);
    row.xMax = picker.xMin - 4f;
    return (row, picker, volume, preview);
  }

  private static (Rect picker, Rect volume, Rect preview) DrawCompactSoundRow(string name, string tooltip)
  {
    var row = GetSoundRowRects();
    float labelWidth = DrawSoundLabel(row.label, name, tooltip);
    float offset = row.label.width - labelWidth;
    row.picker.x -= offset;
    row.volume.x -= offset;
    row.preview.x -= offset;
    return (row.picker, row.volume, row.preview);
  }

  private static float DrawSoundLabel(Rect rect, string name, string tooltip)
  {
    const int maximumLabelCharacters = 30;
    int length = name.Length > maximumLabelCharacters ? maximumLabelCharacters - 1 : name.Length;
    var content = new GUIContent(length < name.Length ? name.Substring(0, length) + "…" : name, tooltip);
    while (length > 0 && EditorStyles.label.CalcSize(content).x > rect.width)
      content.text = name.Substring(0, --length) + "…";
    EditorGUI.LabelField(rect, content);
    return Mathf.Min(rect.width, EditorStyles.label.CalcSize(content).x);
  }

  private static string GetAudioCategory(string name)
  {
    if (name.StartsWith("Attack_", System.StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("Move_", System.StringComparison.OrdinalIgnoreCase)
        || name.Equals("Death", System.StringComparison.OrdinalIgnoreCase)) return "Monster";
    switch (name.ToUpperInvariant())
    {
      case "APPLE": case "BREAD": case "EATING": case "SWALLOW": return "Consuming";
      case "POP04": case "RESURRECTSND": case "HARPUP": return "Champion Mirror";
      case "COMBAT_ATTACK": case "METALLIC_THUD": case "WOODEN_THUD": return "Items";
    }
    if (name.StartsWith("Door", System.StringComparison.OrdinalIgnoreCase)
        || name.Equals("Switch", System.StringComparison.OrdinalIgnoreCase)) return "Dungeon";
    if (name.StartsWith("Champion_Damaged_", System.StringComparison.OrdinalIgnoreCase)
        || name.Equals("Party_Damaged", System.StringComparison.OrdinalIgnoreCase)) return "Damage";
    return "Other";
  }

  private bool MatchesAudioSearch(string value)
  {
    return value.IndexOf(audioSearch, System.StringComparison.OrdinalIgnoreCase) >= 0;
  }

  private void DrawSoundCategories()
  {
    if (audioClipPaths == null)
    {
      string[] guids = AssetDatabase.FindAssets("t:AudioClip", new[] { "Assets/Audio" });
      audioClipPaths = System.Array.ConvertAll(guids, AssetDatabase.GUIDToAssetPath);
      System.Array.Sort(audioClipPaths, (left, right) =>
          System.StringComparer.OrdinalIgnoreCase.Compare(Path.GetFileName(left), Path.GetFileName(right)));
    }

    var categories = new SortedSet<string>(System.StringComparer.OrdinalIgnoreCase);
    var assigned = new Dictionary<AudioClip, string>();
    var events = new List<(string category, string label, string clip, string volume)>();
    foreach (var sound in EventSounds)
    {
      var clip = serializedObject.FindProperty(sound.clip).objectReferenceValue as AudioClip;
      if (clip != null) assigned.TryAdd(clip, sound.category);
      if (MatchesAudioSearch(sound.label) || (clip != null && MatchesAudioSearch(clip.name)))
      {
        categories.Add(sound.category);
        events.Add(sound);
      }
    }

    var overridden = new HashSet<AudioClip>();
    SerializedProperty overrides = serializedObject.FindProperty("clipOverrides");
    for (int i = 0; i < overrides.arraySize; i++)
    {
      var source = overrides.GetArrayElementAtIndex(i).FindPropertyRelative("source").objectReferenceValue as AudioClip;
      if (source != null) overridden.Add(source);
    }

    var clips = new List<(string category, string path, bool isOverride)>();
    foreach (string path in audioClipPaths)
    {
      string name = Path.GetFileNameWithoutExtension(path);
      if (!MatchesAudioSearch(name)) continue;
      AudioClip clip = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
      if (clip == null) continue;
      bool isAssigned = assigned.TryGetValue(clip, out string category);
      if (isAssigned && !overridden.Contains(clip)) continue;
      if (!isAssigned) category = GetAudioCategory(name);
      categories.Add(category);
      clips.Add((category, path, isAssigned));
    }

    foreach (string category in categories)
    {
      EditorGUILayout.Space();
      EditorGUILayout.LabelField(category, EditorStyles.boldLabel);
      foreach (var sound in events)
        if (sound.category == category)
          DrawEventSoundRow(sound.label, sound.clip, sound.volume);
      foreach (var clip in clips)
        if (clip.category == category)
          DrawLibrarySoundRow(clip.path, clip.isOverride);
    }
  }

  private void DrawLibrarySoundRow(string path, bool isOverride)
  {
    string name = Path.GetFileNameWithoutExtension(path);
    AudioClip original = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
    if (original == null) return;
    SerializedProperty overrides = serializedObject.FindProperty("clipOverrides");
    int index = 0;
    while (index < overrides.arraySize
        && overrides.GetArrayElementAtIndex(index).FindPropertyRelative("source").objectReferenceValue != original)
      index++;
    SerializedProperty entry = index < overrides.arraySize ? overrides.GetArrayElementAtIndex(index) : null;
    var replacement = entry?.FindPropertyRelative("replacement").objectReferenceValue as AudioClip;
    float volume = entry?.FindPropertyRelative("volume").floatValue ?? 1f;

    var row = DrawCompactSoundRow(isOverride ? name + " (clip override)" : name, path);
    EditorGUI.BeginChangeCheck();
    var selected = EditorGUI.ObjectField(row.picker, replacement != null ? replacement : original,
        typeof(AudioClip), false) as AudioClip;
    float newVolume = Mathf.Clamp01(EditorGUI.DelayedFloatField(row.volume, volume));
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
    if (GUI.Button(row.preview, new GUIContent("▶", "Preview " + name)))
    {
      serializedObject.ApplyModifiedProperties();
      ViewportLayoutEditor.PlayEditorPreviewClip(original);
    }
  }
}
