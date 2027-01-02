using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using DM.Champions;
using DM.Dungeon;
using DM.Heroes;
using DM.Rendering;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

// Part of ViewportLayoutEditor (partial class). Movement, keyboard and mouse input, Game view dispatch, teleports.
// Calibration constants written by Apply buttons and the REF block stay in
// ViewportLayoutEditor.cs, because the editor rewrites that file.
public partial class ViewportLayoutEditor
{

  private void PlayNavigationBlockedSound(bool wallCollision)
  {
    if (wallCollision ? !WallBlockedSoundEnabled : !DoorMotionBlockedSoundEnabled)
      return;
    double now = EditorApplication.timeSinceStartup;
    if (wallCollision && now < nextWallBlockedSoundTime) return;
    AudioClip clip = AssetDatabase.LoadAssetAtPath<AudioClip>(NavigationBlockedSoundPath);
    if (clip != null)
    {
      navigationBlockedSoundMissingReported = false;
      if (wallCollision)
        nextWallBlockedSoundTime = now + System.Math.Max(0.2, clip.length);
      PlayEditorPreviewClip(clip);
    }
    else if (!navigationBlockedSoundMissingReported)
    {
      navigationBlockedSoundMissingReported = true;
      LogMissingArtworkCyan("NAVIGATION SOUND: missing " + NavigationBlockedSoundPath + " (no fallback)");
    }
  }

  private bool CanExecuteNavigation(bool isTurn)
  {
    // Check before stairs transitions or navigation cooldowns. No queued move.
    double now = GameTime;
    if (isTurn)
    {
      if (now < s_nextTurningAllowedTime) return false;
      s_nextTurningAllowedTime = now + TurningDelaySeconds;
    }
    else
    {
      if (now < s_nextMovementAllowedTime) return false;
    }
    return true;
  }

  private int ApplyPreviewPartyStepStamina()
  {
    previewLastPartyMoveTick = previewGameTick;
    int slowestTicks = 1;
    bool hasChampion = false;
    for (int slot = 0; slot < 4; slot++)
    {
      HeroDefinition hero = GetResurrectedPartyChampion(slot);
      if (hero?.Resources == null || hero.Attributes == null || GetPreviewChampionHealth(hero) <= 0)
        continue;

      hasChampion = true;
      int load = GetChampionCurrentLoadTenths(hero);
      int capacity = GetChampionMaximumLoadTenths(hero);
      int cost = 1 + 3 * load / capacity;
      previewChampionStamina[hero.Name] = Mathf.Max(0, GetChampionStaminaTenths(hero) - cost);

      // Movement uses the capacity after paying the attempt's stamina cost.
      capacity = GetChampionMaximumLoadTenths(hero);
      int ticks = load > capacity ? 4 + 4 * (load - capacity) / capacity
          : load * 8 > capacity * 5 ? 3 : 2;
      if (HasPreviewChampionSpeedBoots(hero))
        ticks--;
      slowestTicks = Mathf.Max(slowestTicks, ticks);
    }
    return hasChampion ? slowestTicks : 2;
  }

  [InitializeOnLoadMethod]
  private static void RegisterInspectorRightClickOpen()
  {
    EditorApplication.CallbackFunction audioSettingsHandler = HandleAudioSettingsShortcut;
    RemoveViewEditGlobalEventHandler(audioSettingsHandler);
    AddViewEditGlobalEventHandler(audioSettingsHandler);

    EditorApplication.CallbackFunction handler = HandleInspectorRightClickOpen;
    RemoveViewEditGlobalEventHandler(handler);
    AddViewEditGlobalEventHandler(handler);

    EditorApplication.CallbackFunction autoOpenHandler = HandleGameViewClickAutoOpen;
    RemoveViewEditGlobalEventHandler(autoOpenHandler);
    AddViewEditGlobalEventHandler(autoOpenHandler);

    // When ViewEdit and Dungeon Features are both open, a right-click anywhere
    // inside the Dungeon Features editor closes Dungeon Features.  Keep this
    // in ViewportLayoutEditor.cs so no DungeonFeatureEditor source change is
    // required.
    EditorApplication.CallbackFunction closeDungeonFeaturesHandler =
        HandleDungeonFeaturesRightClickClose;
    RemoveViewEditGlobalEventHandler(closeDungeonFeaturesHandler);
    AddViewEditGlobalEventHandler(closeDungeonFeaturesHandler);

  }

  private static void HandleAudioSettingsShortcut()
  {
    Event input = Event.current;
    if (input == null || input.type != EventType.KeyDown || input.keyCode != KeyCode.A
        || !input.alt || input.shift || input.control || input.command)
      return;

    EditorWindow focused = focusedWindow;
    string windowType = focused?.GetType().FullName;
    bool audioInspector = windowType == "UnityEditor.InspectorWindow"
        && Selection.activeObject is DungeonAudioSettings;
    bool previewFocused = focused is ViewportLayoutEditor
        || (windowType == "UnityEditor.GameView" && FindOpenViewEditWindow() != null);
    if (!audioInspector && !previewFocused) return;

    input.Use();
    OpenDungeonAudioSettings();
  }

  private static void HandleDungeonFeaturesRightClickClose()
  {
    TryCloseDungeonFeaturesUnderMouse();
  }

  /// <summary>
  /// Close Dungeon Features when a right-click's screen position lies inside
  /// that window's screen rectangle. The event may be delivered to ViewEdit
  /// when ViewEdit overlaps Dungeon Features, so the test uses screen space
  /// rather than which pane received the event.
  /// </summary>
  private static bool TryCloseDungeonFeaturesUnderMouse()
  {
    if (!HasOpenInstances<ViewportLayoutEditor>())
      return false;

    Event current = Event.current;
    if (current == null)
      return false;

    // Unity can turn the RMB event into ContextClick before a later handler
    // sees it. rawType keeps the original mouse event. ContextClick does not
    // always report button 1.
    bool rightClick =
        ((current.type == EventType.MouseDown
            || current.rawType == EventType.MouseDown)
            && current.button == 1)
        || current.type == EventType.ContextClick
        || current.rawType == EventType.ContextClick;
    if (!rightClick)
      return false;

    Vector2 screenMouse = GUIUtility.GUIToScreenPoint(current.mousePosition);

    EditorWindow dungeonFeatures = null;
    EditorWindow[] windows = Resources.FindObjectsOfTypeAll<EditorWindow>();
    for (int i = 0; i < windows.Length; ++i)
    {
      EditorWindow candidate = windows[i];
      if (!IsDungeonFeaturesWindow(candidate))
        continue;

      if (candidate.position.Contains(screenMouse))
      {
        dungeonFeatures = candidate;
        break;
      }
    }

    if (dungeonFeatures == null)
      return false;

    current.Use();
    EditorWindow windowToClose = dungeonFeatures;
    EditorApplication.delayCall += () =>
    {
      if (windowToClose != null)
        windowToClose.Close();
    };
    return true;
  }

  private static void HandleInspectorRightClickOpen()
  {
    Event current = Event.current;
    if (current == null
        || current.type != EventType.MouseDown
        || current.button != 1)
    {
      return;
    }

    EditorWindow hovered = mouseOverWindow;
    if (!IsInspectorWindow(hovered))
      return;

    current.Use();
    OpenCoveringInspector(hovered.position);
  }

  // Owner 2026-12-31: the game runs inside ViewEdit, so a left click on the
  // Game view starts it when it is closed, as a tab behind the Inspector. That
  // first click only starts it.
  private static void HandleGameViewClickAutoOpen()
  {
    Event current = Event.current;
    if (current == null || current.type != EventType.MouseDown || current.button != 0
        || Application.isPlaying)
      return;
    EditorWindow gameView = GetCurrentExecutingGameView();
    if (gameView == null || FindOpenViewEditWindow() != null)
      return;
    current.Use();
    EditorApplication.delayCall += () => OpenBehindInspector(gameView);
  }

  internal static void OpenBehindInspector(EditorWindow gameView)
  {
    if (FindOpenViewEditWindow() != null)
      return;
    EditorWindow inspector = FindInspectorWindow();
    if (inspector == null)
    {
      Debug.LogError("ViewEdit: no Inspector window to open behind; press Alt+V.");
      return;
    }
    GetWindow<ViewportLayoutEditor>("ViewEdit", false, inspector.GetType());
    inspector.Focus(); // brings the Inspector tab back to the front
    if (gameView != null)
      gameView.Focus();
  }

  /// <summary>
  /// Either thumb mouse button (IMGUI button 3 or 4) opens Dungeon Features
  /// from ViewEdit and focuses its Search item field after maximization.
  /// The previous left-button double-click shortcut remains disabled.
  /// </summary>
  private bool HandleViewEditRearMouseButton()
  {
    Event current = Event.current;
    if (current == null
        || current.type != EventType.MouseDown
        || (current.button != 3 && current.button != 4))
    {
      return false;
    }

    current.Use();
    EditorApplication.delayCall += OpenDungeonFeaturesMaximized;
    return true;
  }

  /// <summary>
  /// Right-clicking anywhere inside ViewEdit toggles the minimap on/off.
  /// </summary>

  private bool HandleViewEditRightClick()
  {
    Event current = Event.current;
    if (current == null
        || current.type != EventType.MouseDown
        || current.button != 1)
    {
      return false;
    }

    previewMiniMapMuted = !previewMiniMapMuted;
    current.Use();
    Repaint();
    return true;
  }
  /// <summary>
  /// Right-click anywhere in ViewEdit scrolls to the top and focuses the
  /// Search Pieces text field. Does not open a popup or change Enabled flags.
  /// </summary>
  private void HandleViewEditRightClickHome()
  {
    Event current = Event.current;
    if (current == null)
      return;

    bool rightPressed =
        current.type == EventType.MouseDown && current.button == 1;
    if (!rightPressed && current.type != EventType.ContextClick)
      return;

    editorScroll = Vector2.zero;
    pieceSearchFamilyIndex = 0;
    focusSearchPieces = true;
    current.Use();
    Repaint();
  }

  private void HandlePieceSearchKeyboard()
  {
    Event current = Event.current;
    if (current.type != EventType.KeyDown)
      return;

    if (focusedWindow != this)
      return;

    if (current.keyCode != KeyCode.Escape)
      return;

    if (pieceSearchFamilyIndex == 0)
      return;

    pieceSearchFamilyIndex = 0;
    current.Use();
    GUI.FocusControl(null);
    Repaint();
  }

  /// <summary>
  /// Piece-card checkbox that toggles only from mouse clicks. Keyboard
  /// events are ignored and the control is not allowed to keep focus, so
  /// End/Page Down/arrows/Space cannot change Enabled or Mirror.
  /// </summary>
  private static bool DrawMouseOnlyToggle(
      string label,
      bool value,
      bool pieceEnabled,
      params GUILayoutOption[] options)
  {
    Rect rowRect = EditorGUILayout.GetControlRect(
        true,
        EditorGUIUtility.singleLineHeight,
        options);
    Rect toggleRect = EditorGUI.PrefixLabel(rowRect, new GUIContent(label));
    toggleRect.width = 16f;

    Event current = Event.current;
    bool isMirror = label == "Mirror" || label == "Mirror Horizontally";
    if (current != null
        && current.type == EventType.MouseDown
        && current.button == 0
        && toggleRect.Contains(current.mousePosition))
    {
      value = !value;
      GUI.changed = true;
      current.Use();
    }

    // Shared Unity checkbox chrome. Colored fills are
    // inset so they cannot cover the PrefixLabel or change hit-testing.
    GUI.Toggle(toggleRect, false, GUIContent.none, EditorStyles.toggle);

    Color checkColor = new Color(0.2f, 1.0f, 0.2f);
    bool showChecked = value;
    if (pieceEnabled && showChecked && isMirror)
    {
      EditorGUI.DrawRect(InsetToggleFillRect(toggleRect), new Color(1f, 140f / 255f, 0f));
      checkColor = Color.black;
    }

    if (showChecked)
    {
      GUIStyle checkStyle = new GUIStyle(EditorStyles.label)
      {
        alignment = TextAnchor.MiddleCenter,
        fontStyle = FontStyle.Bold,
        fontSize = 13,
        padding = new RectOffset(0, 0, 0, 1)
      };
      checkStyle.normal.textColor = checkColor;
      GUI.Label(toggleRect, "✓", checkStyle);
    }

    // This custom toggle never takes keyboard focus, preserving ViewEdit's
    // End/Page Down/arrows/Space navigation behavior.
    return value;
  }

