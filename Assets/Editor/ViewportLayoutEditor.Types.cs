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

// Part of ViewportLayoutEditor (partial class). Nested data types (JSON rows, render structs, enums).
// Calibration constants written by Apply buttons and the REF block stay in
// ViewportLayoutEditor.cs, because the editor rewrites that file.
public partial class ViewportLayoutEditor
{

  // Verified DOS type identity and exact native source paths only.
  // Dimensions, coordinate sets, scaling and placement come from the resolver.
  private sealed class DosWallOrnamentRegistration
  {
    internal readonly int type;
    internal readonly string frontPath, sidePath;
    internal DosWallOrnamentRegistration(int type, string frontPath, string sidePath)
    {
      this.type = type;
      this.frontPath = frontPath;
      this.sidePath = sidePath;
    }
  }
  private sealed class RenderedDosWallOrnament
  {
    public WallOrnamentPlacement placement;
    public string family;
    public int view;
    public Rect screenBounds;
    public int width, height, dx, dy;
  }

  [System.Serializable]
  private sealed class InscriptionPositionRoot
  {
    public InscriptionPositionEntry[] inscriptions;
  }

  [System.Serializable]
  private sealed class InscriptionPositionEntry
  {
    public int level;
    public int x;
    public int y;
    public string wall;
    public string text;
    public bool initiallyHidden;
  }

  private sealed class WallInscriptionMapRoot
  {
    public WallInscriptionEntry[] wall_inscriptions;
  }

  [System.Serializable]
  private sealed class WallInscriptionSourceLocation
  {
    public int x;
    public int y;
    public string dir;
  }

  [System.Serializable]
  private sealed class WallInscriptionEntry
  {
    public int x;
    public int y;
    public string dir;
    public int Visible;
    public int TextDataWordOffset;
    public string Text;
    public WallInscriptionSourceLocation SourceMapLocation;
  }

  private sealed class ChampionMirrorMapRoot
  {
    public ChampionMirrorPlacement[] championMirrors;
  }

  [System.Serializable]
  private sealed class ChampionMirrorPlacement
  {
    public string champion;
    public int x;
    public int y;
    public string wall;
    // Source floor tile from the extracted champion record (Dungeon Features).
    // Wall coordinates remain x/y, used by renderer and visibility checks.
    public bool hasViewingFloor;
    public int viewingFloorX;
    public int viewingFloorY;
    // Facing recorded on the accessible champion tile in Dungeon Features.
    public string viewingFloorDirection;
  }

  [System.Serializable]
  private sealed class ExtractedLevelChampionRoot
  {
    public ExtractedLevelChampionPlacement[] champions;
  }

  [System.Serializable]
  private sealed class ExtractedLevelChampionPlacement
  {
    public string name;
    public int x;
    public int y;
    public string dir;
  }

  [System.Serializable]
  private sealed class ChampionMirrorVerifiedFaces
  {
    public ChampionMirrorVerifiedFace[] entries;
  }

  [System.Serializable]
  private sealed class ChampionMirrorVerifiedFace
  {
    public string champion;
    public string adjacentWall;
  }

  [System.Serializable]
  private sealed class WallOrnamentPlacement
  {
    public string type;
    public string champion; // Identity for ChampionMirror artwork selection only.
    public WallOrnamentPlacement alternateSwitchState;
    public bool switchStateActive, switchInitialState, switchOneShot, switchSpent;

    // IMPORTANT: for explicit DUNGEON.DAT Sensor mechanisms this is the
    // LEVEL-LOCAL 1-based wall ornament ordinal, not the global ornament ID.
    // Hall of Champions local ordinal 4, for example, resolves through the
    // level WallOrnate table to global source ID 6 = Wood Ring.
    public int ornamentOrdinal;
    public int x;
    public int y;
    public string wall;

    // false: x/y are the passable cell carrying an explicit wall mechanism.
    // true:  x/y are the solid wall tile itself and wall is that tile's
    //        physical decorated face (the random-decoration CELLFLAG case).
    public bool wallTilePlacement;
  }

  [System.Serializable]
  private sealed class FloorItemPlacement
  {
    public int level;
    public string type;
    public int x;
    public int y;
    public string cell;
    public string instanceId;
    public bool inWallRecess;
  }

