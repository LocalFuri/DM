using System.Collections;
using UnityEngine;
using UnityEngine.UI;

namespace DM.Magic
{
  /// <summary>
  /// Shows the "hit" burst for Weaken/Hurt Nonmaterial Beings: a nonmaterial
  /// (ghost-type) monster has no on-screen sprite, so the only feedback is
  /// this multicolor burst flashing briefly over the dungeon viewport.
  ///
  /// Uses the same asset pipeline as the fire haze / poison haze effects:
  /// the raw DOS tiles (Multicolor_effect_tile_492/493/494,
  /// Assets/Art/Spells) were composited by hand into one burst image,
  /// Multicolor_magical_burst_112x97.png, mirroring
  /// Fireball_Explosion_145x111.png for the fire haze.
  ///
  /// Self-contained: call <see cref="NonmaterialHitFlash.Instance"/>.
  /// <see cref="Play"/>() from wherever a Weaken Nonmaterial Beings hit is
  /// resolved against a nonmaterial target. It creates its own overlay the
  /// first time it runs, by locating the "DungeonViewport" RawImage the
  /// same way DungeonRenderer does, so no scene/prefab wiring is required.
  /// </summary>
  public sealed class NonmaterialHitFlash : MonoBehaviour
  {
    private static NonmaterialHitFlash instance;

    public static NonmaterialHitFlash Instance
    {
      get
      {
        if (instance == null)
        {
          var go = new GameObject(nameof(NonmaterialHitFlash));
          instance = go.AddComponent<NonmaterialHitFlash>();
          DontDestroyOnLoad(go);
        }
        return instance;
      }
    }

    [Header("Burst sprite (native DOS size, composited offline)")]
    [SerializeField] private Texture2D burstTexture;

    public const string BurstNativeAssetPath =
        "Assets/Art/Spells/Multicolor_magical_burst_112x97.png";

    [System.NonSerialized]
    private Texture2D cachedBurstTexture;

    // Dungeon viewport sub-rect within the 320x200 native frame buffer
    // (same values DungeonRenderer uses for the gameplay viewport). The
    // burst is centered within this rect.
    [Header("Viewport (320x200 buffer coordinates)")]
    [SerializeField] private int viewportX = 0;
    [SerializeField] private int viewportYFromTop = 36;
    [SerializeField] private int viewportWidth = 224;
    [SerializeField] private int viewportHeight = 164;
    private const int BufferWidth = 320;
    private const int BufferHeight = 200;

    [Header("Timing")]
    [SerializeField] private float holdSeconds = 0.12f;
    [SerializeField] private float fadeOutSeconds = 0.15f;

    private RawImage overlay;
    private CanvasGroup overlayFade;
    private Coroutine playRoutine;

    /// <summary>
    /// Triggers the burst. Safe to call repeatedly; a call in progress is
    /// restarted so a fast sequence of hits still reads as one effect.
    /// </summary>
    public void Play()
    {
      if (!EnsureOverlay())
      {
        Debug.LogWarning(
            "NonmaterialHitFlash: could not find the \"DungeonViewport\" " +
            "RawImage, or the burst texture is missing, so the hit flash " +
            "has nothing to draw.");
        return;
      }

      if (playRoutine != null)
        StopCoroutine(playRoutine);
      playRoutine = StartCoroutine(FlashRoutine());
    }

    /// <summary>Stops an in-progress flash immediately and hides it.</summary>
    public void Stop()
    {
      if (playRoutine != null)
      {
        StopCoroutine(playRoutine);
        playRoutine = null;
      }
      if (overlay != null)
        overlay.enabled = false;
    }

    [ContextMenu("Test Flash")]
    private void TestFlash() => Play();

    private IEnumerator FlashRoutine()
    {
      overlayFade.alpha = 1f;
      overlay.enabled = true;

      yield return new WaitForSeconds(holdSeconds);

      float elapsed = 0f;
      while (elapsed < fadeOutSeconds)
      {
        elapsed += Time.deltaTime;
        overlayFade.alpha = 1f - Mathf.Clamp01(elapsed / fadeOutSeconds);
        yield return null;
      }

      overlay.enabled = false;
      playRoutine = null;
    }

    private bool EnsureOverlay()
    {
      Texture2D texture = GetBurstTexture();
      if (texture == null)
        return false;

      if (overlay != null)
      {
        overlay.texture = texture;
        return true;
      }

      RawImage dungeonViewport = FindDungeonViewport();
      if (dungeonViewport == null)
        return false;

      var overlayGo = new GameObject("NonmaterialHitFlashOverlay", typeof(RectTransform));
      overlayGo.transform.SetParent(dungeonViewport.transform, false);

      overlay = overlayGo.AddComponent<RawImage>();
      overlay.texture = texture;
      overlay.raycastTarget = false;
      overlay.enabled = false;

      overlayFade = overlayGo.AddComponent<CanvasGroup>();
      overlayFade.alpha = 1f;
      overlayFade.blocksRaycasts = false;
      overlayFade.interactable = false;

      // Centered within the dungeon sub-viewport, at the texture's native
      // pixel size (same 1:1 scale as the rest of the 320x200 buffer).
      RectTransform rt = overlay.rectTransform;
      float centerX = viewportX + viewportWidth / 2f;
      float centerYFromTop = viewportYFromTop + viewportHeight / 2f;
      float halfW = texture.width / 2f;
      float halfH = texture.height / 2f;

      float minX = (centerX - halfW) / BufferWidth;
      float maxX = (centerX + halfW) / BufferWidth;
      float minY = 1f - (centerYFromTop + halfH) / BufferHeight;
      float maxY = 1f - (centerYFromTop - halfH) / BufferHeight;

      rt.anchorMin = new Vector2(minX, minY);
      rt.anchorMax = new Vector2(maxX, maxY);
      rt.offsetMin = Vector2.zero;
      rt.offsetMax = Vector2.zero;

      return true;
    }

    private Texture2D GetBurstTexture()
    {
      if (burstTexture != null)
        return burstTexture;

      if (cachedBurstTexture != null)
        return cachedBurstTexture;

#if UNITY_EDITOR
      cachedBurstTexture =
          UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>(
              BurstNativeAssetPath);
#endif
      return cachedBurstTexture;
    }

    // Same lookup DungeonRenderer uses internally for its own viewport
    // RawImage, kept independent here so this component has no compile-time
    // dependency on DM.Rendering internals.
    private static RawImage FindDungeonViewport()
    {
      RawImage[] images = FindObjectsByType<RawImage>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
      foreach (RawImage image in images)
      {
        if (image != null && image.gameObject.name == "DungeonViewport")
          return image;
      }
      return null;
    }

    private void OnDestroy()
    {
      if (instance == this)
        instance = null;
    }
  }
}