  /// <summary>
  /// Compact mouse-only toggle for feature rows. The checkbox is placed
  /// immediately after its caption instead of using Unity's global prefix
  /// label width. This keeps rows visually tight: Enabled [ ] Mirror [ ].
  /// </summary>
  private static bool DrawCompactMouseOnlyToggle(
      string label,
      bool value,
      bool isMirror)
  {
    float labelWidth = EditorStyles.label.CalcSize(new GUIContent(label)).x;
    GUILayout.Label(label, GUILayout.Width(labelWidth));

    Rect toggleRect = GUILayoutUtility.GetRect(
        16f,
        EditorGUIUtility.singleLineHeight,
        GUILayout.Width(16f),
        GUILayout.ExpandWidth(false));

    Event current = Event.current;
    if (current != null
        && current.type == EventType.MouseDown
        && current.button == 0
        && toggleRect.Contains(current.mousePosition))
    {
      value = !value;
      GUI.changed = true;
      current.Use();
    }

    GUI.Toggle(toggleRect, false, GUIContent.none, EditorStyles.toggle);

    if (value)
    {
      Color checkColor = new Color(0.2f, 1.0f, 0.2f);
      if (isMirror)
      {
        EditorGUI.DrawRect(
            InsetToggleFillRect(toggleRect),
            new Color(1f, 140f / 255f, 0f));
        checkColor = Color.black;
      }

      GUIStyle checkStyle = new GUIStyle(EditorStyles.label)
      {
        alignment = TextAnchor.MiddleCenter,
        fontStyle = FontStyle.Bold,
        fontSize = 13,
        padding = new RectOffset(0, 0, 0, 1)
      };
      checkStyle.normal.textColor = checkColor;
      GUI.Label(toggleRect, "✓", checkStyle);
    }

    GUILayout.Space(1f);
    return value;
  }

  private void HandlePreviewFacingKeyboard()
  {
    if (IsGamePaused) return;
    if (EditorGUIUtility.editingTextField) return; // numpad digits are being typed
    Event current = Event.current;
    if (current.type != EventType.KeyDown)
      return;

    if (!s_viewEditGlobalNavDispatch && focusedWindow != this)
      return;

    // Numpad 7/9 are the ViewEdit turn keys. Do not let a stale
    // TextField/DelayedIntField focus block direction changes.
    DungeonFacing nextFacing;
    KeyCode key = current.keyCode;
    switch (key)
    {
      case KeyCode.Keypad7:
        // Numpad 7 is the ViewEdit LEFT-TURN key. Turn 90 degrees left relative
        // to the current facing; do not force an absolute map direction.
        nextFacing = TurnPreviewFacingLeft(previewFacing);
        break;
      case KeyCode.Keypad9:
        nextFacing = TurnPreviewFacingRight(previewFacing);
        break;
      default:
        return;
    }

    if (!CanExecuteNavigation(true))
    {
      current.Use();
      return;
    }

    if (TryTransitionFromStairsTurnInput())
    {
      current.Use();
      return;
    }

    if (nextFacing != previewFacing)
    {
      // Preserve Preview X / Preview Y; only facing changes.
      SwitchPreviewPose(previewX, previewY, nextFacing);
      // Numpad 7 must not refocus the window. Game View repaint and Focus()
      // were trading the keyboard after this key.
      if (!s_viewEditGlobalNavDispatch && key != KeyCode.Keypad7)
        TryRefocusPreviewWindow();
    }

    current.Use();
  }

  private void HandlePreviewStrafeKeyboard()
  {
    if (IsGamePaused) return;
    if (EditorGUIUtility.editingTextField) return; // numpad digits are being typed
    Event current = Event.current;
    if (current.type != EventType.KeyDown)
      return;

    if (!s_viewEditGlobalNavDispatch && focusedWindow != this)
      return;

    // ViewEdit reserves numpad 4/6 for player-facing-relative strafe.
    // 4 moves 90 degrees to the left of the direction arrow; 6 moves
    // 90 degrees to its right. Preview Facing itself does not change.
    int localX;
    switch (current.keyCode)
    {
      case KeyCode.Keypad4:
        localX = -1;
        break;
      case KeyCode.Keypad6:
        localX = 1;
        break;
      default:
        return;
    }

    current.Use();
    TryPreviewNavigateRelative(localX, 0);

    if (!s_viewEditGlobalNavDispatch)
      TryRefocusPreviewWindow();
  }

  private void HandlePreviewMoveKeyboard()
  {
    if (IsGamePaused) return;
    if (EditorGUIUtility.editingTextField) return; // numpad digits are being typed
    Event current = Event.current;
    if (current.type != EventType.KeyDown)
      return;

    if (!s_viewEditGlobalNavDispatch && focusedWindow != this)
      return;

    // Numpad 8/5 move the party (owner 2027-01-01). 8 moves in the
    // direction of the green facing triangle; 5 moves exactly opposite it.
    // Both go through TryPreviewNavigateRelative so a stair destination is
    // accepted the same way as the on-screen pad.
    int localY;
    switch (current.keyCode)
    {
      case KeyCode.Keypad8:
        localY = 1;
        break;
      case KeyCode.Keypad5:
        localY = -1;
        break;
      default:
        return;
    }

    current.Use();
    TryPreviewNavigateRelative(0, localY);
    if (!s_viewEditGlobalNavDispatch)
      TryRefocusPreviewWindow();
  }

  /// <summary>
  /// Compatibility cleanup for callbacks queued by an older script domain.
  /// New navigation does not schedule this method.
  /// </summary>
  private void RestoreViewEditKeyboardFocus()
  {
    EditorApplication.delayCall -= RestoreViewEditKeyboardFocus;
    if (this == null || EditorGUIUtility.editingTextField)
      return;

    Focus();
  }

  private static void RegisterViewEditGlobalNavigation()
  {
    s_viewEditGlobalNavOwners++;
    if (s_viewEditGlobalNavCallbackAdded)
      return;

    AddViewEditGlobalEventHandler(ViewEditGlobalNavHandler);
    AddViewEditBeforeEventProcessedHandler();
    AssemblyReloadEvents.beforeAssemblyReload += HideHeldItemPointerOverlay;
    EditorApplication.quitting += HideHeldItemPointerOverlay;
    if (!s_gameViewPointerUpdateAdded)
    {
      EditorApplication.update += EnsureGameViewPointerHook;
      s_gameViewPointerUpdateAdded = true;
    }

    EnsureGameViewPointerHook();
    s_viewEditGlobalNavCallbackAdded = true;
  }

  private static void UnregisterViewEditGlobalNavigation()
  {
    s_viewEditGlobalNavOwners--;
    if (s_viewEditGlobalNavOwners > 0)
      return;

    s_viewEditGlobalNavOwners = 0;
    if (!s_viewEditGlobalNavCallbackAdded)
      return;

    RemoveViewEditGlobalEventHandler(ViewEditGlobalNavHandler);
    RemoveViewEditBeforeEventProcessedHandler();
    AssemblyReloadEvents.beforeAssemblyReload -= HideHeldItemPointerOverlay;
    EditorApplication.quitting -= HideHeldItemPointerOverlay;
    if (s_gameViewPointerUpdateAdded)
    {
      EditorApplication.update -= EnsureGameViewPointerHook;
      s_gameViewPointerUpdateAdded = false;
    }

    RemoveGameViewPointerHook();
    s_viewEditGlobalNavCallbackAdded = false;
  }


  private static char GetEnglishReincarnationCharacter(Event input)
  {
#if UNITY_EDITOR_WIN
    // Resolve the key position through the active Windows layout, then
    // interpret that position using the US QWERTY rows.
    System.IntPtr layout = GetKeyboardLayout(0);
    short virtualKey = VkKeyScanEx(input.character, layout);
    if (virtualKey != -1)
    {
      uint scan = MapVirtualKeyEx((uint)(virtualKey & 0xFF), 0, layout);
      if (scan >= 0x10 && scan <= 0x19) return "QWERTYUIOP"[(int)scan - 0x10];
      if (scan >= 0x1E && scan <= 0x26) return "ASDFGHJKL"[(int)scan - 0x1E];
      if (scan >= 0x2C && scan <= 0x32) return "ZXCVBNM"[(int)scan - 0x2C];
      switch (scan)
      {
        case 0x27: return input.shift ? ':' : ';';
        case 0x33: return input.shift ? '<' : ',';
        case 0x34: return input.shift ? '>' : '.';
        case 0x39: return ' ';
        default: return '\0';
      }
    }
#endif
    return char.ToUpperInvariant(input.character);
  }

  private static void HandleViewEditGlobalNavigationEvent()
  {
    // GameView.OnGUI invokes globalEventHandler for MouseDown/MouseUp.
    if (TryDispatchViewEditGameViewOnGuiMouse())
      return;

    Event current = Event.current;
    if (current != null && current.type == EventType.KeyDown
        && !current.control && !current.command && !current.alt
        && GetCurrentExecutingGameView() != null)
    {
      ViewportLayoutEditor window = FindOpenViewEditWindow();
      if (window != null && window.championSheetVisible && window.reincarnationNaming)
      {
        char character = GetEnglishReincarnationCharacter(current);
        bool backspace = current.keyCode == KeyCode.Backspace;
        bool confirm = current.keyCode == KeyCode.Return || current.keyCode == KeyCode.KeypadEnter;
        bool allowedCharacter = character >= 'A' && character <= 'Z'
            || character == ' ' || character == ',' || character == '.'
            || character == ';' || character == ':';
        if (confirm || backspace || allowedCharacter)
        {
          if (confirm)
            window.ConfirmReincarnationName();
          else if (backspace)
            window.BackspaceReincarnationName();
          else
            window.AppendReincarnationCharacter(character);
          current.Use();
          return;
        }
      }
    }

    if (current != null
        && current.type == EventType.KeyDown
        && current.keyCode == KeyCode.Escape
        && !(EditorWindow.focusedWindow is AviFrameViewerWindow) // it closes itself
        && TryHandleViewEditEscape())
    {
      current.Use();
      return;
    }

    if (current != null
        && current.type == EventType.KeyDown
        && current.control
        && current.keyCode == KeyCode.KeypadPlus)
    {
      ToggleGameViewZoom100To300();
      current.Use();
      return;
    }

    if (current != null
        && current.type == EventType.KeyDown
        && current.alt)
    {
      if (current.keyCode == KeyCode.KeypadPlus)
      {
        SetGameViewZoomScale(3f);
        current.Use();
        return;
      }

      if (current.keyCode == KeyCode.KeypadMinus)
      {
        SetGameViewZoomScale(1f);
        current.Use();
        return;
      }
    }

    TryDispatchViewEditGlobalNavigation();
  }

  /// <summary>
  /// Ctrl + Numpad+ toggles Game View zoom between 100% (1x) and 300% (3x).
  /// The tiny debounce prevents Unity's two editor event paths from toggling
  /// the same physical key press twice.
  /// </summary>
  private static void ToggleGameViewZoom100To300()
  {
    double now = EditorApplication.timeSinceStartup;
    if (s_lastGameViewZoomToggleTime >= 0.0
        && now - s_lastGameViewZoomToggleTime < 0.08)
    {
      return;
    }

    s_lastGameViewZoomToggleTime = now;

    float currentScale = GetGameViewZoomScale();
    float targetScale = currentScale >= 2f ? 1f : 3f;
    SetGameViewZoomScale(targetScale);
  }

  private static float GetGameViewZoomScale()
  {
    EditorWindow gameView = FindGameViewWindow();
    if (gameView == null)
      return 1f;

    System.Type gameViewType = gameView.GetType();
    FieldInfo zoomAreaField = gameViewType.GetField(
        "m_ZoomArea",
        BindingFlags.Instance | BindingFlags.NonPublic);
    object zoomArea = zoomAreaField != null
        ? zoomAreaField.GetValue(gameView)
        : null;
    if (zoomArea == null)
      return 1f;

    FieldInfo scaleField = zoomArea.GetType().GetField(
        "m_Scale",
        BindingFlags.Instance | BindingFlags.NonPublic);
    if (scaleField == null)
      return 1f;

    object value = scaleField.GetValue(zoomArea);
    if (value is Vector2 scale)
      return scale.x;
    if (value is float scalar)
      return scalar;

    return 1f;
  }

  /// <summary>
  /// Set the Unity Game View zoom slider to an exact scale. Unity 6 keeps
  /// the public UI on an internal ZoomableArea, so use GameView.SnapZoom
  /// when available and fall back to its private scale field.
  /// </summary>
  private static void SetGameViewZoomScale(float scale)
  {
    if (scale <= 0f)
      return;

    EditorWindow gameView = FindGameViewWindow();
    if (gameView == null)
      return;

    System.Type gameViewType = gameView.GetType();

    MethodInfo snapZoom = gameViewType.GetMethod(
        "SnapZoom",
        BindingFlags.Instance | BindingFlags.NonPublic,
        null,
        new[] { typeof(float) },
        null);
    if (snapZoom != null)
    {
      snapZoom.Invoke(gameView, new object[] { scale });
      gameView.Repaint();
      return;
    }

    FieldInfo zoomAreaField = gameViewType.GetField(
        "m_ZoomArea",
        BindingFlags.Instance | BindingFlags.NonPublic);
    object zoomArea = zoomAreaField != null
        ? zoomAreaField.GetValue(gameView)
        : null;
    if (zoomArea == null)
      return;

    FieldInfo scaleField = zoomArea.GetType().GetField(
        "m_Scale",
        BindingFlags.Instance | BindingFlags.NonPublic);
    if (scaleField == null)
      return;

    scaleField.SetValue(zoomArea, Vector2.one * scale);
    gameView.Repaint();
  }