  // Applied ornament references are the accepted generic calibration defaults.
  // Pressing Apply writes the accepted X/Y/Mirror directly into THIS source
  // file between the markers below. This makes the calibration part of the
  // project/Git state instead of hiding it in machine-local EditorPrefs.
  private struct AcceptedOrnamentReference
  {
    public int x;
    public int y;
    public bool mirror;
    public long revision;

    public AcceptedOrnamentReference(
        int xValue,
        int yValue,
        bool mirrorValue,
        long revisionValue = 0)
    {
      x = xValue;
      y = yValue;
      mirror = mirrorValue;
      revision = revisionValue;
    }
  }

  private struct NormalWallBaseline
  {
    public DungeonGraphicType Graphic;
    public int X;
    public int Y;
    public bool Mirror;
    public int FrontF1Width;
    public int FrontF2Width;
  }

  private struct ResolvedNormalWallState
  {
    public bool Enabled;
    public DungeonGraphicType Graphic;
    public int X;
    public int Y;
    public bool Mirror;
    public int FrontF1Width;
    public int FrontF2Width;
    public int FrontF3Width;
  }

  private struct RectTransformSnapshot
  {
    public Vector2 AnchorMin;
    public Vector2 AnchorMax;
    public Vector2 Pivot;
    public Vector2 AnchoredPosition;
    public Vector2 SizeDelta;
    public Vector3 LocalScale;
    public Quaternion LocalRotation;
    public Vector2 OffsetMin;
    public Vector2 OffsetMax;

    public static RectTransformSnapshot Capture(RectTransform rect)
    {
      return new RectTransformSnapshot
      {
        AnchorMin = rect.anchorMin,
        AnchorMax = rect.anchorMax,
        Pivot = rect.pivot,
        AnchoredPosition = rect.anchoredPosition,
        SizeDelta = rect.sizeDelta,
        LocalScale = rect.localScale,
        LocalRotation = rect.localRotation,
        OffsetMin = rect.offsetMin,
        OffsetMax = rect.offsetMax
      };
    }

    public void Apply(RectTransform rect)
    {
      rect.localRotation = LocalRotation;
      rect.localScale = LocalScale;
      rect.anchorMin = AnchorMin;
      rect.anchorMax = AnchorMax;
      rect.pivot = Pivot;
      rect.anchoredPosition = AnchoredPosition;
      rect.sizeDelta = SizeDelta;
      // Stretch layouts need offsets restored after sizeDelta.
      if (AnchorMin != AnchorMax)
      {
        rect.offsetMin = OffsetMin;
        rect.offsetMax = OffsetMax;
      }
    }
  }

  [System.Serializable]
  private sealed class PreviewItemWeightTable
  {
    public PreviewItemWeightRow[] items = null;
  }

  [System.Serializable]
  private sealed class PreviewItemWeightRow
  {
    public string name = null;
    public string spriteKey = null;
    public string[] variants = null;
    public float weight = 0f;
    public string category = null;
    public PreviewItemWeaponData weapon = null;
  }

  [System.Serializable]
  private sealed class PreviewItemWeaponData
  {
    public int itemClass = 0;
    public int kineticEnergy = 0;
  }

  // Central item-category sound rule. Every weapon makes a metallic landing
  // sound; every other pickup item makes a wooden landing sound. Call this
  // from each item's generic throwing handler, using its actual item category.
  // No substitute sound is allowed when the expected asset is missing.
  private enum ThrownItemSoundCategory { Weapon, Armor, Other }
  // Cross-champion ownership of existing physical item identities.
  private sealed class ChampionReceivedItem
  {
    public string sourceHero;
    public int sourceIndex;
    public string ownerHero;
    public Vector2Int slot;
  }
  // World-origin weapons use the SAME physical instance ID in a champion hand.
  // Their original floor placement is retained only for later cursor/drop logic.
  private sealed class WorldWeaponInHand
  {
    public string itemId;
    public string ownerHero;
    public Vector2Int slot;
    public FloorItemPlacement originalFloor;
  }

