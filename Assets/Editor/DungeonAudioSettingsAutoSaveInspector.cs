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

// Saves audio settings as soon as a field changes in the Inspector. This keeps
// the usual Inspector layout and does not modify or replace the sound system.
[CustomEditor(typeof(DungeonAudioSettings))]
public sealed class DungeonAudioSettingsAutoSaveInspector : Editor
{
  protected override bool ShouldHideOpenButton() => true;

  public override void OnInspectorGUI()
  {
    serializedObject.Update();
    EditorGUI.BeginChangeCheck();
    DrawPropertiesExcluding(serializedObject, "m_Script");
    bool changed = EditorGUI.EndChangeCheck();
    bool applied = serializedObject.ApplyModifiedProperties();
    if (changed || applied)
    {
      EditorUtility.SetDirty(target);
      AssetDatabase.SaveAssetIfDirty(target);
    }
  }
}