  /// <summary>
  /// GameView.OnGUI mouse path. Unity 6 still draws Game View through IMGUI
  /// OnGUI, which invokes globalEventHandler for left-button down.
  /// </summary>
  private static bool TryDispatchViewEditGameViewOnGuiMouse()
  {
    Event current = Event.current;
    if (current == null
        || (current.type != EventType.MouseDown && current.type != EventType.MouseUp
            && current.type != EventType.MouseDrag)
        || (current.button != 0 && current.button != 1)
        || Application.isPlaying)
    {
      return false;
    }

    EditorWindow gameView = GetCurrentExecutingGameView();
    if (gameView == null)
      return false;

    if (current.button == 1)
      return current.type == EventType.MouseDown
          && DispatchGameViewRightClick(gameView, current.mousePosition, current, null);

    if (current.type == EventType.MouseDrag)
    {
      ViewportLayoutEditor owner = FindOpenViewEditWindow();
      if (owner == null || !owner.dosDoorButtonPressActive) return false;
      owner.UpdateDosDoorButtonPressPointer(gameView, current.mousePosition);
      current.Use();
      return true;
    }

    if (current.type == EventType.MouseUp)
      return DispatchDosDoorButtonRelease(gameView, current.mousePosition, current, null)
          || DispatchGameViewSuspendedThrowRelease(gameView, current.mousePosition)
          || DispatchGameViewChampionEyeRelease(gameView, current.mousePosition, current, null);

#if UNITY_EDITOR_WIN
    // Working clicks use this IMGUI position, so hover is aligned to it.
    if (TryGetHeldItemWindowPointer(gameView, out Vector2 polled))
    {
      // polled already contains the previous correction; measure from raw.
      s_nativePointerCorrection = current.mousePosition - (polled - s_nativePointerCorrection);
    }
#endif

    return DispatchGameViewMovementClick(
        gameView,
        current.mousePosition,
        current,
        null);
  }

  private static void EnsureGameViewPointerHook()
  {
    if (Application.isPlaying || s_viewEditGlobalNavOwners <= 0)
    {
      RemoveGameViewPointerHook();
      return;
    }

    EditorWindow gameView = FindGameViewWindow();
    if (gameView == s_hookedGameView && s_gameViewPointerCallbackAdded)
    {
      PollHeldItemPointerPosition();
      PollSpellRuneHover(gameView);
      return;
    }

    RemoveGameViewPointerHook();
    if (gameView == null)
      return;

    UnityEngine.UIElements.VisualElement root = gameView.rootVisualElement;
    if (root == null)
      return;

    root.RegisterCallback(
        GameViewPointerDownHandler,
        UnityEngine.UIElements.TrickleDown.TrickleDown);
    root.RegisterCallback(
        GameViewPointerUpHandler,
        UnityEngine.UIElements.TrickleDown.TrickleDown);
    root.RegisterCallback<UnityEngine.UIElements.PointerMoveEvent>(GameViewHeldItemPointerMove, UnityEngine.UIElements.TrickleDown.TrickleDown);
    root.RegisterCallback<UnityEngine.UIElements.MouseMoveEvent>(GameViewHeldItemMouseMove, UnityEngine.UIElements.TrickleDown.TrickleDown);
    root.RegisterCallback<UnityEngine.UIElements.PointerLeaveEvent>(GameViewHeldItemPointerLeave);
    s_hookedGameView = gameView;
    s_gameViewPointerCallbackAdded = true;
  }

  private static void RemoveGameViewPointerHook()
  {
    if (s_gameViewPointerCallbackAdded && s_hookedGameView != null)
    {
      UnityEngine.UIElements.VisualElement root =
          s_hookedGameView.rootVisualElement;
      if (root != null)
      {
        root.UnregisterCallback(
            GameViewPointerDownHandler,
            UnityEngine.UIElements.TrickleDown.TrickleDown);
        root.UnregisterCallback(
            GameViewPointerUpHandler,
            UnityEngine.UIElements.TrickleDown.TrickleDown);
        root.UnregisterCallback<UnityEngine.UIElements.PointerMoveEvent>(GameViewHeldItemPointerMove, UnityEngine.UIElements.TrickleDown.TrickleDown);
        root.UnregisterCallback<UnityEngine.UIElements.MouseMoveEvent>(GameViewHeldItemMouseMove, UnityEngine.UIElements.TrickleDown.TrickleDown);
        root.UnregisterCallback<UnityEngine.UIElements.PointerLeaveEvent>(GameViewHeldItemPointerLeave);
      }
    }

    HideHeldItemPointerOverlay();
    s_hookedGameView = null;
    s_gameViewPointerCallbackAdded = false;
  }

  // Unity can swallow Game View move events, so hover polls the pointer.
  private static void PollSpellRuneHover(EditorWindow gameView)
  {
#if UNITY_EDITOR_WIN
    ViewportLayoutEditor owner = FindOpenViewEditWindow();
    if (owner == null) return;
    if (IsHeldItemCursorApplicationActive() && mouseOverWindow == gameView
        && TryGetHeldItemWindowPointer(gameView, out Vector2 polled))
      owner.UpdateSpellRuneHover(gameView, polled);
    else
      owner.SetHoveredSpellRune(-1);
#endif
  }

    private static void HandleGameViewPointerUp(
      UnityEngine.UIElements.PointerUpEvent evt)
  {
    if (evt == null || Application.isPlaying)
      return;

    if (evt.button != 0)
      return;

    EditorWindow gameView = s_hookedGameView;
    if (gameView == null)
      gameView = FindGameViewWindow();
    if (gameView == null)
      return;

    if (DispatchDosDoorButtonRelease(gameView, evt.position, null, evt)) return;
    DispatchGameViewSuspendedThrowRelease(gameView, evt.position);
    DispatchGameViewChampionEyeRelease(
        gameView,
        evt.position,
        null,
        evt);
  }

private static void HandleGameViewPointerDown(
      UnityEngine.UIElements.PointerDownEvent evt)
  {
    if (evt == null || (evt.button != 0 && evt.button != 1)
        || Application.isPlaying)
      return;

    EditorWindow gameView = s_hookedGameView;
    if (gameView == null)
      gameView = FindGameViewWindow();
    if (gameView == null)
      return;

    if (evt.button == 1)
    {
      DispatchGameViewRightClick(gameView, evt.position, null, evt);
      return;
    }

    DispatchGameViewMovementClick(
        gameView,
        evt.position,
        null,
        evt);
  }

  // After a script reload (or any pose change not yet drawn) the Game View
  // still shows the old picture, but the per-frame hit data (mirrors, holders,
  // locks, switches) is empty or belongs to another pose. Redraw first, so the
  // first click works without clicking ViewEdit (owner report 2026-12-11).
  private void EnsureRenderedFrameCurrentForClick()
  {
    if (Application.isPlaying || championSheetVisible)
      return;
    if (renderedDosComposed && editModePreviewTexture != null
        && renderedDosLevel == previewDungeonLevel && renderedDosX == previewX
        && renderedDosY == previewY && renderedDosFacing == previewFacing)
      return;
    RefreshEditModePreview();
  }

  private static bool DispatchGameViewRightClick(EditorWindow gameView, Vector2 windowMouse,
      Event imguiEvent, UnityEngine.UIElements.PointerDownEvent pointerEvent)
  {
    if (IsGamePaused) // F9: only unpausing works
    {
      imguiEvent?.Use();
      pointerEvent?.StopPropagation();
      return true;
    }
    ViewportLayoutEditor window = FindOpenViewEditWindow();
    if (window != null && window.TheEndVisible)
    {
      imguiEvent?.Use();
      pointerEvent?.StopPropagation();
      return true;
    }
    if (window != null && (EditorApplication.timeSinceStartup - window.partyFormationRightHandledAt
        < PartyFormationDuplicatePressSeconds || window.partyFormationCursor != null))
    {
      window.TryReleasePartyFormationCursor();
      window.partyFormationRightHandledAt = EditorApplication.timeSinceStartup;
      imguiEvent?.Use();
      pointerEvent?.StopPropagation();
      return true;
    }

    return DispatchGameViewChampionRightClick(gameView, windowMouse, imguiEvent, pointerEvent)
        || DispatchGameViewDungeonRightClick(gameView, windowMouse, imguiEvent, pointerEvent);
  }

  private static bool DispatchGameViewDungeonRightClick(EditorWindow gameView, Vector2 windowMouse,
      Event imguiEvent, UnityEngine.UIElements.PointerDownEvent pointerEvent)
  {
    ViewportLayoutEditor window = FindOpenViewEditWindow();
    if (window == null || !window.TryGetLogical320x200FromGameView(gameView, windowMouse, out Vector2 logical)
        || (!window.TryDefeatVisibleMonster(logical) && !window.TryDropKeyForClickedLock(logical.x, logical.y)))
      return false;

    if (imguiEvent != null) imguiEvent.Use();
    if (pointerEvent != null) pointerEvent.StopPropagation();
    return true;
  }

  private static EditorWindow FindGameViewWindow()
  {
    EditorWindow[] windows = Resources.FindObjectsOfTypeAll<EditorWindow>();
    if (windows == null)
      return null;

    for (int i = 0; i < windows.Length; i++)
    {
      EditorWindow window = windows[i];
      if (window != null && window.GetType().FullName == "UnityEditor.GameView")
        return window;
    }

    return null;
  }