  // Generic runtime identity shared by champion equipment, floor items and torches.
  // A transfer changes only Location; InstanceId and mutable state survive.
  // SourceChampion/SourceIndex are historical provenance, NOT current ownership.
  [System.Serializable]
  private sealed class ItemInstance
  {
    public string InstanceId;
    public string ItemType;
    public string Location; // ChampionSlot, Cursor, Floor, Holder, Flight
    public string OwnerChampion;
    public int SlotX = -1, SlotY = -1;
    public int Level = -1, TileX = -1, TileY = -1;
    public string FloorCorner;
    public string SourceChampion;
    public int SourceIndex = -1;
    // Torch fuel is per physical instance.  Starting torches receive the
    // original full charge once; moving a torch never reinitializes it.
    public bool HasTorchState;
    public bool IsBurning;
    public int RemainingFuel;
    public int WaterServings = -1; // Negative means use the authored container state.
  }

  // Records retaining exact HeroDatabase item identity while a champion's
  // equipment is physically on the floor. Never create an anonymous sword.
  private sealed class ChampionFloorIdentity
  {
    public string heroName;
    public int itemIndex;
    public Vector2Int previousSlot;
  }

  [System.Flags]
  private enum ChampionAllowedSlots
  {
    None = 0,
    LeftHand = 1 << 0,
    RightHand = 1 << 1,
    Backpack = 1 << 2,
    OriginalEquippedSlot = 1 << 3,
    LeftLeatherBag = 1 << 4,
    Quiver = 1 << 5,
    Neck = 1 << 6
  }

  private enum Viewport17CellState
  {
    Open,
    Wall,
    Outside
  }

  private struct Viewport17Cell
  {
    public int LocalX;
    public int Depth;
    public int MapX;
    public int MapY;
    public bool IsInside;
    public DungeonTileType Type;
    public bool HasStairs;
    public bool StairsUp;
    public bool IsStairsDown;
    public Viewport17CellState State;
  }

  private struct Viewport17FaceEvaluation
  {
    public string Name;
    public string RelativeProbe;
    public bool IsSolid;
    public Viewport17Cell ProbeCell;
  }

  private enum Viewport17SurfaceType
  {
    Front,
    LeftSide,
    RightSide,
    Back,
    LeftInner,
    RightInner
  }

  private struct Viewport17Surface
  {
    public Viewport17SurfaceType Type;
    public int Depth;
    public int LocalX;
    public Viewport17Cell PrimaryCell;
    public Viewport17Cell AdjacentCell;
  }

  // -------------------------------------------------------------------------
  // Stage 6C: generic front-lane projection table + D3 LEFT source-window candidate.
  //
  // A front wall graphic is selected by DEPTH (FrontF1/F2/F3), while its
  // screen projection is selected independently by LANE (LEFT/CENTER/RIGHT).
  // This is deliberately keyed only by relative viewport geometry; map X/Y
  // never appears in the projection table.
  //
  // CENTER slots are already calibrated: they use the canonical ViewEdit Ref
  // position with zero offset and no clipping. Stage 6A additionally calibrates
  // only the D3 LEFT destination band (Y + destination clip X 0..31).
  // Stage 6C locks FrontF3 source X 64..95 into dest X 0..31, mirror OFF.
  // V17 production blits that strip when FINAL DRAW is FrontF3 mask L without C.
  // -------------------------------------------------------------------------
  private struct Viewport17FrontProjectionSlot
  {
    public int Depth;
    public int LocalX;
    public string Lane;
    public string PieceFamily;

    // All slots are defined relative to the canonical family reference.
    // X and Y calibration are independent because a projected lane can have
    // a known vertical band while its source-to-destination X mapping is still
    // unresolved. This is exactly the case for D3 LEFT in Stage 6A.
    public bool UseCanonicalBase;
    public bool HasDisplayXOffset;
    public bool HasDisplayYOffset;
    public int DisplayOffsetX;
    public int DisplayOffsetY;

    // Clip values are DESTINATION framebuffer X bounds. They do not imply
    // which source pixels are sampled from the source texture. Source-window
    // calibration is tracked separately so we never accidentally invent it.
    public bool HasClipWindow;
    public int ClipMinX;
    public int ClipMaxX;
    public string ClipMode;
    public string SourceWindowMode;
    public string GraphicOriginRule;

    public bool HasMirror;
    public bool Mirror;
    public string CalibrationStatus;
  }

