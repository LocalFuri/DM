using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

// Part of ViewportLayoutEditor (partial class). Mortar joints behind the text of
// close-up wall inscriptions (owner 2027-01-02). Every joint is painted out
// unless the inscription's own entry in the file keeps it.
public sealed partial class ViewportLayoutEditor
{
  private const string InscriptionJointsPath = "Assets/Editor/InscriptionJoints.json";

  [System.Serializable]
  private sealed class InscriptionJointEntry
  {
    public string key;
    public List<int> keep = new List<int>(); // viewport columns left as in DOS
  }

  [System.Serializable]
  private sealed class InscriptionJointStore
  {
    public List<InscriptionJointEntry> inscriptions = new List<InscriptionJointEntry>();
  }

  private InscriptionJointStore inscriptionJoints;
  private readonly Dictionary<string, List<int>> foundInscriptionJoints =
      new Dictionary<string, List<int>>();
  // Ticked or unticked but not yet applied.
  private readonly Dictionary<string, List<int>> draftInscriptionKeeps =
      new Dictionary<string, List<int>>();

  private string InscriptionJointKey(WallInscriptionEntry entry)
  {
    return previewDungeonLevel + ":" + entry.x + "," + entry.y + ":" + entry.dir;
  }

  // False when the file exists but cannot be read; it is then never written.
  private bool TryLoadInscriptionJoints()
  {
    if (inscriptionJoints != null) return true;
    if (!File.Exists(InscriptionJointsPath))
    {
      inscriptionJoints = new InscriptionJointStore();
      return true;
    }
    try
    {
      inscriptionJoints = JsonUtility.FromJson<InscriptionJointStore>(
          File.ReadAllText(InscriptionJointsPath));
    }
    catch (System.Exception exception) when (exception is IOException
        || exception is System.ArgumentException)
    {
      Debug.LogError("INSCRIPTION JOINTS: cannot read " + InscriptionJointsPath + ". "
          + exception.Message);
    }
    return inscriptionJoints != null;
  }

  private List<int> KeptInscriptionJoints(string key)
  {
    if (draftInscriptionKeeps.TryGetValue(key, out List<int> draft)) return draft;
    if (!TryLoadInscriptionJoints()) return new List<int>();
    InscriptionJointEntry saved = inscriptionJoints.inscriptions.Find(e => e.key == key);
    return saved != null ? saved.keep : new List<int>();
  }

  // A joint is a column that is dark over the whole block; it and its two
  // edges take the stone 8 pixels beside them.
  private void PaintOutInscriptionJoints(WallInscriptionEntry entry, Color32[] pixels,
      int left, int right, int bottom, int top)
  {
    left = Mathf.Max(left, 9);
    right = Mathf.Min(right, DungeonViewportWidth - 10);
    bottom = Mathf.Max(bottom, 0);
    top = Mathf.Min(top, PreviewHeight - 1);
    var joints = new List<int>();
    for (int x = left; x <= right; x++)
    {
      int dark = 0;
      for (int y = bottom; y <= top; y++)
      {
        Color32 c = pixels[y * PreviewWidth + x];
        if (c.r == 109 && c.g == 109 && c.b == 109) dark++;
      }
      if (dark * 5 >= (top - bottom + 1) * 4) joints.Add(x);
    }
    string key = InscriptionJointKey(entry);
    foundInscriptionJoints[key] = joints;
    List<int> keep = KeptInscriptionJoints(key);
    foreach (int joint in joints)
    {
      if (keep.Contains(joint)) continue;
      for (int y = bottom; y <= top; y++)
        for (int x = joint - 1; x <= joint + 1; x++)
          pixels[y * PreviewWidth + x] = pixels[y * PreviewWidth + x + (joint < 112 ? 8 : -8)];
    }
  }

  private static GUIStyle InscriptionFieldStyle(bool differs)
  {
    if (!differs) return EditorStyles.numberField;
    var style = new GUIStyle(EditorStyles.numberField);
    style.normal.textColor = Color.red;
    style.hover.textColor = Color.red;
    style.focused.textColor = Color.red;
    style.active.textColor = Color.red;
    return style;
  }

  private bool SavedInscriptionJointRemoved(string key, int joint)
  {
    if (!TryLoadInscriptionJoints()) return true;
    InscriptionJointEntry saved = inscriptionJoints.inscriptions.Find(e => e.key == key);
    return saved == null || !saved.keep.Contains(joint);
  }

  // One checkbox per joint found behind this text; ticked means painted out.
  private bool DrawInscriptionJointRow(WallInscriptionEntry entry)
  {
    string key = InscriptionJointKey(entry);
    if (!foundInscriptionJoints.TryGetValue(key, out List<int> joints) || joints.Count == 0)
      return false;
    bool changed = false;
    EditorGUILayout.BeginHorizontal();
    GUILayout.Label("Remove joint at column", GUILayout.Width(150f));
    foreach (int joint in joints)
    {
      List<int> keep = KeptInscriptionJoints(key);
      bool removed = !keep.Contains(joint);
      Color previousColor = GUI.contentColor;
      if (removed != SavedInscriptionJointRemoved(key, joint)) GUI.contentColor = Color.red;
      bool ticked = EditorGUILayout.ToggleLeft(joint.ToString(), removed, GUILayout.Width(50f));
      GUI.contentColor = previousColor;
      if (ticked == removed) continue;
      var draft = new List<int>(keep);
      if (removed) draft.Add(joint);
      else draft.Remove(joint);
      draftInscriptionKeeps[key] = draft;
      changed = true;
    }
    EditorGUILayout.EndHorizontal();
    return changed;
  }

  private void SaveInscriptionJoints(WallInscriptionEntry entry)
  {
    string key = InscriptionJointKey(entry);
    if (!draftInscriptionKeeps.TryGetValue(key, out List<int> draft)) return;
    if (!TryLoadInscriptionJoints()) return;
    inscriptionJoints.inscriptions.RemoveAll(e => e.key == key);
    if (draft.Count > 0)
      inscriptionJoints.inscriptions.Add(new InscriptionJointEntry { key = key, keep = draft });
    File.WriteAllText(InscriptionJointsPath, JsonUtility.ToJson(inscriptionJoints, true));
    draftInscriptionKeeps.Remove(key);
  }
}