  /// <summary>
  /// Shared Game View click dispatch for both UITK PointerDown and GameView
  /// OnGUI / globalEventHandler. Hit-tests the 320x200 movement pad.
  /// </summary>
  private static bool DispatchGameViewMovementClick(
      EditorWindow gameView,
      Vector2 windowMouse,
      Event imguiEvent,
      UnityEngine.UIElements.PointerDownEvent pointerEvent)
  {
    if (TryHandleFrozenGameClick(gameView, windowMouse))
    {
      imguiEvent?.Use();
      pointerEvent?.StopPropagation();
      return true;
    }
    ViewportLayoutEditor window = FindOpenViewEditWindow();
    if (window == null || window.layout == null)
      return false;
    window.EnsureRenderedFrameCurrentForClick();

    bool hasLogical = window.TryGetLogical320x200FromGameView(
        gameView,
        windowMouse,
        out Vector2 logical);

    // "The End": only its two buttons take clicks.
    if (window.TheEndVisible)
    {
      if (!hasLogical) return false;
      window.ClickTheEnd(logical);
      imguiEvent?.Use();
      pointerEvent?.StopPropagation();
      return true;
    }

    // Owner 2026-12-31: a click in the 224x136 dungeon view gives the movement
    // keys to the game, also after typing in an editor field.
    if (hasLogical && logical.x >= 0 && logical.x < DungeonViewportWidth
        && logical.y >= 33 && logical.y < 33 + DungeonViewportHeight)
    {
      gameView.Focus();
      EditorGUIUtility.editingTextField = false;
      GUIUtility.keyboardControl = 0;
    }

    // The IMGUI event can be relative to a clipped Game View GUI group.
    // Use the same window coordinates that position the visible formation cursor.
    Vector2 formationMouse = windowMouse;
    Vector2 formationLogical = logical;
    bool hasFormationLogical = hasLogical;
#if UNITY_EDITOR_WIN
    if (imguiEvent != null && window.partyFormationCursor != null
        && TryGetHeldItemWindowPointer(gameView, out formationMouse))
    {
      hasFormationLogical = window.TryGetLogical320x200FromGameView(
          gameView, formationMouse, out formationLogical);
    }
#endif
    if ((imguiEvent != null) != window.partyFormationLeftHandledByImGui
        && EditorApplication.timeSinceStartup - window.partyFormationLeftHandledAt
            < PartyFormationDuplicatePressSeconds)
    {
      imguiEvent?.Use();
      pointerEvent?.StopPropagation();
      return true;
    }

    if (hasFormationLogical
        && window.TryHandlePartyFormationCursor(formationLogical.x, formationLogical.y))
    {
      imguiEvent?.Use();
      pointerEvent?.StopPropagation();
      UpdateHeldItemPointerOverlay(gameView, formationMouse);
      gameView.Repaint();
      window.partyFormationLeftHandledAt = EditorApplication.timeSinceStartup;
      window.partyFormationLeftHandledByImGui = imguiEvent != null;
      return true;
    }

    double now = EditorApplication.timeSinceStartup;
    if (now - s_lastGameViewClickTime < 0.05)
      return false;

    // Drinking uses the Mouth button hitbox before inventory-slot placement
    // attempts to measure the cursor's red marker.
    if (hasLogical && window.TryDrinkHeldPotionAtMouth(logical.x, logical.y))
    {
      s_lastGameViewClickTime = now;
      imguiEvent?.Use();
      pointerEvent?.StopPropagation();
      UpdateHeldItemPointerOverlay(gameView, windowMouse);
      gameView.Repaint();
      return true;
    }

    // Sheet buttons use the Game View event position before applying the
    // held-item overlay conversion, which can move the click out of a button.
    if (hasLogical && (window.TryHandleSaveMenuClick(logical.x, logical.y)
        || window.TryClickChampionDismissIcon(logical.x, logical.y)
        || window.TryClickChampionRecruitmentCancel(logical.x, logical.y)
        || window.TryBeginPreviewScrollReading(logical.x, logical.y)
        || window.TryHandlePreviewSpellClick(logical.x, logical.y)
        || window.TryHandlePreviewActionAreaClick(logical.x, logical.y)
        || (window.championSheetVisible && window.reincarnationNaming
            && window.TryHandleChampionSheetClick(logical.x, logical.y))))
    {
      s_lastGameViewClickTime = now;
      imguiEvent?.Use();
      pointerEvent?.StopPropagation();
      return true;
    }

    Vector2 championLogical = logical;
    bool hasChampionLogical = hasLogical;
#if UNITY_EDITOR_WIN
    // IMGUI can report coordinates relative to a clipped Game View group.
    // Keep direct Game View coordinates for buttons on an open sheet.
    // The overlay conversion is for held items and clicks in the dungeon.
    if (imguiEvent != null && mouseOverWindow == gameView
        && TryGetHeldItemWindowPointer(gameView, out Vector2 nativeWindowMouse)
        && window.TryGetLogical320x200FromGameView(gameView, nativeWindowMouse, out Vector2 nativeLogical)
        && (!window.championSheetVisible || window.HasAnyItemOnCursor())
        // Champion bar with an empty cursor: keep the event position, which is
        // right at every Game View scale (the polled one read 15 px low).
        && (window.HasAnyItemOnCursor()
            || !(hasLogical && logical.y < PartyStatusHeight)))
    {
      championLogical = nativeLogical;
      hasChampionLogical = true;
      if (window.HasAnyItemOnCursor())
      {
        windowMouse = nativeWindowMouse;
        logical = nativeLogical;
        hasLogical = true;
      }
    }
#endif
    // Resolve the party bar before applying inventory-specific hotspot handling.
    bool handledPartyItem = hasChampionLogical && window.HasAnyItemOnCursor()
        && !window.reincarnationNaming
        && window.TryOpenResurrectedChampionSheet(championLogical.x, championLogical.y);

    // When holding champion equipment, target the position of the ACTUAL
    // red hotspot UI Toolkit element, rather than independently interpreting
    // the incoming click's mouse coordinates. The marker is the visual truth.
    if (!handledPartyItem && window.championSheetVisible && window.previewHeldChampionCursor != null)
    {
      // Outside the 320x200 area the cursor overlay is hidden: nothing to
      // measure and nothing to place there, so ignore the click silently.
      if (hasChampionLogical && (championLogical.x < 0f || championLogical.x >= PreviewWidth
          || championLogical.y < 0f || championLogical.y >= PreviewHeight))
        return false;
      // Mouse not over the Game View (e.g. a click in another window, seen by
      // the global event hook): the overlay is hidden, so ignore silently.
      if (mouseOverWindow != gameView)
        return false;
      Vector2 redPixelLogical;
      if (!TryGetRenderedHeldItemHotspotLogical(
              window, gameView, windowMouse, out redPixelLogical))
      {
        Debug.LogError("CHAMPION RED HOTSPOT: Rendered red marker position "
            + "could not be measured; inventory placement aborted."
            // Trace data for the rare failure (2026-12-12).
            + " click320x200=" + (hasChampionLogical ? championLogical.ToString() : "none")
            + " windowMouse=" + windowMouse
            + " overlay=" + (s_heldItemPointerOverlay == null ? "none"
                : s_heldItemPointerOverlay.style.display.value.ToString())
            + " dotBounds=" + (s_heldItemHotspotOverlay == null ? "none"
                : s_heldItemHotspotOverlay.worldBound.ToString())
            + " mouseOverGameView=" + (mouseOverWindow == gameView)
            + " unityActive=" + IsHeldItemCursorApplicationActive()
            + " event=" + (pointerEvent != null ? "UITK" : "IMGUI")
            + " item=" + window.previewHeldChampionCursor.name);
        return false;
      }
      logical = championLogical = redPixelLogical;
      hasLogical = hasChampionLogical = true;
    }

    if (handledPartyItem || (hasChampionLogical
        && window.TryHandleChampionSheetClick(championLogical.x, championLogical.y)))
    {
      s_lastGameViewClickTime = now;
      UpdateHeldItemPointerOverlay(gameView, windowMouse);
      if (imguiEvent != null)
        imguiEvent.Use();

      if (pointerEvent != null)
      {
        pointerEvent.StopPropagation();
        UnityEngine.UIElements.VisualElement pointerTarget =
            pointerEvent.currentTarget as UnityEngine.UIElements.VisualElement
            ?? pointerEvent.target as UnityEngine.UIElements.VisualElement;
        if (pointerTarget != null && pointerTarget.focusController != null)
          pointerTarget.focusController.IgnoreEvent(pointerEvent);
      }

      gameView.Repaint();
      window.Repaint();
      RepaintGameViews();
      return true;
    }


    // D24P: lock clicks must precede ordinary held-item throw/drop dispatch.
    if (hasLogical && window.TryUseHeldKeyOnFrontLock(logical.x, logical.y))
    {
      s_lastGameViewClickTime = now;
      if (imguiEvent != null) imguiEvent.Use();
      if (pointerEvent != null) pointerEvent.StopPropagation();
      UpdateHeldItemPointerOverlay(gameView, windowMouse);
      gameView.Repaint(); window.Repaint(); RepaintGameViews();
      return true;
    }

    if (hasLogical && window.TryFillHeldContainerAtFountain(logical.x, logical.y))
    {
      s_lastGameViewClickTime = now;
      if (imguiEvent != null) imguiEvent.Use();
      if (pointerEvent != null) pointerEvent.StopPropagation();
      UpdateHeldItemPointerOverlay(gameView, windowMouse);
      return true;
    }

    if (hasLogical && window.TryPlayWallSwitchClick(logical))
    {
      s_lastGameViewClickTime = now;
      if (imguiEvent != null) imguiEvent.Use();
      if (pointerEvent != null) pointerEvent.StopPropagation();
      return true;
    }

    if (hasLogical && window.TryBeginDosDoorButtonPress(gameView, logical.x, logical.y))
    {
      s_lastGameViewClickTime = now;
      if (imguiEvent != null) imguiEvent.Use();
      if (pointerEvent != null) pointerEvent.StopPropagation();
      gameView.Repaint(); window.Repaint(); RepaintGameViews();
      return true;
    }

    if (hasLogical && window.TryReturnHeldTorchToVisibleHolder(logical.x, logical.y))
    {
      s_lastGameViewClickTime = now;
      if (imguiEvent != null)
        imguiEvent.Use();
      if (pointerEvent != null)
        pointerEvent.StopPropagation();
      gameView.Repaint();
      window.Repaint();
      RepaintGameViews();
      return true;
    }

    if (hasLogical && window.TryPickupVisibleFloorItem(logical.x, logical.y))
    {
      s_lastGameViewClickTime = now;
      if (imguiEvent != null) imguiEvent.Use();
      if (pointerEvent != null) pointerEvent.StopPropagation();
      UpdateHeldItemPointerOverlay(gameView, windowMouse);
      gameView.Repaint(); window.Repaint(); RepaintGameViews();
      return true;
    }

    if (hasLogical && window.TryPickupGroundTorchAt(logical.x, logical.y))
    {
      s_lastGameViewClickTime = now;
      if (imguiEvent != null) imguiEvent.Use();
      if (pointerEvent != null) pointerEvent.StopPropagation();
      UpdateHeldItemPointerOverlay(gameView, windowMouse);
      gameView.Repaint();
      window.Repaint();
      RepaintGameViews();
      return true;
    }

    // Recesses consume their own click before the general wall-drop region.
    if (hasLogical && (window.TryDropHeldItemInRecess(logical.x, logical.y)
        || window.TryThrowHeldItemFromViewport(logical.x, logical.y)))
    {
      s_lastGameViewClickTime = now;
      if (imguiEvent != null) imguiEvent.Use();
      if (pointerEvent != null) pointerEvent.StopPropagation();
      UpdateHeldItemPointerOverlay(gameView, windowMouse);
      gameView.Repaint(); window.Repaint(); RepaintGameViews();
      return true;
    }

    if (hasLogical && window.TryDropHeldChampionSword(logical.x, logical.y))
    {
      s_lastGameViewClickTime = now;
      if (imguiEvent != null) imguiEvent.Use();
      if (pointerEvent != null) pointerEvent.StopPropagation();
      UpdateHeldItemPointerOverlay(gameView, windowMouse);
      gameView.Repaint(); window.Repaint(); RepaintGameViews();
      return true;
    }

    if (hasLogical && window.TryDropHeldFloorItem(logical.x, logical.y))
    {
      s_lastGameViewClickTime = now;
      if (imguiEvent != null) imguiEvent.Use();
      if (pointerEvent != null) pointerEvent.StopPropagation();
      gameView.Repaint(); window.Repaint(); RepaintGameViews();
      return true;
    }

    if (hasLogical && window.TryDropHeldTorchOnFloor(logical.x, logical.y))
    {
      s_lastGameViewClickTime = now;
      if (imguiEvent != null) imguiEvent.Use();
      if (pointerEvent != null) pointerEvent.StopPropagation();
      gameView.Repaint();
      window.Repaint();
      RepaintGameViews();
      return true;
    }

    if (hasLogical && window.TryPickupVisibleTorchAt(logical.x, logical.y))
    {
      s_lastGameViewClickTime = now;
      if (imguiEvent != null)
        imguiEvent.Use();
      if (pointerEvent != null)
        pointerEvent.StopPropagation();
      // Create the visual immediately at the click location. Waiting for the
      // next PointerMove is unreliable in IMGUI-backed Unity GameViews.
      UpdateHeldItemPointerOverlay(gameView, windowMouse);
      gameView.Repaint();
      window.Repaint();
      RepaintGameViews();
      return true;
    }

    string region = "none";
    if (hasLogical)
      region = GetMovementArrowRegionName(logical.x, logical.y);

    if (region == "none")
    {
      return false;
    }

    s_lastGameViewClickTime = now;
    window.InvokeMovementArrowRegion(region);

    if (imguiEvent != null)
      imguiEvent.Use();

    if (pointerEvent != null)
    {
      pointerEvent.StopPropagation();
      UnityEngine.UIElements.VisualElement pointerTarget =
          pointerEvent.currentTarget as UnityEngine.UIElements.VisualElement
          ?? pointerEvent.target as UnityEngine.UIElements.VisualElement;
      if (pointerTarget != null && pointerTarget.focusController != null)
        pointerTarget.focusController.IgnoreEvent(pointerEvent);
    }

    gameView.Repaint();
    window.Repaint();
    RepaintGameViews();
    return true;
  }

  /// <summary>
  /// Returns the EditorWindow whose OnGUI is currently executing.
  /// </summary>
  private static EditorWindow GetCurrentExecutingGameView()
  {
    const BindingFlags flags =
        BindingFlags.Static | BindingFlags.Instance
        | BindingFlags.Public | BindingFlags.NonPublic;

    System.Type guiViewType = typeof(EditorWindow).Assembly.GetType(
        "UnityEditor.GUIView");
    if (guiViewType != null)
    {
      PropertyInfo currentProperty = guiViewType.GetProperty("current", flags);
      object currentGuiView = currentProperty != null
          ? currentProperty.GetValue(null, null)
          : null;

      if (currentGuiView != null)
      {
        PropertyInfo actualViewProperty = null;
        for (System.Type hostType = currentGuiView.GetType();
             hostType != null && actualViewProperty == null;
             hostType = hostType.BaseType)
        {
          actualViewProperty = hostType.GetProperty(
              "actualView",
              BindingFlags.Instance
                  | BindingFlags.Public
                  | BindingFlags.NonPublic
                  | BindingFlags.DeclaredOnly);
        }

        EditorWindow actualView = actualViewProperty != null
            ? actualViewProperty.GetValue(currentGuiView, null) as EditorWindow
            : null;

        if (actualView != null
            && actualView.GetType().FullName == "UnityEditor.GameView")
        {
          return actualView;
        }
      }
    }

    EditorWindow hovered = mouseOverWindow;
    if (hovered != null
        && hovered.GetType().FullName == "UnityEditor.GameView")
    {
      return hovered;
    }

    EditorWindow focused = focusedWindow;
    if (focused != null
        && focused.GetType().FullName == "UnityEditor.GameView")
    {
      return focused;
    }

    return null;
  }