  private struct Viewport17RenderCommand
  {
    // Painter-order identity. Two commands may intentionally use the same
    // PieceFamily (for example two FrontF3 projections).
    public int Sequence;
    public string PieceFamily;
    public string Projection;
    public string Lane;
    public Viewport17SurfaceType SurfaceType;
    public int Depth;
    public int LocalX;

    // Stage 6Q: front L/C/R wall cells at the same depth are one composite
    // front-wall decision, not three duplicate FrontF draw instances.
    public bool IsFrontComposite;
    public bool FrontLeft;
    public bool FrontCenter;
    public bool FrontRight;
    public string FrontMask;

    // Stage 5B keeps ViewEdit/display coordinates and framebuffer coordinates
    // separate. Canonical Ref X/Y are top-down ViewEdit coordinates. Buffer Y
    // is the bottom-origin coordinate consumed by the existing blitters.
    public bool HasBaseReference;
    public int BaseReferenceX;
    public int BaseReferenceY;
    public bool HasPieceMetrics;
    public int PieceHeight;
    public bool HasPieceWidth;
    public int PieceWidth;
    public bool HasBaseBufferReference;
    public int BaseBufferX;
    public int BaseBufferY;
    public bool HasDisplayPlacement;
    public int DisplayX;
    public int DisplayY;
    public bool HasBufferPlacement;
    public int BufferX;
    public int BufferY;

    // Stage 6A may know the projected vertical band even when the projected
    // X/source-window mapping is still pending. Keep that partial calibration
    // explicit instead of pretending we have a complete placement.
    public bool HasProjectedDisplayY;
    public int ProjectedDisplayY;
    public bool HasProjectedBufferY;
    public int ProjectedBufferY;
    public bool HasProjectedGraphicOriginX;
    public int ProjectedGraphicOriginX;
    public bool HasSourceWindow;
    public int SourceMinX;
    public int SourceMaxX;
    public string SourceWindowMode;

    // Mirror and clipping remain instance properties. Stage 5 resolves only
    // cases that are already deterministic; unknown projection-specific
    // behaviour stays explicit rather than borrowing a legacy pose exception.
    public bool HasMirror;
    public bool Mirror;
    public string ClipMode;
    public string ResolutionNote;

    public Viewport17Surface SourceSurface;
  }

  private struct Viewport17Inspection
  {
    public List<Viewport17Cell> Cells;
    public Viewport17FaceEvaluation BackFace;
    public Viewport17FaceEvaluation LeftInnerFace;
    public Viewport17FaceEvaluation RightInnerFace;
  }
  [System.Serializable] private sealed class DosDoorPanelRoot
  { public int schemaVersion; public DosDoorPanelView[] views; }
  [System.Serializable] private sealed class DosDoorPanelView
  { public int graphicSet, depth, x, y, width, height, verticalLiftPerStep, ornamentOrdinal, level, sourceBottomClipRows; public string path, caption; public DosDoorOrnamentPlacement ornament; }
  [System.Serializable] private sealed class DosDoorOrnamentPlacement
  { public int x, y, width, height; }
  [System.Serializable] private sealed class DosDoorArtworkRulesRoot
  { public int schemaVersion; public DosDoorArtworkRule[] rules; }
  [System.Serializable] private sealed class DosDoorArtworkRule
  { public int graphicSet, ornamentOrdinal, level, ornamentWidth, ornamentHeight; public string mode, ornamentPath; public bool cutOutColor10; }
  private sealed class GeneratedDoorPanel
  { public Hash128 dependencyHash, ornamentHash; public Texture2D texture; }
  [System.Serializable]
  private sealed class DosDoorFramePreviewRoot
  {
    public int schemaVersion;
    public DosDoorFramePreviewView[] views;
  }
  [System.Serializable]
  private sealed class DosDoorFramePreviewView
  {
    public int depth, leftX, rightX, topY, width, height;
    public string path;
  }
  private sealed class DosDoorFramePreviewRow
  {
    public string caption, featureKey, offsetKey;
    public Vector2Int reference, offset;
    public Texture2D inspectionSource;
    public bool inspectionMirror, allowTopMirror;
    public int inspectionTopClip, inspectionBottomClip;
  }
  [System.Serializable] private sealed class DosDoorLateralFrameRoot
  { public int schemaVersion; public DosDoorLateralFrameView[] views; }
  [System.Serializable] private sealed class DosDoorLateralFrameView
  { public int depth, lane, leftX, rightX, y, width, height; public string path; }
  [System.Serializable] private sealed class DosDoorTopFrameRoot
  { public int schemaVersion; public DosDoorTopFrameView[] views; }
  [System.Serializable] private sealed class DosDoorTopFrameView
  { public int depth, x, y, width, height; public string path; }
  [System.Serializable] private sealed class DosFloorPreviewRoot
  { public int schemaVersion; public DosFloorPreviewFamily[] families; }
  [System.Serializable] private sealed class DosFloorPreviewFamily
  { public string name; public DosFloorPreviewView[] views; }
  [System.Serializable] private sealed class DosFloorPreviewView
  { public int depth, lane, graphic, zone, mode, clip, x, y, width, height; public string path; public bool mirror; }
  private sealed class DosFloorPreviewRow
  {
    public string caption, featureKey, offsetKey;
    public Vector2Int offset, coordinateOrigin;
    public Texture2D inspectionSource;
    public bool inspectionMirror;
  }
  private sealed class DosFloorPixelTrace
  {
    public string key, description;
    public readonly Dictionary<int, Color32> written = new Dictionary<int, Color32>();
    public int retained;
  }
  [System.Serializable]
  private sealed class DosMonsterPreviewRoot
  {
    public int schemaVersion, centerF1View, centerF2View, centerF3View, mediumScale, farScale, centerPosition, zoneBase, groupStride, viewStride;
    public DosMonsterGeometryRow[] geometry;
    public DosMonsterDescriptorRow[] descriptors;
    public DosMonsterTypeRow[] types;
    public DosMonsterArtworkRow[] artwork;
    public DosMonsterPlacementRow[] placements;
    [System.NonSerialized] public DosMonsterPlacementRow[] dungeonPlacements;
    public DosMonsterDistancePaletteRow[] distancePalettes;
  }
  [System.Serializable]
  private sealed class DosMonsterGeometryRow
  {
    public int zone, mode, clip, x, y;
  }
  [System.Serializable]
  private sealed class DosMonsterDescriptorRow
  {
    public int index, frontGraphic, transparencyIndex, geometryGroup, specialColors;
  }
  [System.Serializable]
  private sealed class DosMonsterTypeRow
  {
    public int type, graphicDescriptor, graphicFlags, sizeClass;
    public int doorCrushHeight;
    public bool nonMaterial, invincible;
  }
  [System.Serializable]
  private sealed class DosMonsterArtworkRow
  {
    public int graphic, width, height;
    public string path;
  }
  [System.Serializable]
  private sealed class DosMonsterPlacementRow
  {
    public string name, facing;
    public int type, level, x, y, count;
    public bool attacking, stationary;
    [System.NonSerialized] public int cells = 255;
    [System.NonSerialized] public int[] health;
    [System.NonSerialized] public Vector2Int? lastDetectedParty;
    [System.NonSerialized] public double nextRestlessPoseTime;
    [System.NonSerialized] public double nextTurnTime;
    [System.NonSerialized] public double nextMoveTime;
    [System.NonSerialized] public long lastFollowedFootstep;
    [System.NonSerialized] public bool defeated;
    [System.NonSerialized] public bool retreatFromDoor;
    [System.NonSerialized] public int originalLevel;
    [System.NonSerialized] public Vector2Int originalPosition;
  }
  [System.Serializable]
  private sealed class DosMonsterDistancePaletteRow
  {
    public int level;
    public int[] medium, far;
    public bool usesDefaultSpecialColors;
  }
  private sealed class RenderedDosMonsterRow
  {
    public string caption, key, visibilityKey;
    public Vector2Int offset;
  }

  private enum MonsterStepResult { Blocked, Turned, Moved }

  private sealed class F1MonsterHit
  {
    public DosMonsterPlacementRow monster;
    public MonsterCloudAnchor anchor;
  }

  private struct MonsterCloudAnchor
  {
    public Vector2Int center;
    public int depth, depthScale, strength;
  }