  /// <summary>
  /// Unity's own GameView conversion: window mouse -> camera render pixels.
  /// Does not require the point to be inside the target, so a miss still logs.
  /// </summary>
  private static bool TryGetGameViewRenderMouse(
      EditorWindow gameView,
      Vector2 mousePosition,
      out Vector2 gamePixel,
      out Vector2 targetSize)
  {
    gamePixel = Vector2.zero;
    targetSize = Vector2.zero;
    if (gameView == null)
      return false;

    System.Type type = gameView.GetType();
    const BindingFlags flags =
        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    PropertyInfo offsetProperty = type.GetProperty("gameMouseOffset", flags);
    PropertyInfo scaleProperty = type.GetProperty("gameMouseScale", flags);
    PropertyInfo targetSizeProperty = type.GetProperty("targetRenderSize", flags);

    if (offsetProperty == null
        || scaleProperty == null
        || targetSizeProperty == null)
    {
      return false;
    }

    object offsetValue = offsetProperty.GetValue(gameView, null);
    object scaleValue = scaleProperty.GetValue(gameView, null);
    object sizeValue = targetSizeProperty.GetValue(gameView, null);

    if (!(offsetValue is Vector2 mouseOffset)
        || !(sizeValue is Vector2 reflectedTargetSize)
        || reflectedTargetSize.x <= 0f
        || reflectedTargetSize.y <= 0f)
    {
      return false;
    }

    float mouseScale;
    try
    {
      mouseScale = System.Convert.ToSingle(scaleValue);
    }
    catch
    {
      mouseScale = 0f;
    }

    if (mouseScale <= 0f)
      return false;

    gamePixel = (mousePosition + mouseOffset) * mouseScale;
    targetSize = reflectedTargetSize;
    return true;
  }

  /// <summary>
  /// Maps a Game View window click onto the Edit Mode 320x200 GameplayRoot.
  /// Uses Unity's GameView render-pixel conversion, then the live centered
  /// 320x200 rect already applied in Edit Mode.
  /// </summary>
  private bool TryGetLogical320x200FromGameView(
      EditorWindow gameView,
      Vector2 windowMouse,
      out Vector2 logical)
  {
    logical = new Vector2(-1f, -1f);
    if (gameView == null)
      return false;

    if (!TryGetGameViewRenderMouse(
            gameView,
            windowMouse,
            out Vector2 gamePixel,
            out Vector2 targetSize))
    {
      return false;
    }

    // Edit Mode forces a centered ConstantPixelSize frame: the info panel at
    // x 0..InfoPanelWidth-1, the 320x200 GameplayRoot right of it, with equal
    // letterboxing; Unity's gameMouseOffset already removed toolbar/zoom.
    logical.x = gamePixel.x - (targetSize.x - (PreviewWidth + InfoPanelWidth)) * 0.5f
        - InfoPanelWidth;
    logical.y = gamePixel.y - (targetSize.y - PreviewHeight) * 0.5f;
    return true;
  }

  private static string GetMovementArrowRegionName(float logicalX, float logicalY)
  {
    const float arrowsX = 233f;
    const float arrowsY = 124f;
    const float arrowsWidth = 87f;
    const float arrowsHeight = 45f;

    if (logicalX < arrowsX
        || logicalX >= arrowsX + arrowsWidth
        || logicalY < arrowsY
        || logicalY >= arrowsY + arrowsHeight)
    {
      return "none";
    }

    int column = Mathf.Clamp(
        Mathf.FloorToInt((logicalX - arrowsX) / (arrowsWidth / 3f)),
        0,
        2);
    int rowFromTop = logicalY < arrowsY + arrowsHeight * 0.5f ? 0 : 1;
    int button = rowFromTop * 3 + column;

    switch (button)
    {
      case 0:
        return "turn-left";
      case 1:
        return "move-forward";
      case 2:
        return "turn-right";
      case 3:
        return "strafe-left";
      case 4:
        return "move-backward";
      case 5:
        return "strafe-right";
      default:
        return "none";
    }
  }

  private void InvokeMovementArrowRegion(string region)
  {
    switch (region)
    {
      case "turn-left":
        PreviewNavigateTurnLeft();
        break;
      case "turn-right":
        PreviewNavigateTurnRight();
        break;
      case "move-forward":
        PreviewNavigateMoveForward();
        break;
      case "move-backward":
        PreviewNavigateMoveBackward();
        break;
      case "strafe-left":
        PreviewNavigateStrafeLeft();
        break;
      case "strafe-right":
        PreviewNavigateStrafeRight();
        break;
    }
  }

  private static bool IsViewEditNavigationKey(KeyCode keyCode)
  {
    switch (keyCode)
    {
      case KeyCode.Keypad8:
      case KeyCode.Keypad5:
      case KeyCode.Keypad4:
      case KeyCode.Keypad6:
      case KeyCode.Keypad7:
      case KeyCode.Keypad9:
        return true;
      default:
        return false;
    }
  }

  private static bool TryDispatchViewEditTurnKeyDirect(KeyCode keyCode)
  {
    if (IsGamePaused) return false;
    if (EditorGUIUtility.editingTextField) return false; // numpad digits are being typed
    if (Application.isPlaying)
      return false;

    ViewportLayoutEditor window = FindOpenViewEditWindow();
    if (window == null || window.layout == null)
      return false;

    // Do not call Focus(), FocusControl, or keyboardControl = 0. The key is
    // consumed below so a text field cannot also act on it.
    s_viewEditDirectTurnDispatch = true;
    try
    {
      switch (keyCode)
      {
        case KeyCode.Keypad7:
          window.PreviewNavigateTurnLeft();
          break;
        case KeyCode.Keypad9:
          window.PreviewNavigateTurnRight();
          break;
        default:
          return false;
      }
    }
    finally
    {
      s_viewEditDirectTurnDispatch = false;
    }

    window.Repaint();
    return true;
  }

  private static void TryDispatchViewEditGlobalNavigation()
  {
    Event current = Event.current;
    if (current == null || current.type != EventType.KeyDown)
      return;

    if (!IsViewEditNavigationKey(current.keyCode))
      return;

    if (Application.isPlaying)
      return;

    if ((current.keyCode == KeyCode.Keypad7 || current.keyCode == KeyCode.Keypad9)
        && current.keyCode == s_lastPreprocessedTurnKey
        && EditorApplication.timeSinceStartup - s_lastPreprocessedTurnTime < 0.1)
    {
      current.Use();
      return;
    }

    // All six navigation keys are reserved for ViewEdit. Do not block the
    // arrows on IMGUI/UI Toolkit text-focus state: that state can remain stale
    // after editing a field and was the cause of apparently dead Up/Down keys.

    ViewportLayoutEditor window = FindOpenViewEditWindow();
    if (window == null || window.layout == null)
      return;

    s_viewEditGlobalNavDispatch = true;
    try
    {
      window.HandlePreviewMoveKeyboard();
      window.HandlePreviewFacingKeyboard();
      window.HandlePreviewStrafeKeyboard();
    }
    finally
    {
      s_viewEditGlobalNavDispatch = false;
    }
  }

  /// <summary>
  /// Recompose for the current pose and push that Texture2D onto the live
  /// Game View dungeon RawImage. Always re-finds the RawImage (no cache).
  /// </summary>
  private void PresentEditModePreviewToGameView()
  {
    if (Application.isPlaying || layout == null || graphics == null)
      return;

    RawImage dungeonImage = FindLiveDungeonViewportRawImage();
    if (dungeonImage == null)
    {
      Debug.LogWarning(
          "PresentEditModePreviewToGameView: DungeonViewport RawImage not found.");
      return;
    }

    cachedViewportImage = dungeonImage;

    EnsureEditModePreviewTexture();
    if (editModePreviewTexture == null)
      return;

    NoteWornItemBonuses();
    ComposeEditModePreview();
    if (editModePreviewTexture == null)
      return;

    editModePreviewTexture.Apply(false);
    SaveDamageSnapshotIfPending();

    StealViewportTextureIfNeeded(dungeonImage);
    ApplyExact320x200EditModePresentation(dungeonImage);

    // Presentation may rebuild hierarchy — resolve the live RawImage again.
    dungeonImage = FindLiveDungeonViewportRawImage();
    if (dungeonImage == null)
      return;

    cachedViewportImage = dungeonImage;

    // Force a reference change so RawImage/Canvas pick up in-place pixel updates.
    // Avoid uvRect / SetAllDirty here — those hit NRE when canvas is unset.
    dungeonImage.texture = Texture2D.whiteTexture;
    dungeonImage.texture = editModePreviewTexture;

    if (dungeonImage.canvas != null)
      Canvas.ForceUpdateCanvases();

    MaintainMovementArrowsPreview();
    RepaintGameViews();
  }

  private static DungeonFacing TurnPreviewFacingLeft(DungeonFacing facing)
  {
    return facing switch
    {
      DungeonFacing.North => DungeonFacing.West,
      DungeonFacing.West => DungeonFacing.South,
      DungeonFacing.South => DungeonFacing.East,
      DungeonFacing.East => DungeonFacing.North,
      _ => facing
    };
  }

  private static DungeonFacing TurnPreviewFacingRight(DungeonFacing facing)
  {
    return facing switch
    {
      DungeonFacing.North => DungeonFacing.East,
      DungeonFacing.East => DungeonFacing.South,
      DungeonFacing.South => DungeonFacing.West,
      DungeonFacing.West => DungeonFacing.North,
      _ => facing
    };
  }

  private static void RepaintGameViews()
  {
    // During direct End/PageDown handling, an explicit GameView.Repaint()
    // can steal EditorWindow focus before the key event finishes. The preview
    // texture is already updated, so let GameView repaint naturally.
    if (s_viewEditDirectTurnDispatch)
      return;

    EditorWindow[] windows =
        Resources.FindObjectsOfTypeAll<EditorWindow>();

    foreach (EditorWindow window in windows)
    {
      if (window != null && window.GetType().Name == "GameView")
        window.Repaint();
    }
  }

  private void DrawPreviewNavigationPad()
  {
    using (new EditorGUI.DisabledScope(Application.isPlaying || layout == null))
    {
      Texture2D arrowsTexture = graphics != null
          ? graphics.GetTexture(DungeonGraphicType.MovementArrows)
          : null;

      // Edit Mode only: draw the real Dungeon Master movement-arrow graphic
      // and place six invisible hit regions directly over its 3x2 cells.
      // Every mouse region calls the exact same navigation methods used by
      // the existing keyboard/editor controls, so there is only one movement
      // path to maintain.
      if (arrowsTexture != null)
      {
        float drawWidth = Mathf.Min(96f, arrowsTexture.width);
        float drawHeight = arrowsTexture.height * (drawWidth / arrowsTexture.width);
        Rect padRect = GUILayoutUtility.GetRect(
            drawWidth,
            drawHeight,
            GUILayout.Width(drawWidth),
            GUILayout.Height(drawHeight));

        GUI.DrawTexture(
            padRect,
            arrowsTexture,
            ScaleMode.StretchToFill,
            true);

        float cellWidth = padRect.width / 3f;
        float cellHeight = padRect.height / 2f;

        Rect turnLeftRect = new Rect(
            padRect.x, padRect.y, cellWidth, cellHeight);
        Rect forwardRect = new Rect(
            padRect.x + cellWidth, padRect.y, cellWidth, cellHeight);
        Rect turnRightRect = new Rect(
            padRect.x + cellWidth * 2f, padRect.y, cellWidth, cellHeight);
        Rect strafeLeftRect = new Rect(
            padRect.x, padRect.y + cellHeight, cellWidth, cellHeight);
        Rect backwardRect = new Rect(
            padRect.x + cellWidth, padRect.y + cellHeight, cellWidth, cellHeight);
        Rect strafeRightRect = new Rect(
            padRect.x + cellWidth * 2f,
            padRect.y + cellHeight,
            cellWidth,
            cellHeight);

        Event current = Event.current;
        if (current.type == EventType.MouseDown
            && current.button == 0
            && padRect.Contains(current.mousePosition))
        {
          if (turnLeftRect.Contains(current.mousePosition))
            PreviewNavigateTurnLeft();
          else if (forwardRect.Contains(current.mousePosition))
            PreviewNavigateMoveForward();
          else if (turnRightRect.Contains(current.mousePosition))
            PreviewNavigateTurnRight();
          else if (strafeLeftRect.Contains(current.mousePosition))
            PreviewNavigateStrafeLeft();
          else if (backwardRect.Contains(current.mousePosition))
            PreviewNavigateMoveBackward();
          else if (strafeRightRect.Contains(current.mousePosition))
            PreviewNavigateStrafeRight();

          current.Use();
          TryRefocusPreviewWindow();
          Repaint();
        }

        return;
      }

      // Fallback only if the movement-arrow texture is unavailable.
      const float buttonWidth = 28f;
      const float buttonHeight = 22f;

      EditorGUILayout.BeginHorizontal();
      if (GUILayout.Button(
              "↶",
              GUILayout.Width(buttonWidth),
              GUILayout.Height(buttonHeight)))
      {
        PreviewNavigateTurnLeft();
        TryRefocusPreviewWindow();
      }

      if (GUILayout.Button(
              "↑",
              GUILayout.Width(buttonWidth),
              GUILayout.Height(buttonHeight)))
      {
        PreviewNavigateMoveForward();
        TryRefocusPreviewWindow();
      }

      if (GUILayout.Button(
              "↷",
              GUILayout.Width(buttonWidth),
              GUILayout.Height(buttonHeight)))
      {
        PreviewNavigateTurnRight();
        TryRefocusPreviewWindow();
      }

      EditorGUILayout.EndHorizontal();

      EditorGUILayout.BeginHorizontal();
      if (GUILayout.Button(
              "←",
              GUILayout.Width(buttonWidth),
              GUILayout.Height(buttonHeight)))
      {
        PreviewNavigateStrafeLeft();
        TryRefocusPreviewWindow();
      }

      if (GUILayout.Button(
              "↓",
              GUILayout.Width(buttonWidth),
              GUILayout.Height(buttonHeight)))
      {
        PreviewNavigateMoveBackward();
        TryRefocusPreviewWindow();
      }

      if (GUILayout.Button(
              "→",
              GUILayout.Width(buttonWidth),
              GUILayout.Height(buttonHeight)))
      {
        PreviewNavigateStrafeRight();
        TryRefocusPreviewWindow();
      }

      EditorGUILayout.EndHorizontal();
    }
  }