  private sealed class MonsterDeathCloud
  {
    public Vector2Int center, playerTile;
    public DungeonFacing facing;
    public int level, depth, depthScale, strength;
    public double nextTick;
    public bool soundPlayed;
  }

  // Screen-space offsets, independent of dungeon level, tile and facing.
  // dy is positive DOWN; ViewEdit's renderer Y coordinate increases UP.
  [System.Serializable]
  private class OrnamentPlacementOffsetEntry
  {
    public string key;
    public int dx;
    public int dy;
    public bool doorTopMirror;
  }

  [System.Serializable]
  private class OrnamentCalibrationJsonStore
  {
    public int version;
    public List<OrnamentPlacementOffsetEntry> offsets =
        new List<OrnamentPlacementOffsetEntry>();
  }

  // D24R: stairs are selected by relative map geometry, never a test pose.
  // Bit 0x08 is the N/S staircase axis (ReDMCSB/ScummVM square mask).
  private enum StairProjectionPhase { Far, BeforeRightWall, RightWallReplacement, Near, NearAfterPads }

  /// <summary>
  /// Down-stairs front when the cell one step ahead is a stairs tile
  /// whose raw direction bit is down.
  /// </summary>

  private enum FloorItemDepth
  {
    SameTile = 0,
    OneAhead = 1,
    TwoAhead = 2,
    SideTwoAhead = 3
  }

  [System.Serializable]
  private sealed class GroundArtworkRegistry
  {
    public GroundArtworkEntry[] entries;
  }

  [System.Serializable]
  private sealed class GroundArtworkEntry
  {
    public string itemType;
    public string groundF1Path;
    public int width;
    public int height;
    public int dosNativeGraphic;
    public bool dosFlipOnRight;
    public int dosCoordinateSet = -1;
    public bool dosHasAlcoveImage;
    public string dosAlcoveImagePath;
  }

  // DOS-native offsets only.
  [System.Serializable] private sealed class FloorProjectionCalibrationDatabase
  { public FloorProjectionCalibrationEntry[] entries = new FloorProjectionCalibrationEntry[0]; }
  [System.Serializable] private sealed class FloorProjectionCalibrationEntry
  {
    public string itemType;
    public string view;
    public int corner;
    public int x, y, width, height;
    public bool mirror;
    public bool verified;
  }

  // Experimental collectible floor-item distance palettes. Reference arrays
  // remain untouched, including their separate use by the door-button renderer.
  [System.Serializable]
  private sealed class CustomFloorDepthPaletteData
  {
    public int[] F2;
    public int[] F3;
  }
  private sealed class DroppedTorch
  {
    public string id;
    public int level;
    public int x;
    public int y;
    public string corner;
  }
  private sealed class SuspendedThrownItem
  {
    internal string id;
    internal Texture2D texture;
    internal int level, tileX, tileY;
    internal bool right;
    internal string landingCorner;
    internal float displayY;
    internal bool releaseCaptured;
    internal bool silentWallDrop;
    internal float wallStartY;
    internal double wallDropStartTime;
    internal double landingTime;
    internal int flightStage;
    internal int remainingRange, decay;
    internal DungeonFacing direction;
    internal ThrownItemSoundCategory impactCategory;
    internal string itemType; // for the throwing experience
    internal int forwardX, forwardY;
    internal bool torch;
    internal string championName;
    internal int championItemIndex;
    internal Vector2Int championSourceSlot;
  }

  private sealed class GenericThrowInFlight { internal string id; }

  // Generic hit-test: use the last composed frame, not a second projection.
  // Original reach rule: only the central front F1 wall is interactive.
  private readonly struct WallSwitchHit
  {
    public readonly WallOrnamentPlacement ornament;
    public readonly int depth;

    public WallSwitchHit(WallOrnamentPlacement ornament, int depth)
    {
      this.ornament = ornament;
      this.depth = depth;
    }
  }
  // D24Q: a single editor-only undo, retaining the actual physical item.
  private sealed class LastKeyUndo
  {
    public DungeonMap map;
    public ItemInstance item;
    public FloorItemPlacement placement;
    public ChampionFloorIdentity championIdentity;
    public System.Func<bool, bool> undoSensor;
  }
}