  private void ApplyPreviewPoseFromMiniMapClick(int x, int y)
  {
    // Preview Facing is unchanged.
    SwitchPreviewPose(x, y, previewFacing);
    TryRefocusPreviewWindow();
  }

  /// <summary>
  /// Preview navigation only (editor 3×2 pad). Updates X/Y/Facing, applies the
  /// destination pose for display, refreshes preview/minimap. Does not capture
  /// or save pose visibility / layout assets.
  /// </summary>
  private void NavigatePreviewPoseOnly(int newX, int newY, DungeonFacing newFacing)
  {
    if (Application.isPlaying)
      return;

    if (newX == previewX && newY == previewY && newFacing == previewFacing)
      return;

    bool positionChanged = newX != previewX || newY != previewY;

    if (championSheetVisible && (reincarnationNaming
        || (!string.IsNullOrEmpty(championSheetName) && !IsPreviewChampionTaken(championSheetName))))
      PlayChampionExitSound();

    NoteHallPortcullisPassage(previewX, previewY, newX, newY);
    previewX = newX;
    previewY = newY;
    previewFacing = newFacing;
    reincarnationNaming = false;
    championSheetVisible = false;


    SaveSessionPrefs();

    if (previewMiniMap != null)
      previewMiniMap.SetPlayerPose(previewX, previewY, previewFacing);

    // Trigger original party-entry sensors only on a real navigation step.
    if (positionChanged && previewMiniMap != null)
    {
      lastDoorOpeningPreviewTime = GameTime;
      if (previewMiniMap.ActivatePartyEntrySensors(previewX, previewY))
        PlayPressureSwitchSound();
    }

    if (positionChanged && !TryPreviewPitFall() && !TryPreviewStairsTransition())
      HandlePreviewTeleportEntry();

    // Initialize every entered pose through the normal authoritative wall/door renderer.
    ApplyCurrentPoseVisibilityToLayout();

    ResetEditModeViewportLogCache();
    RefreshEditModePreview();
    GUI.changed = true;
    Repaint();
  }

  private void PreviewNavigateTurnLeft()
  {
    if (!CanExecuteNavigation(true)) return;
    if (TryTransitionFromStairsTurnInput()) return;
    NavigatePreviewPoseOnly(
        previewX,
        previewY,
        TurnPreviewFacingLeft(previewFacing));
  }

  private void PreviewNavigateTurnRight()
  {
    if (!CanExecuteNavigation(true)) return;
    if (TryTransitionFromStairsTurnInput()) return;
    NavigatePreviewPoseOnly(
        previewX,
        previewY,
        TurnPreviewFacingRight(previewFacing));
  }

  private void PreviewNavigateMoveForward()
  {
    TryPreviewNavigateRelative(0, 1);
  }

  private void PreviewNavigateMoveBackward()
  {
    TryPreviewNavigateRelative(0, -1);
  }

  private void PreviewNavigateStrafeLeft()
  {
    TryPreviewNavigateRelative(-1, 0);
  }

  private void PreviewNavigateStrafeRight()
  {
    TryPreviewNavigateRelative(1, 0);
  }

  /// <summary>
  /// Facing-local move: +Y forward, -Y back, -X strafe left, +X strafe right.
  /// </summary>
  private void TryPreviewNavigateRelative(int localX, int localY)
  {
    if (!CanExecuteNavigation(false)) return;
    EnsurePreviewMiniMapLoaded();
    if (previewMiniMap == null)
      return;

    int movementTicks = ApplyPreviewPartyStepStamina();
    // Owner 2026-12-13: a tick is one half-square of a flying spell or thrown
    // object, so the fastest party is exactly as fast and never catches up.
    // Default 140 ms = 0.28 s per square, the party's top speed measured in
    // the owner's DOS recording.
    s_nextMovementAllowedTime = GameTime
        + movementTicks * GenericThrowStepSeconds;

    // Backward input on any staircase takes the linked stairs, just like
    // turning. Forward/strafe retain normal movement semantics.
    if (localX == 0 && localY == -1 && TryTransitionFromStairsTurnInput())
      return;

    DungeonMap.GetForwardOffset(
        previewFacing,
        out int forwardX,
        out int forwardY);
    DungeonMap.GetRightOffset(
        previewFacing,
        out int rightX,
        out int rightY);

    int nextX = previewX + forwardX * localY + rightX * localX;
    int nextY = previewY + forwardY * localY + rightY * localX;

    // Stairs are traversable transition tiles in ViewEdit. DungeonMap.CanEnter
    // may reject the raw stairs tile because it is not an ordinary Floor tile,
    // so explicitly allow a tile that carries stairs geometry. The destination
    // pose is entered first; NavigatePreviewPoseOnly then calls
    // TryPreviewStairsTransition(), which loads the adjacent dungeon level.
    bool canEnterDestination = previewMiniMap.CanTraverseTo(nextX, nextY);
    if (!canEnterDestination)
    {
      DungeonTile destinationTile = previewMiniMap.IsInside(nextX, nextY)
          ? previewMiniMap.GetTile(nextX, nextY)
          : null;
      canEnterDestination = destinationTile != null
          && destinationTile.SourceType != DungeonSourceTileType.Door
          && destinationTile.TryGetStairsDirection(out _);
    }

    if (!canEnterDestination)
    {
      DamagePreviewPartyByBump(localX, localY, nextX, nextY);
      // Sound only for solid geometry or the map boundary, not a closed door.
      // Evaluate after the stairs exception so valid transitions remain silent.
      if (!previewMiniMap.IsInside(nextX, nextY)
          || (previewMiniMap.GetTile(nextX, nextY).Type == DungeonTileType.Wall
              && previewMiniMap.GetTile(nextX, nextY).SourceType != DungeonSourceTileType.Door))
        PlayNavigationBlockedSound(true);
      return;
    }

    // Creature occupancy is independent of the current rendered pose or Set toggle.
    // Use the same placement registry as the native monster renderer.
    DosMonsterPlacementRow bumpedMonster = FindPreviewMonsterAt(nextX, nextY);
    if (bumpedMonster != null)
    {
      // Reference bump reaction: turn toward the party, while blocking the step silently.
      if (bumpedMonster.count > 0)
      {
        string facing = GetMonsterStepFacing(previewX - nextX, previewY - nextY).ToString();
        if (bumpedMonster.facing != facing)
        {
          bumpedMonster.facing = facing;
          RefreshEditModePreview();
          RepaintGameViews();
          Repaint();
        }
      }
      return;
    }

    RecordPreviewPartyFootstep(nextX, nextY);
    NavigatePreviewPoseOnly(nextX, nextY, previewFacing);
  }

  // Walking into a wall or closed door (DOS, ReDMCSB COMMAND.C F366): the two
  // champions on that side of the party take the blow. Owner 2027-01-01: show
  // the damage as in DOS, without the sound. Wounds are not built.
  private void DamagePreviewPartyByBump(int localX, int localY, int x, int y)
  {
    if (previewMiniMap.IsInside(x, y)
        && previewMiniMap.GetTile(x, y).Type != DungeonTileType.Wall
        && previewMiniMap.GetTile(x, y).SourceType != DungeonSourceTileType.Door)
      return;

    // Movement forward 0, right 1, back 2, left 3; party cells FL 0, FR 1,
    // BR 2, BL 3, so the side moved to is cells side and side + 1.
    int side = localY > 0 ? 0 : localX > 0 ? 1 : localY < 0 ? 2 : 3;
    var hit = new List<int>();
    for (int i = 0; i < 2; i++)
    {
      int cell = (side + i) & 3;
      int other = (side + 1 - i) & 3;
      // An empty place passes the blow to the nearest living champion.
      int slot = -1;
      foreach (int at in new[] { cell, other, (other + 2) & 3, (cell + 2) & 3 })
      {
        slot = FindLivingChampionSlotAtCell(at);
        if (slot >= 0) break;
      }
      if (slot >= 0 && !hit.Contains(slot)) hit.Add(slot);
    }

    bool shown = false;
    foreach (int slot in hit)
    {
      HeroDefinition hero = GetResurrectedPartyChampion(slot);
      // Attack 1 on torso and legs; the defence counts half.
      int defense = (GetPreviewArmourValue(hero, 3) + GetPreviewArmourValue(hero, 4)) / 2 >> 1;
      int lost = (130 - defense) >> 6;
      if (lost <= 0) continue;
      int health = GetPreviewChampionHealth(hero);
      previewChampionHealth[hero.Name] = Mathf.Max(0, health - lost);
      ShowChampionDamage(hero.Name, lost, 5 * DosMessageAreaSecondsPerTick);
      shown = true;
      if (previewChampionHealth[hero.Name] > 0) continue;
      (pendingDeadDrops ??= new List<(HeroDefinition, int)>()).Add((hero, slot));
      PlayEditorPreviewClip(AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Audio/Scream.wav"));
    }
    if (!shown) return;
    damageSnapshotPending = false; // no screenshot for every bump
    DropPendingDeadChampions();
    RefreshEditModePreview();
    RepaintGameViews();
    Repaint();
  }

  private int FindLivingChampionSlotAtCell(int cell)
  {
    for (int slot = 0; slot < 4; slot++)
    {
      if (partyFormationPositions[slot] != cell) continue;
      HeroDefinition hero = GetResurrectedPartyChampion(slot);
      if (hero?.Resources != null && GetPreviewChampionHealth(hero) > 0) return slot;
    }
    return -1;
  }

  // Turning or backing up on a staircase activates its link, independent
  // of compass direction or dungeon level. Failed links consume the input
  // rather than hiding a connection error by turning or stepping instead.
  private bool TryTransitionFromStairsTurnInput()
  {
    EnsurePreviewMiniMapLoaded();
    if (previewMiniMap == null || !previewMiniMap.IsInside(previewX, previewY))
      return false;
    DungeonTile tile = previewMiniMap.GetTile(previewX, previewY);
    if (tile == null || !tile.TryGetStairsDirection(out _))
      return false;

    if (TryPreviewStairsTransition())
    {
      ApplyCurrentPoseVisibilityToLayout();
      ResetEditModeViewportLogCache();
      RefreshEditModePreview();
      GUI.changed = true;
      Repaint();
    }
    return true;
  }

  private void HandlePreviewTeleportEntry()
  {
    if (previewMiniMap == null) return;
    // A destination may be a teleporter again; each square acts once.
    var visited = new System.Collections.Generic.HashSet<(int, int, int)>();
    bool moved = false, audible = false;
    while (visited.Add((previewDungeonLevel, previewX, previewY))
        && previewMiniMap.TryGetTeleporter(previewX, previewY, out Teleporter teleporter)
        && teleporter.MovesParty)
    {
      var arrival = new Vector2Int(teleporter.X, teleporter.Y);
      if (FindPreviewMonsterAt(teleporter.Level, arrival.x, arrival.y) != null) break;
      if (teleporter.Level != previewDungeonLevel)
      {
        if (!TryLoadPreviewLevel(teleporter.Level, arrival, followParty: true)) break;
        previewLevelJumpText = teleporter.Level.ToString();
      }
      else if (!previewMiniMap.CanEnter(arrival.x, arrival.y)) break;

      previewFacing = TeleporterRules.FacingAfter(previewFacing, teleporter);
      previewX = arrival.x;
      previewY = arrival.y;
      previewMiniMap.SetPlayerPose(previewX, previewY, previewFacing);
      moved = true;
      audible |= teleporter.Audible;
    }
    if (!moved) return;
    previewPartyFootsteps.Clear();
    SaveSessionPrefs();
    if (audible)
      PlayEditorPreviewClip(AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Audio/Buzz.wav"));
  }

  private void MaintainMovementArrowsPreview()
  {
    if (Application.isPlaying)
    {
      RestoreMovementArrowsOverride();
      return;
    }

    if (layout == null
        || graphics == null
        || !presentationOverrideActive)
    {
      RestoreMovementArrowsOverride();
      return;
    }

    if (!TryGetViewportRawImage(out RawImage dungeonImage))
    {
      RestoreMovementArrowsOverride();
      return;
    }

    ViewportPiece arrowsPiece = FindMovementArrowsPiece();
    if (arrowsPiece == null)
    {
      RestoreMovementArrowsOverride();
      return;
    }

    Image arrows = FindMovementArrowsImage();
    if (arrows == null)
      return;

    CaptureMovementArrowsStateIfNeeded(arrows);

    RectTransform arrowsRect = arrows.rectTransform;
    if (arrowsRect.parent != dungeonImage.rectTransform)
      arrowsRect.SetParent(dungeonImage.rectTransform, false);

    MovementArrowsLayout.Apply(
        arrows,
        arrowsPiece.X,
        arrowsPiece.Y,
        arrowsPiece.Enabled);

    arrowsRect.SetAsLastSibling();
    UpdateFrozenArrowShade(arrows);
  }

  private ViewportPiece FindMovementArrowsPiece()
  {
    if (layout == null || layout.Pieces == null)
      return null;

    for (int i = 0; i < layout.Pieces.Count; i++)
    {
      ViewportPiece piece = layout.Pieces[i];
      if (piece != null
          && piece.Graphic == DungeonGraphicType.MovementArrows)
      {
        return piece;
      }
    }

    return null;
  }

  private static Image FindMovementArrowsImage()
  {
    Image[] images = Object.FindObjectsByType<Image>(
        FindObjectsInactive.Include);

    for (int i = 0; i < images.Length; i++)
    {
      Image image = images[i];
      if (image != null && image.gameObject.name == "MovementArrows")
        return image;
    }

    return null;
  }

  private void CaptureMovementArrowsStateIfNeeded(Image arrows)
  {
    if (movementArrowsStateSaved || arrows == null)
      return;

    RectTransform rect = arrows.rectTransform;
    savedMovementArrowsActive = arrows.gameObject.activeSelf;
    savedMovementArrowsParent = rect.parent;
    savedMovementArrowsSiblingIndex = rect.GetSiblingIndex();
    savedMovementArrowsRect = RectTransformSnapshot.Capture(rect);
    savedMovementArrowsPreserveAspect = arrows.preserveAspect;

    Texture texture = arrows.mainTexture;
    if (texture != null)
    {
      savedMovementArrowsFilterTexture = texture;
      savedMovementArrowsFilterMode = texture.filterMode;
      movementArrowsFilterSaved = true;
    }

    cachedMovementArrows = arrows;
    movementArrowsStateSaved = true;
  }

  private void RestoreMovementArrowsOverride()
  {
    if (!movementArrowsStateSaved)
      return;

    Image arrows = cachedMovementArrows;
    if (arrows == null)
      arrows = FindMovementArrowsImage();

    if (arrows != null)
    {
      RectTransform arrowsRect = arrows.rectTransform;

      if (savedMovementArrowsParent != null)
        arrowsRect.SetParent(savedMovementArrowsParent, false);
      else if (arrowsRect.parent != null)
        arrowsRect.SetParent(null, false);

      savedMovementArrowsRect.Apply(arrowsRect);

      int siblingCount = arrowsRect.parent != null
          ? arrowsRect.parent.childCount
          : 0;
      if (siblingCount > 0)
      {
        arrowsRect.SetSiblingIndex(
            Mathf.Clamp(
                savedMovementArrowsSiblingIndex,
                0,
                siblingCount - 1));
      }

      arrows.preserveAspect = savedMovementArrowsPreserveAspect;
      arrows.gameObject.SetActive(savedMovementArrowsActive);
    }

    if (movementArrowsFilterSaved
        && savedMovementArrowsFilterTexture != null)
    {
      savedMovementArrowsFilterTexture.filterMode =
          savedMovementArrowsFilterMode;
    }

    movementArrowsStateSaved = false;
    movementArrowsFilterSaved = false;
    savedMovementArrowsFilterTexture = null;
    savedMovementArrowsParent = null;
    cachedMovementArrows = null;
  }

  private void MovePreviewPursuersBetweenLevels(int sourceLevel, Vector2Int departure, Vector2Int arrival)
  {
    if (!TryGetDosMonsterPreviewData(out DosMonsterPreviewRoot data)) return;
    bool arrivesOnStairs = previewMiniMap.GetTile(arrival.x, arrival.y).TryGetStairsDirection(out _);

    foreach (DosMonsterPlacementRow monster in GetViewEditMonsterPlacements(data))
    {
      if (monster.level != sourceLevel || !monster.lastDetectedParty.HasValue
          || MonsterTuningStore.IsDos(monster.type) // Dos: no pursuit between levels
          || Mathf.Abs(monster.x - departure.x) + Mathf.Abs(monster.y - departure.y) > 2)
        continue;

      Vector2Int lastSeen = monster.lastDetectedParty.Value;
      if (Mathf.Abs(lastSeen.x - departure.x) + Mathf.Abs(lastSeen.y - departure.y) > 1)
        continue;

      if (arrivesOnStairs)
      {
        pendingPursuerStair = arrival;
        pendingStairPursuers.Enqueue(monster);
        continue;
      }

      for (int direction = 0; direction < 4; direction++)
      {
        DungeonMap.GetForwardOffset((DungeonFacing)direction, out int dx, out int dy);
        int x = arrival.x + dx, y = arrival.y + dy;
        if (!IsMonsterSightTileOpen(x, y)) continue;
        DungeonSourceTileType tileType = previewMiniMap.GetTile(x, y).SourceType;
        if ((tileType != DungeonSourceTileType.Floor && tileType != DungeonSourceTileType.Door)
            || FindPreviewMonsterAt(previewDungeonLevel, x, y) != null)
          continue;

        PlacePreviewPursuerOnCurrentLevel(monster, new Vector2Int(x, y), arrival);
        break;
      }
    }
  }

  // Global screen-space calibration, independent of level, tile and facing.
  // A shared side entry applies to both sides; an explicit side entry replaces it.
  // No absolute REF/entries coordinates, signature overrides or saved mirror flags.
  private static string GetStrictDosOffsetKey(string family, int view, out string sharedKey)
  {
    string projection;
    string side = null;
    switch (view)
    {
      case 14: projection = "F1"; break;
      case 10: projection = "F2"; break;
      case 9: projection = "F2Lateral"; side = "Left"; break;
      case 11: projection = "F2Lateral"; side = "Right"; break;
      case 5: projection = "F3"; break;
      case 4: projection = "F3Lateral"; side = "Left"; break;
      case 6: projection = "F3Lateral"; side = "Right"; break;
      case 12: projection = "S1"; side = "Left"; break;
      case 13: projection = "S1"; side = "Right"; break;
      case 7: projection = "S2"; side = "Left"; break;
      case 8: projection = "S2"; side = "Right"; break;
      case 2: projection = "S3"; side = "Left"; break;
      case 3: projection = "S3"; side = "Right"; break;
      case 0: projection = "OuterD3"; side = "Left"; break;
      case 1: projection = "OuterD3"; side = "Right"; break;
      default: throw new System.ArgumentOutOfRangeException(nameof(view));
    }
    sharedKey = "OrnamentProjection:" + family + ":" + projection;
    return side == null ? sharedKey : sharedKey + ":" + side;
  }


  private static string MakePreviewFeatureKey(
      string family,
      int mapX,
      int mapY,
      string wall)
  {
    return (family ?? string.Empty)
        + ":" + mapX
        + ":" + mapY
        + ":" + (wall ?? string.Empty);
  }

  private static string GetStrictDosWallFeatureKey(WallOrnamentPlacement placement, string family)
  {
    string featureFamily = string.Equals(family, "ChampionMirror", System.StringComparison.OrdinalIgnoreCase)
        ? "ChampionMirror" : "Ornament";
    return MakePreviewFeatureKey(featureFamily, placement.x, placement.y, placement.wall);
  }

  private static int GetTeleportHazeTick()
  {
    return (int)(GameTime / TeleportHazeTickSeconds);
  }

  private int NextTeleportHazeRandom(int limit)
  {
    teleportHazeRandomState = unchecked(teleportHazeRandomState * 0xbb40e62du + 11u);
    return (int)((teleportHazeRandomState >> 7) % (uint)limit);
  }

  private void UpdateTeleportHazePreview()
  {
    if (!teleportHazeVisible || EditorApplication.isPlayingOrWillChangePlaymode)
      return;
    if (GetTeleportHazeTick() == drawnTeleportHazeTick)
      return;

    RefreshEditModePreview();
    RepaintGameViews();
  }

  private bool HasTeleportHazeAt(int lane, int depth)
  {
    Viewport17Cell cell = SampleViewport17Cell(lane, depth);
    return cell.IsInside && previewMiniMap.GetTile(cell.MapX, cell.MapY).HasVisibleTeleportHaze;
  }

  private void BlitVisibleTeleportHaze(Color32[] pixels)
  {
    if (previewDisableAllWalls) return; // Hide Walls: ceiling and floor only
    bool center = HasTeleportHazeAt(0, 1);
    bool left = HasTeleportHazeAt(-1, 0);
    bool right = HasTeleportHazeAt(1, 0);
    // One square ahead to either side (owner 2027-01-02, DOS picture).
    bool aheadLeft = HasTeleportHazeAt(-1, 1);
    bool aheadRight = HasTeleportHazeAt(1, 1);
    if (!center && !left && !right && !aheadLeft && !aheadRight)
      return;

    Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(TeleportHazePath);
    if (texture == null || !texture.isReadable || texture.width != 32 || texture.height != 32)
    {
      LogMissingArtworkCyan("TELEPORT HAZE: missing or invalid artwork " + TeleportHazePath);
      return;
    }

    teleportHazeVisible = true;
    int tick = GetTeleportHazeTick();
    if (tick != drawnTeleportHazeTick)
    {
      drawnTeleportHazeTick = tick;
      teleportHazeWrapVariation = NextTeleportHazeRandom(2);
      teleportHazeStartBlock = NextTeleportHazeRandom(32);
    }

    Color32[] art = texture.GetPixels32();
    if (center)
      BlitTeleportHaze(pixels, art, 32, 9, 160, 111, 62, 0);
    if (aheadLeft)
      BlitTeleportHaze(pixels, art, 0, 9, 60, 111, 63, 0, aheadSide: -1);
    if (aheadRight)
      BlitTeleportHaze(pixels, art, 164, 9, 60, 111, 63, 0, aheadSide: 1);
    if (left)
      BlitTeleportHaze(pixels, art, 0, 0, 32, DungeonViewportHeight, 63, -1);
    if (right)
      BlitTeleportHaze(pixels, art, 192, 0, 32, DungeonViewportHeight, 63, 1);
  }

  private void BlitTeleportHaze(Color32[] pixels, Color32[] art, int left, int top,
      int width, int height, int baseBlockCount, int side, int aheadSide = 0)
  {
    var hazeBlue = new Color32(0, 0, 218, 255);
    var hazeCyan = new Color32(0, 218, 218, 255);
    int blockCount = baseBlockCount + teleportHazeWrapVariation;
    int block = teleportHazeStartBlock;
    for (int y = top; y < top + height; y++)
    {
      int row = DisplayYToUnityY(33 + y, 1) * PreviewWidth;
      for (int x = left; x < left + width; x += 16)
      {
        int source = (31 - block / 2) * 32 + (block % 2) * 16;
        for (int pixel = 0; pixel < 16; pixel++)
        {
          Color32 ink = art[source + pixel];
          if (ink.a == 0) continue;

          if (x + pixel >= left + width) continue;
          if (aheadSide != 0)
          {
            // Past the front face the side face narrows with distance (DOS).
            int fromEdge = aheadSide < 0 ? x + pixel : DungeonViewportWidth - 1 - (x + pixel);
            if (fromEdge >= 32 && (y < 9 + (fromEdge - 32) * 11 / 27
                || y > 119 - (fromEdge - 32) * 28 / 27)) continue;
          }

          int localX = x + pixel - left;
          int index = row + x + pixel;
          if (side == 0)
          {
            // A wall straight ahead also hides a field ahead and to the side.
            if (IsWallPixelOccluding(paintedWallDepths[index], aheadSide != 0 ? 2 : 1)) continue;
          }
          else
          {
            int maskX = side < 0 ? localX : 32 - localX;
            if (maskX >= TeleportHazeSideMaskWidths[y]) continue;
          }

          if (ink.r == 0 && ink.g == 0 && ink.b == 255)
            pixels[index] = hazeBlue;
          else
            pixels[index] = side != 0 && ink.r == 0 && ink.g == 219 && ink.b == 219 ? hazeCyan : ink;
        }
        block = (block + 1) % blockCount;
      }
    }
  }
  private bool HandleFeatureArtworkInspectionClick()
  {
    Event e = Event.current;
    if (e.type != EventType.MouseDown || (e.button != 0 && e.button != 1) ||
        !featureArtworkInspectionRectValid || featureArtworkInspection == null ||
        !featureArtworkInspectionScreenRect.Contains(GUIUtility.GUIToScreenPoint(e.mousePosition))) return false;
    if (e.button == 1) pendingFeatureArtworkClose = true;
    else CopyInspectionArtwork(featureArtworkInspection);
    e.Use(); Repaint(); return true;
  }






  // Generic wall-ornament coordinate profile: Champion Mirror front.
  // F1 includes the champion portrait; F2/F3 render frame only.






  /// <summary>
  /// Original DOS FIRES 6-bit fixed-point sampler for indexed artwork
  /// represented by exact RGBA palette colours; transparency index 10.
  /// </summary>

  private static int DosSixBitStep(int sourceSize, int destinationSize)
  {
    return (int)(((long)sourceSize << 6) / destinationSize);
  }

  private static int GetDosKeyIconIndex(string name)
  {
    string normalized = NormalizeChampionAssetKey(name);
    if (normalized == "TURQUOISEKEY")
      return 180;
    for (int i = 0; i < DosKeyNames.Length; i++)
      if (normalized == NormalizeChampionAssetKey(DosKeyNames[i]))
        return 176 + i;
    return -1;
  }

  private bool CanUndoLastKey()
  {
    var record = lastKeyUndo;
    return !Application.isPlaying && record != null && record.map == previewMiniMap
        && record.placement.level == previewDungeonLevel
        && record.item.Location == "Consumed"
        && previewItemInstances.TryGetValue(record.item.InstanceId, out ItemInstance current)
        && ReferenceEquals(current, record.item)
        && !previewMovedFloorItems.ContainsKey(record.item.InstanceId)
        && !previewChampionFloorIds.ContainsKey(record.item.InstanceId)
        && record.undoSensor(false);
  }

  private void UndoLastKey()
  {
    if (!CanUndoLastKey()) return;
    var record = lastKeyUndo;
    if (GetFloorItemTexture(record.placement) == null)
    {
      LogMissingArtworkCyan("UNDO KEY: missing native floor artwork for '" + record.item.ItemType + "'.");
      return;
    }
    if (!record.undoSensor(true)) return;
    string id = record.item.InstanceId;
    previewPickedFloorItemIds.Add(id);
    previewMovedFloorItems.Add(id, record.placement);
    previewMovedFloorItemOrder.Add(id);
    if (record.championIdentity != null)
      previewChampionFloorIds.Add(id, record.championIdentity);
    MoveItemInstance(record.item, "Floor", level: record.placement.level,
        tileX: record.placement.x, tileY: record.placement.y, corner: record.placement.cell);
    lastKeyUndo = null;
    AudioClip undoKeySound = AssetDatabase.LoadAssetAtPath<AudioClip>(KeyDropSoundPath);
    if (undoKeySound != null)
      PlayEditorPreviewClip(undoKeySound);
    else
      LogMissingArtworkCyan("UNDO KEY: missing audio " + KeyDropSoundPath + ".");
    lastDoorOpeningPreviewTime = GameTime;
    RefreshEditModePreview();
    RepaintGameViews();
    Repaint();
  }

  private bool TryUseHeldKeyOnFrontLock(float x, float y)
  {
    if (championSheetVisible || previewMiniMap == null || !HasAnyItemOnCursor()
        || !TryGetRenderedFrontLock(x, y, out WallOrnamentPlacement ornament))
      return false;
    ItemInstance physical = null;
    bool fromChampion = previewHeldChampionCursor != null;
    if (fromChampion)
    {
      if (string.IsNullOrEmpty(previewHeldChampionName) || previewHeldChampionItemIndex < 0
          || !previewChampionItemInstanceIds.TryGetValue(ChampionItemSourceKey(
              previewHeldChampionName, previewHeldChampionItemIndex), out string instanceId)
          || !previewItemInstances.TryGetValue(instanceId, out physical)) return true;
    }
    else if (previewFloorPickupCompleted && previewHeldFloorItem != null
        && !string.IsNullOrEmpty(previewHeldFloorItemId))
    {
      if (!previewItemInstances.TryGetValue(previewHeldFloorItemId, out physical)) return true;
    }
    if (physical == null || physical.Location != "Cursor") return false;
    int keyIcon = GetDosKeyIconIndex(physical.ItemType);
    if (keyIcon < 0 || !ornament.wallTilePlacement) return false;
    // A key aimed at the keyhole is an insertion attempt even if it is rejected.
    // Other held items continue through the ordinary wall-click handling.
    if (!System.Enum.TryParse(ornament.wall, out DungeonFacing face)) return true;
    if (!previewMiniMap.TryActivateKeyDoorSensor(ornament.x, ornament.y, (int)face,
        ornament.ornamentOrdinal, keyIcon, out bool audible,
        out System.Func<bool, bool> undoSensor)) return true;
    // The F1 hit establishes the adjacent floor square. The existing wall-drop
    // corner helper places the key on the edge nearest the lock.
    lastKeyUndo = new LastKeyUndo {
      map = previewMiniMap, item = physical, undoSensor = undoSensor,
      placement = new FloorItemPlacement {
        instanceId = physical.InstanceId, type = physical.ItemType,
        level = previewDungeonLevel, x = previewX, y = previewY,
        cell = FloorCornerForFacing(previewFacing, x >= 112f)
      },
      championIdentity = fromChampion ? new ChampionFloorIdentity {
        heroName = previewHeldChampionName, itemIndex = previewHeldChampionItemIndex,
        previousSlot = previewHeldChampionSourceSlot
      } : null
    };
    MoveItemInstance(physical, "Consumed");
    if (fromChampion)
    {
      previewReceivedChampionItems.Remove(ChampionItemSourceKey(
          previewHeldChampionName, previewHeldChampionItemIndex));
      previewHeldChampionName = null;
      previewHeldChampionItemIndex = -1;
      previewHeldChampionCursor = null;
      previewHeldChampionSourceSlot = new Vector2Int(-1, -1);
    }
    else
    {
      previewHeldFloorItemId = null;
      previewHeldFloorItem = null;
      previewHeldFloorItemCursor = null;
      previewFloorPickupCompleted = false;
    }
    HideHeldItemPointerOverlay();
    Cursor.SetCursor(null, Vector2.zero, CursorMode.Auto);
    lastDoorOpeningPreviewTime = GameTime;
    if (audible) PlayPressureSwitchSound();
    RefreshEditModePreview();
    return true;
  }

  private static bool DrawIntStepperInline(
      string label,
      ref int value,
      int step,
      bool valueDiffersFromRef = false,
      bool immediate = false,
      float buttonWidth = 36f,
      float fieldWidth = ViewEditCoordinateInputWidth)
  {
    EditorGUI.BeginChangeCheck();
    value = DrawDelayedIntFieldMaybeRed(
        label, value, valueDiffersFromRef, immediate, fieldWidth);

    bool changed = EditorGUI.EndChangeCheck();

    if (GUILayout.Button($"-{step}", GUILayout.Width(buttonWidth)))
    {
      value -= step;
      changed = true;
    }

    if (GUILayout.Button($"+{step}", GUILayout.Width(buttonWidth)))
    {
      value += step;
      changed = true;
    }

    return changed;
  }

  private static bool DrawTopDownYStepperInline(
      ref int unityY,
      int pieceHeight,
      int step,
      bool valueDiffersFromRef = false,
      bool immediate = false,
      float buttonWidth = 36f,
      float fieldWidth = ViewEditCoordinateInputWidth)
  {
    int oldUnityY = unityY;
    int displayY = UnityYToDisplayY(unityY, pieceHeight);

    EditorGUI.BeginChangeCheck();
    displayY = DrawDelayedIntFieldMaybeRed(
        "Y", displayY, valueDiffersFromRef, immediate, fieldWidth);

    if (GUILayout.Button($"-{step}", GUILayout.Width(buttonWidth)))
      displayY -= step;

    if (GUILayout.Button($"+{step}", GUILayout.Width(buttonWidth)))
      displayY += step;

    int maxDisplayY = Mathf.Max(0, PreviewHeight - Mathf.Max(1, pieceHeight));
    displayY = Mathf.Clamp(displayY, 0, maxDisplayY);
    unityY = DisplayYToUnityY(displayY, pieceHeight);

    return EditorGUI.EndChangeCheck() || unityY != oldUnityY;
  }

  private static bool DrawIntStepper(
      string label,
      ref int value,
      int step,
      bool valueDiffersFromRef = false)
  {
    EditorGUILayout.BeginHorizontal(GUILayout.ExpandWidth(false));
    EditorGUI.BeginChangeCheck();
    value = DrawDelayedIntFieldMaybeRed(
        label, value, valueDiffersFromRef);

    bool changed = EditorGUI.EndChangeCheck();

    if (GUILayout.Button($"-{step}", GUILayout.Width(36)))
    {
      value -= step;
      changed = true;
    }

    if (GUILayout.Button($"+{step}", GUILayout.Width(36)))
    {
      value += step;
      changed = true;
    }

    EditorGUILayout.EndHorizontal();
    return changed;
  }

  /// <summary>
  /// Temporary normal-wall Y editor. The value is Unity bottom-origin, while
  /// ViewEdit displays GIMP/top-origin Y. No layout field is mutated.
  /// </summary>
  private static bool DrawTopDownYStepper(
      ref int unityY,
      int pieceHeight,
      int step,
      bool valueDiffersFromRef = false)
  {
    int oldUnityY = unityY;
    int displayY = UnityYToDisplayY(unityY, pieceHeight);

    EditorGUI.BeginChangeCheck();
    EditorGUILayout.BeginHorizontal(GUILayout.ExpandWidth(false));
    displayY = DrawDelayedIntFieldMaybeRed(
        "Y", displayY, valueDiffersFromRef);

    if (GUILayout.Button($"-{step}", GUILayout.Width(36)))
      displayY -= step;

    if (GUILayout.Button($"+{step}", GUILayout.Width(36)))
      displayY += step;

    EditorGUILayout.EndHorizontal();

    int maxDisplayY = Mathf.Max(0, PreviewHeight - Mathf.Max(1, pieceHeight));
    displayY = Mathf.Clamp(displayY, 0, maxDisplayY);
    unityY = DisplayYToUnityY(displayY, pieceHeight);

    return EditorGUI.EndChangeCheck() || unityY != oldUnityY;
  }

  /// <summary>
  /// Editor-only Y: show/edit top-down (GIMP) coords. Storage stays Unity
  /// bottom-up framebuffer Y used by blit. displayY = 200 - unityY - h.
  /// </summary>
  private bool DrawTopDownYStepper(ViewportPiece piece, int step)
  {
    if (piece == null)
      return false;

    int pieceHeight = GetPieceHeightForEditorY(piece);
    int oldUnityY = piece.Y;
    int displayY = UnityYToDisplayY(oldUnityY, pieceHeight);

    EditorGUI.BeginChangeCheck();
    EditorGUILayout.BeginHorizontal();
    displayY = EditorGUILayout.IntField("Y", displayY);

    if (GUILayout.Button($"-{step}", GUILayout.Width(36)))
      displayY -= step;

    if (GUILayout.Button($"+{step}", GUILayout.Width(36)))
      displayY += step;

    EditorGUILayout.EndHorizontal();

    int maxDisplayY = Mathf.Max(0, PreviewHeight - pieceHeight);
    displayY = Mathf.Clamp(displayY, 0, maxDisplayY);
    piece.Y = DisplayYToUnityY(displayY, pieceHeight);

    return EditorGUI.EndChangeCheck() || piece.Y != oldUnityY;
  }
}
