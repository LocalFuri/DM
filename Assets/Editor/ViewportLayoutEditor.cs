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

// CHATGPT_BUILD_F1_MINIMAP_ALGORITHM_STAGE1_20260830_AC
public partial class ViewportLayoutEditor : EditorWindow
{
  private static readonly int[] SnapValues = { 1, 8 };

  // Edit-mode navigation throttle. Commands inside the interval are discarded,
  // never queued. Dungeon Features teleporting bypasses these checks.
  private const double MovementDelaySeconds = 0.200;
  private const double TurningDelaySeconds = 0.150;

  // Generic throwing controls; independent of movement/turn throttling.
  // V4 (owner 2026-12-13): 140 ms replaces the measured 236 ms so that thrown
  // objects and spells match the party's top walking speed.
  private const string PrefsGenericThrowDelayMs = "ViewportLayoutEditor.GenericThrowDelayMs.V4";
  // V3 preference uses the measured CSBwin Normal-speed missile timer interval
  // (five timer gaps measured at 236.2 ms on 2026-11-08). A new key avoids
  // inheriting the earlier unverified 40-ms experiment or old slow values.
  // DOS-style Apple flying perspective: editor calibration, flight-only.
  // Full 320x200 coordinates; the 224px-wide dungeon has center X=112.
  // Vanishing point of thrown objects and spell flight, the owner's ViewEdit
  // values (input line removed 2026-12-13).
  private const int DosAppleVanishingX = 112;
  private const int DosAppleVanishingY = 80;
  // Lowest GameView Y (from the top) at which releasing the mouse still throws
  // (input box removed 2026-12-13).
  private const int GenericThrowMouseYMax = 100;
  private static int GenericThrowDelayMs
  {
    get { return Mathf.Clamp(EditorPrefs.GetInt(PrefsGenericThrowDelayMs, 140), 20, 2000); }
    set { EditorPrefs.SetInt(PrefsGenericThrowDelayMs, Mathf.Clamp(value, 20, 2000)); }
  }
  // Flight height of thrown objects, the owner's calibrated ViewEdit value
  // (input box removed 2026-12-13).
  private const int GenericThrowFlightYOffset = 40;
  private static double GenericThrowStepSeconds { get { return GenericThrowDelayMs / 1000.0; } }

  private static double s_nextMovementAllowedTime;
  private static double s_nextTurningAllowedTime;

  // Collision sounds. Bumping a wall or door damages the party without a sound
  // (owner 2027-01-01, see DamagePreviewPartyByBump).
  private const bool DoorMotionBlockedSoundEnabled = true;
  private const bool WallBlockedSoundEnabled = false;
  private const string NavigationBlockedSoundPath = "Assets/Audio/Party_Damaged.wav";
  private bool navigationBlockedSoundMissingReported;
  private double nextWallBlockedSoundTime;

  private const string PrefsLayoutGuidKey = "ViewportLayoutEditor.LayoutGuid";
  private const string PrefsGraphicsGuidKey =
      "ViewportLayoutEditor.GraphicsGuid";
  private const string PrefsPreviewXKey = "ViewportLayoutEditor.PreviewX";
  private const string PrefsPreviewYKey = "ViewportLayoutEditor.PreviewY";
  private const string PrefsPreviewFacingKey =
      "ViewportLayoutEditor.PreviewFacing";
  private const string PrefsSelectedPieceIndexKey =
      "ViewportLayoutEditor.SelectedPieceIndex";
  private const string PrefsChampionSheetVisibleKey =
      "ViewportLayoutEditor.ChampionSheetVisible";
  private const string PrefsChampionSheetNameKey =
      "ViewportLayoutEditor.ChampionSheetName";
  private const string PrefsRecruitedChampionsKey =
      "ViewportLayoutEditor.RecruitedChampions";
  // DOS RESURRECT (REVIVE.C F0282): disabled champion mirrors and party leader.
  private const string PrefsResurrectedChampionsKey =
      "ViewportLayoutEditor.ResurrectedChampions";
  private const string PrefsPartyLeaderIndexKey =
      "ViewportLayoutEditor.PartyLeaderIndex";
  private const string SearchPiecesControlName =
      "ViewportLayoutEditor.SearchPieces";
  private const string PreviewLevelJumpControlName =
      "ViewportLayoutEditor.PreviewLevelJump";

  private const string LevelZeroMapPath =
      "Assets/Data/Maps/DungeonMaster_Level00.json";
  private static readonly string[] PreviewLevelMapPaths =
  {
    LevelZeroMapPath,
    "Assets/Data/Maps/DungeonMaster_Level01.json",
    "Assets/Data/Maps/DungeonMaster_Level02.json",
    "Assets/Data/Maps/DungeonMaster_Level03.json",
    "Assets/Data/Maps/DungeonMaster_Level04.json",
    "Assets/Data/Maps/DungeonMaster_Level05.json",
    "Assets/Data/Maps/DungeonMaster_Level06.json",
    "Assets/Data/Maps/DungeonMaster_Level07.json",
    "Assets/Data/Maps/DungeonMaster_Level08.json",
    "Assets/Data/Maps/DungeonMaster_Level09.json",
    "Assets/Data/Maps/DungeonMaster_Level10.json",
    "Assets/Data/Maps/DungeonMaster_Level11.json",
    "Assets/Data/Maps/DungeonMaster_Level12.json",
    "Assets/Data/Maps/DungeonMaster_Level13.json"
  };
  private const string DungeonFeaturePlacementsPath =
      "Assets/Data/Features/DungeonFeaturePlacements.json";
  private const int PreviewDungeonLevel = 0;


  private const string PrefsPreviewLevelKey =
      "ViewportLayoutEditor.PreviewLevel";

  private const string ChampionArtFolder =
      "Assets/Art/Champions";
  private const string CharacterSheetAssetPath =
      "Assets/Art/Interface/CharacterSheet_224x136.png";
  private const string ChampionsBackgroundAssetPath =
      "Assets/Art/Interface/Champions_Background_67x29.png";
  private const string ChampionInventoryAssetPath =
      "Assets/Art/Interface/Inventory_224x136.png";
  private const string ResurrectReincarnateAssetFileName =
      "Resurrect_Reincarnate_116x73.png";
  private const string ChampionExitSoundAssetFileName = "pop04.wav";
  private const string ChampionResurrectSoundAssetFileName = "ResurrectSnd.wav";
  private const string ChampionEyeMovedAssetFileName = "Eye_moved_16x16.png";
  private const string ChampionEyeMiddleAssetFileName = "Eye_middle_16x16.png";
  private const string ChampionFoodLabelAssetFileName = "Food_Label_48x9.png";
  private const string ChampionWaterLabelAssetFileName = "Water_Label_48x9.png";


  // Compact read-only X/Y boxes for floor-item rows in ViewEdit. Sized for
  // a single visible digit so ground items do not waste horizontal space.
  private const float FloorItemMapCoordFieldWidth = 28f;

  // Shared description column for Champion Mirror and the ornament rows
  // under it, so Enabled starts on the same x for every feature row.
  private const float FeatureDescriptionWidth = 210f;

  private static readonly Dictionary<string, DosWallOrnamentRegistration>
      DosWallOrnamentRegistry =
      new Dictionary<string, DosWallOrnamentRegistration>(System.StringComparer.OrdinalIgnoreCase)
      {
        { "Hook", new DosWallOrnamentRegistration(4,
            "Assets/Art/Ornaments/Hook_F1_DOS_28x28.png",
            "Assets/Art/Ornaments/Hook_S1_14x19.png") },
        { "IronLock", new DosWallOrnamentRegistration(5,
            "Assets/Art/Keyholes/Iron_Keyhole_28x27.png",
            "Assets/Art/Keyholes/Iron_Lock_Side_14x19.png") },
        { "Manacles", new DosWallOrnamentRegistration(36,
            "Assets/Art/Ornaments/Manacles_F1.png",
            "Assets/Art/Ornaments/Manacles_S1.png") },
        { "EmptyTorchHolder", new DosWallOrnamentRegistration(38,
            "Assets/Art/Ornaments/Torch_Holder_Empty_F1_24x54.png",
            "Assets/Art/Ornaments/Torch_Holder_Empty_S1_20x40.png") },
        { "FullTorchHolder", new DosWallOrnamentRegistration(46,
            "Assets/Art/Ornaments/Torch_Holder_Full_F1_24x53.png",
            "Assets/Art/Ornaments/Torch_Holder_Full_S1_24x48.png") },
        { "Grate", new DosWallOrnamentRegistration(34,
            "Assets/Art/Ornaments/Grate_F1_32x20.png",
            "Assets/Art/Ornaments/Grate_S1_16x19.png") },
        { "WoodRing", new DosWallOrnamentRegistration(6,
            "Assets/Art/Ornaments/Wood_Ring_Front_28x26.png",
            "Assets/Art/Ornaments/Wood_Ring_Side_14x19.png") },
        { "Slime", new DosWallOrnamentRegistration(33,
            "Assets/Art/Ornaments/Slime_F1_22x16.png",
            "Assets/Art/Ornaments/Slime_S1_16x10.png") },
        { "LeverUp", new DosWallOrnamentRegistration(44,
            "Assets/Art/Ornaments/Lever_Up_Front_14x28.png",
            "Assets/Art/Ornaments/Lever_Up_Side_16x19.png") },
        { "LeverDown", new DosWallOrnamentRegistration(45,
            "Assets/Art/Ornaments/Lever_Down_Front_14x28.png",
            "Assets/Art/Ornaments/Lever_Down_Side_16x19.png") },
        { "SmallSwitch", new DosWallOrnamentRegistration(7,
            "Assets/Art/Ornaments/Small_Switch_Front_12x28.png",
            "Assets/Art/Ornaments/Small_Switch_Side_16x19.png") },
        { "TinySwitch", new DosWallOrnamentRegistration(14,
            "Assets/Art/Ornaments/Tiny_Switch_Front_30x28.png",
            "Assets/Art/Ornaments/Tiny_Switch_Side_12x19.png") },
        { "GreenSwitchOut", new DosWallOrnamentRegistration(15,
            "Assets/Art/Ornaments/Green_Switch_Out_Front_14x26.png",
            "Assets/Art/Ornaments/Green_Switch_Out_Side_16x19.png") },
        { "BlueSwitchOut", new DosWallOrnamentRegistration(16,
            "Assets/Art/Ornaments/Blue_Switch_Out_Front_14x26.png",
            "Assets/Art/Ornaments/Blue_Switch_Out_Side_16x19.png") },
        { "RedSwitchOut", new DosWallOrnamentRegistration(47,
            "Assets/Art/Ornaments/Red_Switch_Out_Front_16x26.png",
            "Assets/Art/Ornaments/Red_Switch_Out_Side_16x19.png") },
        { "EyeSwitch", new DosWallOrnamentRegistration(48,
            "Assets/Art/Ornaments/Eye_Switch_Front_32x17.png",
            "Assets/Art/Ornaments/Eye_Switch_Side_16x19.png") },
        { "BigSwitchOut", new DosWallOrnamentRegistration(49,
            "Assets/Art/Ornaments/Big_Switch_Out_Front_26x28.png",
            "Assets/Art/Ornaments/Big_Switch_Out_Side_16x19.png") },
        { "CrackSwitchOut", new DosWallOrnamentRegistration(50,
            "Assets/Art/Ornaments/Crack_Switch_Out_Front_30x28.png",
            "Assets/Art/Ornaments/Crack_Switch_Out_Side_16x19.png") },
        { "GreenSwitchIn", new DosWallOrnamentRegistration(51,
            "Assets/Art/Ornaments/Green_Switch_In_Front_14x26.png",
            "Assets/Art/Ornaments/Green_Switch_In_Side_16x19.png") },
        { "BlueSwitchIn", new DosWallOrnamentRegistration(52,
            "Assets/Art/Ornaments/Blue_Switch_In_Front_14x26.png",
            "Assets/Art/Ornaments/Blue_Switch_In_Side_16x19.png") },
        { "RedSwitchIn", new DosWallOrnamentRegistration(53,
            "Assets/Art/Ornaments/Red_Switch_In_Front_16x26.png",
            "Assets/Art/Ornaments/Red_Switch_In_Side_16x19.png") },
        { "BigSwitchIn", new DosWallOrnamentRegistration(54,
            "Assets/Art/Ornaments/Big_Switch_In_Front_26x28.png",
            "Assets/Art/Ornaments/Big_Switch_In_Side_16x19.png") },
        { "CrackSwitchIn", new DosWallOrnamentRegistration(55,
            "Assets/Art/Ornaments/Crack_Switch_In_Front_30x28.png",
            "Assets/Art/Ornaments/Crack_Switch_In_Side_16x19.png") },
        { "Fountain", new DosWallOrnamentRegistration(35,
            "Assets/Art/Ornaments/Fountain_Front_96x56.png",
            "Assets/Art/Ornaments/Fountain_Side_32x48.png") },
        { "ViAltar", new DosWallOrnamentRegistration(2,
            "Assets/Art/Ornaments/Altar_of_Vi_96,56.png",
            "Assets/Art/Ornaments/Altar_of_Vi_S1_20x48.png") },
        { "SquareAlcove", new DosWallOrnamentRegistration(1,
            "Assets/Art/Ornaments/Square_Alcove_Front_90x56.png",
            "Assets/Art/Ornaments/Square_Alcove_Side_16x48.png") },
        { "ChampionMirror", new DosWallOrnamentRegistration(43,
            "Assets/Art/Champions/Champion_Mirror_F1_48x43.png",
            "Assets/Art/Champions/Champion_Mirror_S1_16x35.png") }
      };

  private static readonly byte[] DosNativeOrnamentColorMap =
      { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15 };
  private DosOrnamentGeometryResolver dosOrnamentGeometry;
  private System.DateTime dosOrnamentGeometryWriteTime;
  private readonly Dictionary<string, Vector2Int> dosOrnamentOffsetDrafts =
      new Dictionary<string, Vector2Int>(System.StringComparer.OrdinalIgnoreCase);
  private readonly List<RenderedDosWallOrnament> renderedDosWallOrnaments =
      new List<RenderedDosWallOrnament>();
  private int renderedDosLevel, renderedDosX, renderedDosY;
  private DungeonFacing renderedDosFacing;
  // Not serialized: false after every script reload until the next compose,
  // so Game View hit tests never use an empty or stale rendered frame.
  [System.NonSerialized] private bool renderedDosComposed;

  // Dungeon viewport is X=0..223. Every left/right wall-ornament pair is the
  // same sprite mirrored around that width: rightX = 224 - leftX - spriteWidth.
  private const int DungeonViewportWidth = 224;

  // Front view of the Hall/level staircase when a Stairs tile is one cell
  // directly ahead. The 152x92 source was cropped from the original at
  // dungeon-view X=36, Y=44. The dungeon viewport begins at full-screen Y=33,
  // so full preview display Y is 77 and framebuffer Y is 31.
  private const string StairsDownF1AssetPath =
      "Assets/Art/Walls/Stairs/Stairs_Down_F1_152x92.png";
  private const int StairsDownF1X = 36;
  private const int StairsDownF1DisplayY = 50;

  // Original DOS near-right wall when a down-stairs tile is immediately to
  // the player's right. The source is an exact 32x91 crop from the original
  // 320x200 frame at screen X=192, top Y=33. It replaces normal RightF0.
  private const string StairsDownRightD1AssetPath =
      "Assets/Art/Walls/Stairs/Stairs_Down_Front_D1_32x91.png";
  private const int StairsDownRightD1X = 192;
  private const int StairsDownRightD1DisplayY = 33;
  // This crop lives inside the 224x136 dungeon viewport, not the full
  // 320x200 output. topY 33 with height 91 => framebuffer Y 12.
  private const int StairsDownRightD1FramebufferY = 12;
  private const string StairsS1PrefsPrefix = "DM.ViewEdit.StairsDownS1.";
  private int stairsS1X = StairsDownRightD1X;
  private int stairsS1TopY = StairsDownRightD1DisplayY;
  private bool stairsS1Mirror;
  private bool stairsS1PreviewEnabled = true;
  // Left-hand S1 shares the original 32x91 sprite but has separate calibration.
  private const string StairsS1LeftPrefsPrefix = "DM.ViewEdit.StairsDownS1Left.";
  private int stairsS1LeftX = 0;
  private int stairsS1LeftTopY = 33;
  private bool stairsS1LeftMirror = true;
  private bool stairsS1LeftPreviewEnabled = true;

  // D0 left-art stair-side calibration. ViewEdit only at this stage.
  private const string StairsD0LPrefsPrefix = "DM.ViewEdit.StairsDownD0L.";
  private int stairsD0LX = 208;
  private int stairsD0LTopY = 106;
  private bool stairsD0LMirror;
  private bool stairsD0LEnabled = true;

  // S2 stairs side sprite: ViewEdit calibration only, no rendering yet.
  // Independent Stairsdown S2 calibration at (4,14) South.
  private const string StairsdownS2PrefsPrefix = "DM.ViewEdit.StairsdownS2.";
  // APPLY-SAVED STAIRSDOWN S2 VALUES. Apply updates this literal in this .cs.
  private const string StairsdownS2Accepted = "172|95|true|true";
  private int stairsdownS2X = 174;
  private int stairsdownS2TopY = 96;
  private bool stairsdownS2Mirror;
  private bool stairsdownS2Enabled = true;

  // Independent S2 LEFT calibration for (4,15) North; UI only until verified.
  // F2 North stairs-down: separate editable calibration for (4,16) North.
  private const string StairsdownS2F2NorthPrefsPrefix = "DM.ViewEdit.StairsdownS2F2North.";
  private const string StairsdownS2F2NorthAccepted = "32|95|false|true";
  private int stairsdownS2F2NorthX = 0;
  private int stairsdownS2F2NorthTopY = 96;
  private bool stairsdownS2F2NorthMirror;
  private bool stairsdownS2F2NorthEnabled = true;

  private const string StairsdownS2LeftPrefsPrefix = "DM.ViewEdit.StairsdownS2Left.";
  private const string StairsdownS2LeftAccepted = "0|106|false|true";
  private int stairsdownS2LeftX;
  private int stairsdownS2LeftTopY;
  private bool stairsdownS2LeftMirror;
  private bool stairsdownS2LeftEnabled = true;



  // Separate unverified D2 reference calibration at (4,17) North.
  // Kept independent from the accepted (4,15) North S0 placement.
  private const string StairsS0D2NorthPrefsPrefix = "DM.ViewEdit.StairsS0D2North.";
  private const string StairsS0D2NorthAccepted = "60|88|false|true";
  private int stairsS0D2NorthX = 56;
  private int stairsS0D2NorthTopY = 80;
  private bool stairsS0D2NorthMirror;
  private bool stairsS0D2NorthEnabled = true;

  // Independent right-side S3 calibration at (4,13) South.
  // Keep independent from the left-side (4,17) North calibration.
  private const string StairsS3RightSouthPrefsPrefix = "DM.ViewEdit.StairsS3RightSouth.";
  private const string StairsS3RightSouthAccepted = "148|89|true|true";
  private int stairsS3RightSouthX = 152;
  private int stairsS3RightSouthTopY = 80;
  private bool stairsS3RightSouthMirror = true;
  private bool stairsS3RightSouthEnabled = true;

  // Level 1 stair-up side artwork: independent left and right calibration.
  private const string StairsUpS2LeftPrefs = "DM.ViewEdit.StairsUpS2Left.";
  private const string StairsUpS2RightPrefs = "DM.ViewEdit.StairsUpS2Right.";
  private const string StairsUpS2LeftAccepted = "0|91|false|true";
  private const string StairsUpS2RightAccepted = "194|91|true|true";
  private int stairsUpS2LeftX = 0, stairsUpS2LeftY = 61;
  private int stairsUpS2RightX = 194, stairsUpS2RightY = 61;
  private bool stairsUpS2LeftMirror, stairsUpS2RightMirror = true;
  private bool stairsUpS2LeftEnabled = true, stairsUpS2RightEnabled = true;

  // Front-facing up stairs at the Level 1 staircase landing.
  private const string StairsUpF1Prefs = "DM.ViewEdit.StairsUpF1.";
  private const string StairsUpF1Accepted = "32|42|false|true";
  private int stairsUpF1X = 32, stairsUpF1Y = 42;
  private bool stairsUpF1Mirror = false, stairsUpF1Enabled = true;

  // Right-hand side of the front up-staircase, Level 1 (4,0) South.
  // Independent left-hand calibration for the same S1 artwork.
  private const string StairsUpFrontS1LeftPrefs = "DM.ViewEdit.StairsUpFrontS1Left.";
  private const string StairsUpFrontS1LeftAccepted = "0|42|true|true";
  private int stairsUpFrontS1LeftX = 0, stairsUpFrontS1LeftY = 32;
  private bool stairsUpFrontS1LeftMirror = true, stairsUpFrontS1LeftEnabled = true;
  private const string StairsUpFrontS1Prefs = "DM.ViewEdit.StairsUpFrontS1.";
  private const string StairsUpFrontS1Accepted = "192|42|true|true";
  private int stairsUpFrontS1X = 192, stairsUpFrontS1Y = 32;
  private bool stairsUpFrontS1Mirror = false, stairsUpFrontS1Enabled = true;

  // Left-side distant stair-up piece at Level 1 (4,0) West.
  private const string StairsUpFrontS2Prefs = "DM.ViewEdit.StairsUpFrontS2.";
  private const string StairsUpFrontS2Accepted = "0|52|false|true";
  private int stairsUpFrontS2X = 0, stairsUpFrontS2Y = 52;
  private bool stairsUpFrontS2Mirror = false, stairsUpFrontS2Enabled = true;

  // Right-side S2 counterpart at Level 1 (2,0) East; independently calibrated.
  private const string StairsUpFrontS2RightPrefs = "DM.ViewEdit.StairsUpFrontS2Right.";
  private const string StairsUpFrontS2RightAccepted = "204|52|true|true";
  private int stairsUpFrontS2RightX = 204, stairsUpFrontS2RightY = 52;
  private bool stairsUpFrontS2RightMirror = true, stairsUpFrontS2RightEnabled = true;

  // Stair fragment on the left at Level 1 (5,0) West; uses the supplied native S3 sprite.
  private const string StairsUpFrontS3Prefs = "DM.ViewEdit.StairsUpFrontS3.";
  // Side stairs, left positions "x,y": own row; one ahead up; one ahead down;
  // two ahead. ViewEdit Apply rewrites this line.
  private const string SideStairsAccepted = "0,106;32,91;32,95;60,88";
  private const string StairsUpFrontS3Accepted = "60|88|false|true";
  private int stairsUpFrontS3X = 58, stairsUpFrontS3Y = 87;
  private bool stairsUpFrontS3Mirror = false, stairsUpFrontS3Enabled = true;

  // Right-side counterpart at Level 1 (1,0) East; independent calibration.
  private const string StairsUpFrontS3RightPrefs = "DM.ViewEdit.StairsUpFrontS3Right.";
  private const string StairsUpFrontS3RightAccepted = "150|87|true|true";
  private int stairsUpFrontS3RightX = 150, stairsUpFrontS3RightY = 87;
  private bool stairsUpFrontS3RightMirror = true, stairsUpFrontS3RightEnabled = true;


  // Pressure plate calibration at Level 0 (7,9) West.
  private const string PressurePadF1Prefs = "DM.ViewEdit.PressurePadF1.";
  private const string PressurePadF1Accepted = "80|128|false|true";
  private int pressurePadF1X, pressurePadF1Y;
  private bool pressurePadF1Mirror = false, pressurePadF1Enabled = true;

  // F2 floor pressure pad: independent editable calibration, same map feature.
  private const string PressurePadF2Prefs = "DM.ViewEdit.PressurePadF2.";
  private const string PressurePadF2Accepted = "91|110|false|true";
  private int pressurePadF2X, pressurePadF2Y;
  private bool pressurePadF2Mirror = false, pressurePadF2Enabled = true;

  // F3 floor pressure pad: independent editable calibration, same map feature.
  private const string PressurePadF3Prefs = "DM.ViewEdit.PressurePadF3.";
  private const string PressurePadF3Accepted = "97|100|false|true";
  private int pressurePadF3X, pressurePadF3Y;
  private bool pressurePadF3Mirror = false, pressurePadF3Enabled = true;

  // S1 left floor pressure pad: two forward, one tile to the left.
  private const string PressurePadS1Prefs = "DM.ViewEdit.PressurePadS1.";
  private const string PressurePadS1Accepted = "1|110|false|true";
  private int pressurePadS1X, pressurePadS1Y;
  private bool pressurePadS1Mirror = false, pressurePadS1Enabled = true;

  // Level 0 staircase landing, independent of Level 1 calibration.
  private const string StairsLevel0S0LeftPrefs = "DM.ViewEdit.StairsLevel0S0Left.";
  private const string StairsLevel0S0RightPrefs = "DM.ViewEdit.StairsLevel0S0Right.";
  private const string StairsLevel0S0LeftAccepted = "0|109|false|true";
  private const string StairsLevel0S0RightAccepted = "194|109|true|true";
  private int stairsLevel0S0LeftX = 0, stairsLevel0S0LeftY = 109;
  private int stairsLevel0S0RightX = 194, stairsLevel0S0RightY = 109;
  private bool stairsLevel0S0LeftMirror, stairsLevel0S0RightMirror = true;
  private bool stairsLevel0S0LeftEnabled = true, stairsLevel0S0RightEnabled = true;

  // ViewEdit controls for the down-stairs overlay. These are intentionally
  // editor-preview values (like the live wall controls) so the sprite can be
  // enabled/disabled and aligned without changing the map data.
  [SerializeField] private bool stairsDownF1PreviewEnabled = true;
  [SerializeField] private int stairsDownF1PreviewX = StairsDownF1X;
  [SerializeField] private int stairsDownF1PreviewDisplayY = StairsDownF1DisplayY;

  // Dynamic geometry can change which wall card is authoritative without the
  // player pose changing (for example after a script/domain reload). Keep a
  // tiny signature so ViewEdit rebuilds instead of continuing to show the
  // wall list from the previous renderer version.
  private bool dynamicGeometrySignatureInitialized;
  private bool cachedStairsDownRightD1Active;

  private const int DungeonViewportHeight = 136;

  // Original Dungeon Master / CSBwin viewport lighting palettes.
  // Six discrete 16-colour states, decoded from asciidump.txt.
  // Stage 1 is full light; Stage 6 is the darkest no-light state.
  private static readonly Color32[][] DungeonViewportLightPalettes =
  {
    new[]
    {
      new Color32(0, 0, 0, 255),
      new Color32(109, 109, 109, 255),
      new Color32(146, 146, 146, 255),
      new Color32(109, 36, 0, 255),
      new Color32(0, 219, 219, 255),
      new Color32(146, 73, 0, 255),
      new Color32(0, 146, 0, 255),
      new Color32(0, 219, 0, 255),
      new Color32(255, 0, 0, 255),
      new Color32(255, 182, 0, 255),
      new Color32(219, 146, 109, 255),
      new Color32(255, 255, 0, 255),
      new Color32(73, 73, 73, 255),
      new Color32(182, 182, 182, 255),
      new Color32(0, 0, 255, 255),
      new Color32(255, 255, 255, 255)
    },
    new[]
    {
      new Color32(0, 0, 0, 255),
      new Color32(73, 73, 73, 255),
      new Color32(109, 109, 109, 255),
      new Color32(109, 36, 0, 255),
      new Color32(0, 219, 219, 255),
      new Color32(146, 36, 0, 255),
      new Color32(0, 109, 0, 255),
      new Color32(0, 182, 0, 255),
      new Color32(219, 0, 0, 255),
      new Color32(219, 146, 0, 255),
      new Color32(182, 109, 73, 255),
      new Color32(255, 219, 0, 255),
      new Color32(36, 36, 36, 255),
      new Color32(146, 146, 146, 255),
      new Color32(0, 0, 219, 255),
      new Color32(219, 219, 219, 255)
    },
    new[]
    {
      new Color32(0, 0, 0, 255),
      new Color32(36, 36, 36, 255),
      new Color32(73, 73, 73, 255),
      new Color32(73, 36, 0, 255),
      new Color32(0, 219, 219, 255),
      new Color32(109, 36, 0, 255),
      new Color32(0, 73, 0, 255),
      new Color32(0, 146, 0, 255),
      new Color32(182, 0, 0, 255),
      new Color32(182, 109, 0, 255),
      new Color32(146, 73, 36, 255),
      new Color32(255, 182, 0, 255),
      new Color32(0, 0, 0, 255),
      new Color32(109, 109, 109, 255),
      new Color32(0, 0, 182, 255),
      new Color32(182, 182, 182, 255)
    },
    new[]
    {
      new Color32(0, 0, 0, 255),
      new Color32(0, 0, 0, 255),
      new Color32(36, 36, 36, 255),
      new Color32(36, 0, 0, 255),
      new Color32(0, 219, 219, 255),
      new Color32(73, 36, 0, 255),
      new Color32(0, 36, 0, 255),
      new Color32(0, 109, 0, 255),
      new Color32(146, 0, 0, 255),
      new Color32(146, 73, 0, 255),
      new Color32(109, 36, 0, 255),
      new Color32(219, 146, 0, 255),
      new Color32(0, 0, 0, 255),
      new Color32(73, 73, 73, 255),
      new Color32(0, 0, 146, 255),
      new Color32(146, 146, 146, 255)
    },
    new[]
    {
      new Color32(0, 0, 0, 255),
      new Color32(0, 0, 0, 255),
      new Color32(0, 0, 0, 255),
      new Color32(0, 0, 0, 255),
      new Color32(0, 219, 219, 255),
      new Color32(36, 0, 0, 255),
      new Color32(0, 0, 0, 255),
      new Color32(0, 73, 0, 255),
      new Color32(109, 0, 0, 255),
      new Color32(109, 36, 0, 255),
      new Color32(73, 0, 0, 255),
      new Color32(182, 109, 0, 255),
      new Color32(0, 0, 0, 255),
      new Color32(36, 36, 36, 255),
      new Color32(0, 0, 109, 255),
      new Color32(109, 109, 109, 255)
    },
    new[]
    {
      new Color32(0, 0, 0, 255),
      new Color32(0, 0, 0, 255),
      new Color32(0, 0, 0, 255),
      new Color32(0, 0, 0, 255),
      new Color32(0, 219, 219, 255),
      new Color32(0, 0, 0, 255),
      new Color32(0, 0, 0, 255),
      new Color32(0, 36, 0, 255),
      new Color32(73, 0, 0, 255),
      new Color32(73, 0, 0, 255),
      new Color32(36, 0, 0, 255),
      new Color32(109, 73, 0, 255),
      new Color32(0, 0, 0, 255),
      new Color32(0, 0, 0, 255),
      new Color32(0, 0, 73, 255),
      new Color32(73, 73, 73, 255)
    }
  };


  private const string DefaultViewportLayoutPath =
      "Assets/Dungeon Master/ViewportLayout.asset";

  private const int PreviewWidth = 320;
  private const int PreviewHeight = 200;

  // ViewEdit info panel: a separate strip left of the 320x200 screen, Edit
  // Mode only. It is not part of the DOS image; the 320x200 texture and all
  // its drawing code are unchanged. Owner choice 2026-12-10: the panel is
  // sized for skill levels up to 10, 'FIGHTER 10 - 511.999/512.000'
  // (28 chars x 6 px - 1 + 3 px screen gap = 170). From level 11 on (XP of
  // 512.000 and more) lines get longer and are cut at the left: widen this
  // constant then (194 covers every level). The 320x200 screen never moves;
  // the text ends InfoPanelScreenGap px left of the screen and its width
  // follows the widest line currently shown. Game View: 490x200.
  private const int InfoPanelWidth = 170;
  private const int InfoPanelScreenGap = 3;
  // Game View fixed resolution for Edit Mode (used by EditorLayoutShortcut).
  internal const int CoderGameViewWidth = PreviewWidth + InfoPanelWidth;
  internal const int CoderGameViewHeight = PreviewHeight;
  private const int InfoPanelLineHeight = 7;
  private const int InfoPanelChampionGap = 3;
  private const int InfoPanelMinMessageChars = 10;
  private const int InfoPanelMaxMessages = 64;
  private const string InfoPanelObjectName = "ViewEditInfoPanel";
  private static readonly List<string> s_infoPanelMessages = new List<string>();
  private static readonly List<string> s_infoPanelOverviewLines = new List<string>();
  private static readonly List<Color32> s_infoPanelOverviewColors = new List<Color32>();
  private static Texture2D s_infoPanelTexture;
  private static RawImage s_infoPanelImage;

  // NORMAL-WALL REBOOT:
  // Until the new geometry renderer is built, old normal-wall rendering is
  // completely disconnected. Only the relative geometry snapshot is active.
  private const bool GeometryFoundationOnly = false;
  private static readonly string[] PieceSearchFamilyOptions =
  {
    "",
    "Front",
    "Left",
    "Right",
    "LeftD3",
    "RightD3",
    "Active",
  };

  /// <summary>
  /// Locked (1,2) South kit Enabled baseline for ViewportLayout.asset disk writes.
  /// Source: LockedBackup/ViewportLayout_1_2_South.asset + walls.txt.
  /// </summary>
  private static readonly (string Name, bool Enabled)[] KitBaselineEnabled =
  {
    ("Ceiling", true),
    ("Ceiling Strip 84", false),
    ("Ceiling Strip 85", false),
    ("Floor", true),
    ("Front Wall F3", false),
    ("Wall F3Left", true),
    ("Wall F3Right", true),
    ("Wall D3L2", false),
    ("Wall D3R2", false),
    ("Front Wall F2", false),
    ("Wall F2Left", true),
    ("Wall F2Right", false),
    ("Front Wall F1", false),
    ("Wall F1Left", true),
    ("Wall F1Right", true),
    ("Wall F0Left", true),
    ("Wall F0Right", true),
    ("Movement Arrows", true),
    ("Champion Status Slot 1", true),
    ("Champion Status Slot 2", true),
    ("Champion Status Slot 3", true),
    ("Champion Status Slot 4", true),
  };

  [System.NonSerialized]
  private ViewportLayout layout;
  [System.NonSerialized]
  private DungeonGraphics graphics;
  [System.NonSerialized]
  private Texture2D cachedNativeFrontF1ReadableCopy;
  private const string NativeFrontF1AssetPath =
      DungeonGraphics.FrontWallF1NativeAssetPath;

  [System.NonSerialized]
  private Texture2D cachedNativeFrontF2ReadableCopy;
  private const string NativeFrontF2AssetPath =
      DungeonGraphics.FrontWallF2NativeAssetPath;

  [System.NonSerialized]
  private Texture2D cachedNativeFrontF3ReadableCopy;
  private const string NativeFrontF3AssetPath =
      DungeonGraphics.FrontWallF3NativeAssetPath;
  private Vector2 editorScroll;
  private bool scrollToBottomOnNextRepaint;
  private int lastPlayModeScrollX = int.MinValue;
  private int lastPlayModeScrollY = int.MinValue;
  private DungeonFacing lastPlayModeScrollFacing = (DungeonFacing)(-1);
  private int pieceSearchFamilyIndex;
  private bool showWallsActivFilter;
  private bool showOnlyWallsNeededForCurrentPose;
  private bool previewDisableAllWalls;
  private readonly HashSet<ViewportPiece> piecesListedBeforeHide = new HashSet<ViewportPiece>();

  // A wall card that the user touches in ViewEdit stays listed for the whole
  // current pose, even if its Enabled toggle is turned OFF and geometry would
  // otherwise remove it from the needed-walls list. Store the V17 family name
  // so alias cards such as RightD3 / Wall D3R2 and LeftD3 / Wall D3L2 share
  // the same sticky row state. The set is discarded automatically on any
  // X/Y/facing/level change.
  private readonly HashSet<string> previewStickyVisibleWallFamilies =
      new HashSet<string>(System.StringComparer.Ordinal);
  private int previewStickyPoseLevel = int.MinValue;
  private int previewStickyPoseX = int.MinValue;
  private int previewStickyPoseY = int.MinValue;
  private DungeonFacing previewStickyPoseFacing = (DungeonFacing)(-1);

  private readonly HashSet<string> resurrectedChampionNames =
      new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);
  // DOS RESURRECT: index into recruitedChampionNames, -1 = no leader.
  // F0282 sets the leader to champion 0 when the party has one champion.
  private const string PrefsReincarnatedFlagPrefix = "ViewportLayoutEditor.Reincarnated.";
  // +12 total. Order: Luck, Strength, Dexterity, Wisdom, Vitality, AntiMagic, AntiFire.
  private static readonly int[] ReincarnationAttributeBonus = { 0, 2, 2, 2, 2, 2, 2 };
  private const string PrefsReincarnatedNamePrefix = "ViewportLayoutEditor.ReincarnatedName.";
  private const string PrefsReincarnatedTitlePrefix = "ViewportLayoutEditor.ReincarnatedTitle.";
  private const string ReincarnationKeys = "ABCDEFGHIJKLMNOPQRSTU\tVWXYZ,.;: \t";
  private const string ActionEmptyHandAssetPath = "Assets/Art/Interface/Action_Empty_Hand_14x13.png";
  private static bool actionEmptyHandMissingLogged;
  private static readonly HashSet<string> PreviewActionIconMissingLogged = new HashSet<string>();
  // Action area menu for an empty action hand (owner request 2026-12-09, DOS screenshot).
  private const int PreviewActionAreaX = 233;
  private const int PreviewActionAreaY = 77;
  private const int PreviewActionAreaWidth = 87;
  private const int PreviewActionAreaHeight = 45;
  private static readonly string[] PreviewEmptyHandActions = { "PUNCH", "KICK", "WAR CRY" };
  // Owner rule 2026-12-09: these actions all play Assets/Audio/Combat_Attack.wav.
  private static readonly HashSet<string> PreviewCombatAttackSoundActions = new HashSet<string>
  {
    "PUNCH", "KICK", "SWING", "THROW", "BASH", "MELEE", "CHOP", "HIT",
    "STAB", "THRUST", "JAB", "SLASH", "CLEAVE", "BERZERK", "STUN", "PARRY"
  };
  private int previewActingChampionSlot = -1;
  // DOS action cooldown ("Fatigue", dmweb actions table) in clock ticks; 6 ticks = 1 s.
  // PUNCH 1, KICK 5, WAR CRY 3, SLASH 4 confirmed; PARRY 18 from the owner, unconfirmed.
  private static readonly Dictionary<string, int> PreviewActionFatigueTicks = new Dictionary<string, int>
  {
    { "PUNCH", 1 }, { "KICK", 5 }, { "WAR CRY", 3 }, { "SLASH", 4 }, { "PARRY", 18 },
    { "THROW", 0 }, // owner-supplied 2026-12-09, unconfirmed: no cooldown
    { "STAB", 5 }, // owner-supplied 2026-12-09, unconfirmed
    { "SWING", 6 }, // owner-supplied list 2026-12-09 (Swing/Block 6), unconfirmed
    { "FREEZE LIFE", 20 }, // dmweb actions table: Fatigue 20
    { "SHOOT", 14 }, // owner-supplied list 2026-12-09, unconfirmed
    { "BASH", 20 }, // owner-supplied list 2026-12-09 (Melee/Bash 20), unconfirmed
    { "CHOP", 8 }, // owner-supplied list 2026-12-09 (Chop/Hack 8), unconfirmed
    // Remaining weapon actions: DOS cooldown table (Byte19914,
    // Research_Results/07_Combat_Mechanics.md).
    { "BLOW HORN", 6 }, { "BRANDISH", 10 }, { "CONFUSE", 10 }, { "JAB", 2 },
    { "THRUST", 16 }, { "BERZERK", 30 }, { "FIREBALL", 42 }, { "DISPELL", 31 },
    { "LIGHTNING", 38 }, { "DISRUPT", 9 }, { "MELEE", 20 }, { "INVOKE", 16 },
    { "CLEAVE", 12 }, { "STUN", 7 }, { "FIRESHIELD", 35 }, { "FLUXCAGE", 2 },
    { "LIGHT", 10 }, { "WINDOW", 15 }, { "FUSE", 2 }
  };
  // DOS action experience: graphic 0x230 experienceForAttacking and SkillNumber
  // (Research_Results/07_Combat_Mechanics.md); class = major skill of SkillNumber.
  // WAR CRY and CALM add their WarCryEtc grant (12, 35; halved on a failed fear
  // check, not modelled). STAB: the DOS 3.4 action sets (FIRES_UNPACKED.EXE,
  // offset 165228, 44 x 6 bytes) give Dagger (set 12), Arrow/Slayer (26) and
  // Poison Dart (40) action 9 (STAB, skill 9 Fight), not action 14 (STAB,
  // skill 5 Thrust). HEAL is computed in AwardPreviewActionExperience; THROW
  // uses AwardThrowingExperience (ThrowByCharacter amount + table 5).
  private static readonly Dictionary<string, (string className, int amount)> PreviewActionExperience =
      new Dictionary<string, (string className, int amount)>
  {
    { "PUNCH", ("NINJA", 8) },          // skill 9 Fight
    { "KICK", ("NINJA", 13) },          // skill 9 Fight
    { "STAB", ("NINJA", 15) },          // action 9, skill 9 Fight
    { "WAR CRY", ("PRIEST", 7 + 12) },  // skill 14 Influence, table 7 + WarCryEtc 12
    { "SWING", ("FIGHTER", 6) },        // skill 4 Swing
    { "SLASH", ("FIGHTER", 9) },        // skill 4 Swing
    { "PARRY", ("FIGHTER", 17) },       // skill 7 Parry
    { "CHOP", ("FIGHTER", 10) },        // skill 6 Club
    { "BASH", ("FIGHTER", 11) },        // skill 6 Club
    { "SHOOT", ("NINJA", 9) },          // skill 11 Shoot
    { "CLIMB DOWN", ("NINJA", 15) },    // skill 8 Steal
    { "FREEZE LIFE", ("PRIEST", 22) },  // skill 14 Influence
    { "SPELLSHIELD", ("PRIEST", 20) },  // skill 15 Defend
    { "CALM", ("PRIEST", 35) },         // skill 14 Influence, table 0 + WarCryEtc 35
    // Remaining weapon actions, same DOS table. BLOW HORN, CONFUSE and
    // BRANDISH have a flat grant of 0 and are not listed.
    { "JAB", ("FIGHTER", 11) },         // skill 5 Thrust
    { "THRUST", ("FIGHTER", 19) },      // skill 5 Thrust
    { "BERZERK", ("FIGHTER", 40) },     // skill 4 Swing
    { "CLEAVE", ("FIGHTER", 12) },      // skill 4 Swing
    { "MELEE", ("FIGHTER", 24) },       // skill 6 Club
    { "STUN", ("FIGHTER", 10) },        // skill 6 Club
    { "FIRESHIELD", ("PRIEST", 20) },   // skill 15 Defend
    { "FIREBALL", ("WIZARD", 35) },     // skill 16 Fire
    { "DISPELL", ("WIZARD", 25) },      // skill 17 Air
    { "LIGHTNING", ("WIZARD", 30) },    // skill 17 Air
    { "DISRUPT", ("WIZARD", 10) },      // skill 17 Air
    { "LIGHT", ("WIZARD", 20) },        // skill 17 Air
    { "WINDOW", ("WIZARD", 30) },       // skill 18 Earth
    { "INVOKE", ("WIZARD", 25) },       // skill 3 Wizard
    { "FLUXCAGE", ("WIZARD", 12) },     // skill 3 Wizard
    { "FUSE", ("WIZARD", 1) }           // skill 3 Wizard
  };
  // DOS skill of each action (graphic 0x230 SkillNumber, Research_Results/
  // 07_Combat_Mechanics.md). STAB is action 9, the one weapons use.
  private static readonly Dictionary<string, int> PreviewActionSkill = new Dictionary<string, int>
  {
    { "PUNCH", 9 }, { "KICK", 9 }, { "WAR CRY", 14 }, { "STAB", 9 },
    { "SLASH", 4 }, { "SWING", 4 }, { "PARRY", 7 }, { "CHOP", 6 },
    { "BASH", 6 }, { "SHOOT", 11 }, { "THROW", 10 }, { "CLIMB DOWN", 8 },
    { "FREEZE LIFE", 14 }, { "SPELLSHIELD", 15 }, { "CALM", 14 }, { "HEAL", 13 },
    { "JAB", 5 }, { "THRUST", 5 }, { "BERZERK", 4 }, { "CLEAVE", 4 },
    { "MELEE", 6 }, { "STUN", 6 }, { "FIRESHIELD", 15 }, { "FIREBALL", 16 },
    { "DISPELL", 17 }, { "LIGHTNING", 17 }, { "DISRUPT", 17 }, { "LIGHT", 17 },
    { "WINDOW", 18 }, { "INVOKE", 3 }, { "FLUXCAGE", 3 }, { "FUSE", 3 },
    { "BRANDISH", 14 }, { "CONFUSE", 14 }, { "BLOW HORN", 14 }
  };
  // Minimum mastery of each menu row (DOS 3.4 action sets, FIRES_UNPACKED.EXE
  // offset 165228, level bytes), by the full menu. 0 = always shown. Mastery 2
  // is Neophyte. Menus not listed have no locked rows.
  private static readonly Dictionary<string, int[]> PreviewActionMinimumMastery =
      new Dictionary<string, int[]>
  {
    { "SWING,LIGHTNING", new[] { 0, 3 } },
    { "SWING,FIREBALL", new[] { 0, 7 } },
    { "SLASH,BRANDISH,CONFUSE", new[] { 0, 2, 3 } },
    { "JAB,CHOP,LIGHTNING", new[] { 0, 0, 4 } },
    { "CHOP,MELEE,FIREBALL", new[] { 0, 2, 6 } },
    { "PARRY,BRANDISH,FIRESHIELD", new[] { 0, 3, 5 } },
    { "THROW,STAB,SLASH", new[] { 0, 0, 2 } },
    { "SWING,PARRY,CHOP", new[] { 0, 2, 3 } },
    { "JAB,PARRY,THRUST", new[] { 0, 1, 5 } },
    { "SLASH,PARRY,MELEE", new[] { 0, 1, 5 } },
    { "CHOP,MELEE,THRUST", new[] { 0, 5, 6 } },
    { "STAB,CHOP,CLEAVE", new[] { 0, 2, 5 } },
    { "JAB,CLEAVE,DISRUPT", new[] { 0, 2, 4 } },
    { "SWING,THRUST,BERZERK", new[] { 0, 5, 7 } },
    { "SWING,CHOP,MELEE", new[] { 0, 0, 5 } },
    { "CHOP,CLEAVE,BERZERK", new[] { 0, 3, 8 } },
    { "SWING,BASH,STUN", new[] { 0, 2, 4 } },
    { "SWING,STUN,MELEE", new[] { 0, 3, 6 } },
    { "CALM,SPELLSHIELD,HEAL", new[] { 0, 2, 3 } },
    { "CALM,SPELLSHIELD,FIRESHIELD", new[] { 0, 3, 4 } },
    { "PARRY,LIGHT,DISPELL", new[] { 0, 0, 3 } },
    { "SWING,DISPELL,FIRESHIELD", new[] { 0, 3, 4 } },
    { "HEAL,CALM,BRANDISH", new[] { 0, 2, 3 } },
    { "SWING,LIGHTNING,WINDOW", new[] { 0, 2, 4 } },
    { "PARRY,HEAL,LIGHT", new[] { 0, 3, 4 } }
  };
  // Weapon action menus by NormalizeChampionAssetKey(item name). Each entry lists
  // every row; PreviewActionMinimumMastery hides rows that need more skill.
  private static readonly Dictionary<string, string[]> PreviewWeaponActionMenus =
      new Dictionary<string, string[]>
  {
    { "SAMURAISWORD", new[] { "SLASH", "PARRY", "MELEE" } },
    { "ROCK", new[] { "THROW" } }, // owner 2026-12-09
    // Dagger (dmweb: Throw (0,0), Stab (48,0), Slash (16,2)).
    { "DAGGER", new[] { "THROW", "STAB", "SLASH" } },
    // Staff (dmweb: Swing (16,0); action set 5 like Torch and Stick). Owner 2026-12-10.
    { "STAFF", new[] { "SWING" } },
    // Torch: same action set 5 as Staff and Stick (dmweb Torch damage 8). Owner 2026-12-10.
    { "TORCH", new[] { "SWING" } },
    // Arrow (dmweb: Throw (0,0), Stab (48,0)). Owner 2026-12-10.
    { "ARROW", new[] { "THROW", "STAB" } },
    // Poison Dart behaves like the Arrow (owner 2026-12-10; dmweb training page
    // lists it under Ninja Throw and Stab). Loader name 'Poison Dart'.
    { "POISONDART", new[] { "THROW", "STAB" } },
    { "DART", new[] { "THROW", "STAB" } },
    // Ven Potion (poison bomb): THROW only, from either hand (owner 2026-12-15).
    { "VENPOTION", new[] { "THROW" } },
    // Throwing Star handled like the Poison Dart (owner 2026-12-10). Note: the
    // dmweb training page lists it under Ninja Throw but not under Stab.
    { "THROWINGSTAR", new[] { "THROW", "STAB" } },
    // Magical Box blue/green: action set 38, FREEZE LIFE only; the box is used up.
    // Floor items are named "Magical Box A" (blue) / "B" (green). Owner 2026-12-10.
    { "MAGICALBOXA", new[] { "FREEZE LIFE" } },
    { "MAGICALBOXB", new[] { "FREEZE LIFE" } },
    { "BLUEMAGICALBOX", new[] { "FREEZE LIFE" } },
    { "MAGICALBOXBLUE", new[] { "FREEZE LIFE" } },
    { "GREENMAGICALBOX", new[] { "FREEZE LIFE" } },
    { "MAGICALBOXGREEN", new[] { "FREEZE LIFE" } },
    // Sling: action set 27 like the bows, SHOOT only (dmweb: Ninja Shoot). Owner 2026-12-10.
    { "SLING", new[] { "SHOOT" } },
    // Bow: same action set 27 as the Sling; shoots an Arrow/Slayer from the
    // ready hand, else NEED AMMO (PreviewShootAmmunition). Owner 2026-12-10.
    { "BOW", new[] { "SHOOT" } },
    // Club and Stone Club: action set 24 (project object data). THROW, BASH as
    // in the owner's DOS screenshot (TIGGY THROW/BASH); dmweb lists Club and
    // Stone Club under Ninja Throw. Owner 2026-12-10.
    { "CLUB", new[] { "THROW", "BASH" } },
    { "STONECLUB", new[] { "THROW", "BASH" } },
    // Rope (Junk subtype 45, action set 39). Owner 2026-12-10: menu only; the
    // climb itself (pit in front -> party down one level, no fall damage) is a
    // todo in Progression.json next_actions.
    { "ROPE", new[] { "CLIMB DOWN" } },
    // Sword (Weapon subtype 10, action set 13).
    { "SWORD", new[] { "SWING", "PARRY", "CHOP" } },
    // Axe (Weapon subtype 18, action set 20). DOS 3.4 action sets
    // (FIRES_UNPACKED.EXE offset 165228): SWING, CHOP, MELEE with level bytes
    // 0 and 5. Owner 2026-12-11.
    { "AXE", new[] { "SWING", "CHOP", "MELEE" } },
    // Wand (Junk/Weapon subtype 35, action set 28). Owner 2026-12-10: all three
    // rows; effects, charges, sounds and skill gating are todo (next_actions).
    { "WAND", new[] { "CALM", "SPELLSHIELD", "HEAL" } },
    // All other weapons: DOS 3.4 action sets (FIRES_UNPACKED.EXE offset 165228),
    // Both the dungeon loader name and
    // the item table name of a weapon are listed.
    // Eye of Time
    { "EYEOFTIME", new[] { "PUNCH", "FREEZE LIFE" } },
    { "EYEOFTIMEFULL", new[] { "PUNCH", "FREEZE LIFE" } },
    { "EYEOFTIMEEMPTY", new[] { "PUNCH", "FREEZE LIFE" } },
    // Storm Ring
    { "STORMRING", new[] { "SWING", "LIGHTNING" } },
    { "STORMRINGFULL", new[] { "SWING", "LIGHTNING" } },
    { "STORMRINGEMPTY", new[] { "SWING", "LIGHTNING" } },
    // Flamitt
    { "FLAMITT", new[] { "SWING", "FIREBALL" } },
    { "FLAMITTFULL", new[] { "SWING", "FIREBALL" } },
    { "FLAMITTEMPTY", new[] { "SWING", "FIREBALL" } },
    // Staff of Claws
    { "STAFFOFCLAWS", new[] { "SLASH", "BRANDISH", "CONFUSE" } },
    { "STAFFOFCLAWSFULL", new[] { "SLASH", "BRANDISH", "CONFUSE" } },
    { "STAFFOFCLAWSEMPTY", new[] { "SLASH", "BRANDISH", "CONFUSE" } },
    // Bolt Blade (dungeon name 'Storm')
    { "BOLTBLADE", new[] { "JAB", "CHOP", "LIGHTNING" } },
    { "BOLTBLADEFULL", new[] { "JAB", "CHOP", "LIGHTNING" } },
    { "BOLTBLADEEMPTY", new[] { "JAB", "CHOP", "LIGHTNING" } },
    { "STORM", new[] { "JAB", "CHOP", "LIGHTNING" } },
    // Fury (Ra Blade)
    { "FURY", new[] { "CHOP", "MELEE", "FIREBALL" } },
    { "FURYFULL", new[] { "CHOP", "MELEE", "FIREBALL" } },
    { "FURYEMPTY", new[] { "CHOP", "MELEE", "FIREBALL" } },
    { "RABLADE", new[] { "CHOP", "MELEE", "FIREBALL" } },
    // The Firestaff, incomplete
    { "THEFIRESTAFF", new[] { "PARRY", "BRANDISH", "FIRESHIELD" } },
    { "THEFIRESTAFFA", new[] { "PARRY", "BRANDISH", "FIRESHIELD" } },
    // Falchion
    { "FALCHION", new[] { "SWING", "PARRY", "CHOP" } },
    // Rapier
    { "RAPIER", new[] { "JAB", "PARRY", "THRUST" } },
    // Sabre (Biter)
    { "SABRE", new[] { "SLASH", "PARRY", "MELEE" } },
    { "BITER", new[] { "SLASH", "PARRY", "MELEE" } },
    // Delta (Side Splitter)
    { "DELTA", new[] { "CHOP", "MELEE", "THRUST" } },
    { "SIDESPLITTER", new[] { "CHOP", "MELEE", "THRUST" } },
    // Diamond Edge
    { "DIAMONDEDGE", new[] { "STAB", "CHOP", "CLEAVE" } },
    // Vorpal Blade
    { "VORPALBLADE", new[] { "JAB", "CLEAVE", "DISRUPT" } },
    // The Inquisitor (Dragon Fang)
    { "THEINQUISITOR", new[] { "SWING", "THRUST", "BERZERK" } },
    { "INQUISITOR", new[] { "SWING", "THRUST", "BERZERK" } },
    { "DRAGONFANG", new[] { "SWING", "THRUST", "BERZERK" } },
    // Hardcleave (Executioner)
    { "HARDCLEAVE", new[] { "CHOP", "CLEAVE", "BERZERK" } },
    { "EXECUTIONER", new[] { "CHOP", "CLEAVE", "BERZERK" } },
    // Mace, Mace of Order
    { "MACE", new[] { "SWING", "BASH", "STUN" } },
    { "MACEOFORDER", new[] { "SWING", "BASH", "STUN" } },
    // Morningstar
    { "MORNINGSTAR", new[] { "SWING", "STUN", "MELEE" } },
    // Crossbow, Speedbow, Claw Bow
    { "CROSSBOW", new[] { "SHOOT" } },
    { "SPEEDBOW", new[] { "SHOOT" } },
    { "CLAWBOW", new[] { "SHOOT" } },
    // Slayer
    { "SLAYER", new[] { "THROW", "STAB" } },
    { "SLAYERARROW", new[] { "THROW", "STAB" } },
    // Stick, Dragon Spit
    { "STICK", new[] { "SWING" } },
    { "DRAGONSPIT", new[] { "SWING" } },
    // Teo Wand
    { "TEOWAND", new[] { "CALM", "SPELLSHIELD", "FIRESHIELD" } },
    // Yew Staff
    { "YEWSTAFF", new[] { "PARRY", "LIGHT", "DISPELL" } },
    // Staff of Manar (Staff of Irra)
    { "STAFFOFMANAR", new[] { "SWING", "DISPELL", "FIRESHIELD" } },
    { "STAFFOFIRRA", new[] { "SWING", "DISPELL", "FIRESHIELD" } },
    // Snake Staff (Cross of Neta)
    { "SNAKESTAFF", new[] { "HEAL", "CALM", "BRANDISH" } },
    { "CROSSOFNETA", new[] { "HEAL", "CALM", "BRANDISH" } },
    // The Conduit (Serpent Staff)
    { "THECONDUIT", new[] { "SWING", "LIGHTNING", "WINDOW" } },
    { "SERPENTSTAFF", new[] { "SWING", "LIGHTNING", "WINDOW" } },
    // Sceptre of Lyf
    { "SCEPTREOFLYF", new[] { "PARRY", "HEAL", "LIGHT" } },
    // Horn of Fear
    { "HORNOFFEAR", new[] { "BLOW HORN" } },
    // The Firestaff, complete
    { "THEFIRESTAFFCOMPLETE", new[] { "INVOKE", "FUSE", "FLUXCAGE" } },
    { "THEFIRESTAFFB", new[] { "INVOKE", "FUSE", "FLUXCAGE" } }
  };
  // SHOOT ammunition per launcher, by NormalizeChampionAssetKey; must be held in
  // the ready hand (left hand on screen). Owner 2026-12-10: the sling shoots rocks.
  private static readonly Dictionary<string, string[]> PreviewShootAmmunition =
      new Dictionary<string, string[]>
  {
    { "SLING", new[] { "ROCK" } },
    // Bows: used by the ammo auto-placement (left hand first); no SHOOT menu yet.
    { "BOW", new[] { "ARROW", "SLAYER", "SLAYERARROW" } },
    { "CROSSBOW", new[] { "ARROW", "SLAYER", "SLAYERARROW" } },
    { "SPEEDBOW", new[] { "ARROW", "SLAYER", "SLAYERARROW" } },
    { "CLAWBOW", new[] { "ARROW", "SLAYER", "SLAYERARROW" } }
  };
  // Ammunition that goes into the empty off (left) hand first when the attack
  // hand holds this launcher: only what the launcher can shoot, as in the
  // original game (bows: arrows/slayers, class 10; sling: rocks). A Poison Dart
  // (class 12) is not bow ammunition (owner decision 2026-12-10 21:58).
  private static readonly Dictionary<string, string[]> LauncherOffHandFirstItems =
      new Dictionary<string, string[]>
  {
    { "SLING", new[] { "ROCK" } },
    { "BOW", new[] { "ARROW", "SLAYER", "SLAYERARROW" } },
    { "CROSSBOW", new[] { "ARROW", "SLAYER", "SLAYERARROW" } },
    { "SPEEDBOW", new[] { "ARROW", "SLAYER", "SLAYERARROW" } },
    { "CLAWBOW", new[] { "ARROW", "SLAYER", "SLAYERARROW" } }
  };
  // Owner 2026-12-10: throwable ammunition that is auto-placed when dropped on a
  // champion (status box, mirror, open sheet outside a slot).
  private static readonly HashSet<string> ChampionAutoAmmoItems = new HashSet<string>
  {
    "ARROW", "SLAYER", "SLAYERARROW", "ROCK", "POISONDART", "THROWINGSTAR", "DAGGER"
  };
  // Owner 2026-12-10 (Linflas screenshot): slots that take throwable ammunition,
  // filled top to bottom, left to right: upper side pouch (5,72) and first
  // quiver cell (61,72), then (78,72), then the lower row (5,89), (61,89), (78,89).
  private static readonly Vector2Int[] ChampionAutoAmmoSlots =
  {
    new Vector2Int(5, 72), new Vector2Int(61, 72), new Vector2Int(78, 72),
    new Vector2Int(5, 89), new Vector2Int(61, 89), new Vector2Int(78, 89)
  };
  private const double PreviewDosClockTickSeconds = 1.0 / 6.0;
  private readonly Dictionary<string, double> previewActionDisabledUntil =
      new Dictionary<string, double>(System.StringComparer.OrdinalIgnoreCase);
  // Top-down bit rows, with bit 7 at the left edge.
  private static readonly byte[] ReincarnationArrow = { 0x00, 0x08, 0x0C, 0xFE, 0x0C, 0x08, 0x00, 0x00 };
  private const double ReincarnationCursorBlinkSeconds = 0.5;
  private double reincarnationCursorNextBlink;
  private bool reincarnationCursorLit;
  private bool reincarnationNaming;
  private bool reincarnationEditingTitle;
  private string reincarnationFirstName = string.Empty;
  private string reincarnationTitle = string.Empty;
  // Temporary ViewEdit override for testing rune combinations. Use -1 to restore normal mana.
  private static readonly int PreviewSpellTestMana = -1;
  private const bool ClearInvalidSpellDraftOnCast = true;
  private const string PrefsLearnedSpellRecipesKey = "ViewportLayoutEditor.LearnedSpellRecipes";
  // Owner 2026-12-11: false = "DOS Spell" (every valid spell is cast),
  // true = "Hard Spell" (only spells learned from a scroll are cast).
  private const string PrefsHardSpellModeKey = "ViewportLayoutEditor.HardSpellMode";
  // Owner 2026-12-11: "Test Spell" (cyan) casts every valid spell, whatever the
  // champion's skill: no learned check and no DOS success check.
  private const string PrefsTestSpellModeKey = "ViewportLayoutEditor.TestSpellMode";
  private string previewReadingScrollText;
  private const string PrefsSpellcasterNameKey = "ViewportLayoutEditor.SpellcasterName";
  private string previewSpellcasterName;
  private readonly Dictionary<string, List<int>> previewSpellDrafts =
      new Dictionary<string, List<int>>(System.StringComparer.OrdinalIgnoreCase);
  private int partyLeaderIndex = -1;
  // DOS message area (TEXT.C): one bottom row, zone top 172, line height 7,
  // last row cell top 193, glyph ink starts at Y=194, X=0. A row expires
  // 70 game ticks after printing (G0360 = GameTime + 70).
  private const int DosMessageAreaLastRowTop = 193;
  private const int DosMessageAreaRowHeight = 7;
  private const int DosMessageAreaCapacity = 4;
  private const int DosMessageAreaRowExpiryTicks = 70;
  private const int DosMessageAreaSleepingRowExpiryTicks = 700;
  private const double DosMessageAreaSecondsPerTick = 0.255; // same as DosMonsterBehaviourData.secondsPerTick
  private readonly List<(string text, Color32 ink, Color32 background, double expiresAt)> dosMessageAreaLines =
      new List<(string, Color32, Color32, double)>(DosMessageAreaCapacity);
  // Legacy Stage 6P calibration constants. V17 production rendering no longer
  // uses the old 32px crop from the 141x49 FrontF3 composite.
  private const int Viewport17D3SideLockedSourceX = 64;
  private const bool Viewport17D3LeftLockedMirror = false;
  // D3 RIGHT is derived as the symmetric generic candidate: same 32px source
  // window mirrored into destination X=192..223. It remains a candidate until
  // visually verified against an original-game D3 RIGHT case.
  private const bool Viewport17D3RightCandidateMirror = true;
  // Native DOS LeftF3 destination X. The dest-X gutter to the left of this
  // (X=0 .. NativeD3LeftF3DestX-1) is the visible FrontF3 sliver when an
  // open left corridor meets a full D3 L+C+R plane behind a nearer center.
  // Original-game comparison shows that this gutter uses a 14px FrontF3 crop
  // starting at X=-7, so only source columns 7..13 remain visible at X=0..6.
  private const int NativeD3LeftF3DestX = 7;
  private const int NativeD3LeftFrontGutterWidth = NativeD3LeftF3DestX * 2;
  private const int NativeD3LeftFrontGutterX = -NativeD3LeftF3DestX;
  // Verified 9,4-East-class right-edge gutter. RightF3 ends at X=216 and
  // original DM exposes the first few pixels of the full 141px FrontF3
  // source beyond it. Drawing the full source at X=216 (Mirror OFF) lets
  // viewport clipping keep only X=216..223.
  private const int NativeD3RightFrontGutterX = 216;
  private const int NativeD3RightFrontGutterWidth = 141;

  // Verified 10,5-West-class D3 right-front placement. The matching manual
  // ViewEdit recipe uses the full authored FrontF3 source at X=185, Y=58,
  // Mirror OFF. Keep the full 141px width; viewport clipping preserves only
  // the visible part at the far-right edge exactly as in the verified view.
  private const int NativeD3RightOpenSlitFrontX = 185;
  private const int NativeD3RightOpenSlitFrontWidth = 141;
  // RightD3 horizontal calibrations for two geometry-only sliver classes.
  // 7,11-South: the D3 center terminates while the right lane stays open.
  // 9,9-East: center/right stay open through D3 and the outer-right D3 wall
  // remains visible behind the nearer RightF0.
  private const int NativeD3RightF0SliverX = 178;
  private const int NativeD3RightOuterCorridorSliverX = 180;
  private string pieceSearchText = string.Empty;
  private bool openSearchPiecesPopup;
  private bool focusSearchPieces;
  private GUIStyle searchPiecesLabelStyle;
  private GUIStyle pieceFamilyHeaderStyle;
  private int snap = 1;
  private bool fitWidthToContent;
  private float fittedContentRight;


  private const string ViewEditFocusAfterCompileKey = "DM.ViewEdit.FocusAfterCompile";

  [System.NonSerialized]
  private bool hookedViewEditGlobalNavigation;

  private static int s_viewEditGlobalNavOwners;
  private static bool s_viewEditGlobalNavCallbackAdded;
  private static bool s_viewEditGlobalNavDispatch;
  // End/PageDown are dispatched before the focused Unity control sees the
  // key. While that turn is in progress, never repaint GameView explicitly:
  // Unity can transfer EditorWindow focus during GameView.Repaint().
  private static bool s_viewEditDirectTurnDispatch;
  private static KeyCode s_lastPreprocessedTurnKey = KeyCode.None;
  private static double s_lastPreprocessedTurnTime = -1.0;
  private static readonly EditorApplication.CallbackFunction
      ViewEditGlobalNavHandler = HandleViewEditGlobalNavigationEvent;
  private static System.Delegate s_viewEditBeforeEventProcessedHandler;
  private static readonly UnityEngine.UIElements.EventCallback<
      UnityEngine.UIElements.PointerDownEvent>
      GameViewPointerDownHandler = HandleGameViewPointerDown;
  private static readonly UnityEngine.UIElements.EventCallback<
      UnityEngine.UIElements.PointerUpEvent>
      GameViewPointerUpHandler = HandleGameViewPointerUp;
  private static EditorWindow s_hookedGameView;
  private static bool s_gameViewPointerCallbackAdded;
  private int hoveredSpellRuneButton = -1;
  private static Vector2 s_nativePointerCorrection; // click position minus polled position
  private static bool s_gameViewPointerUpdateAdded;
  private static double s_lastGameViewClickTime;

  private Texture2D right2SSourceTexture;
  [System.NonSerialized]
  private Texture2D cachedRight2SReadableCopy;

  // Single source of truth for selection.
  private int selectedPieceIndex;
  private bool selectionChangedThisFrame;

  private RawImage cachedViewportImage;

  private Texture2D editModePreviewTexture;
  private Texture savedViewportTexture;
  private bool viewportTextureStolen;

  // Edit Mode map-pose preview (Hall of Champions).
  // previewFacing is the single source of truth for viewport compose, minimap
  // arrow, and Console — keep all three on this field only.
  // RestoreSessionPrefs restores last EditorPrefs pose, or map start.
  private int previewX;
  private int previewY;
  private DungeonFacing previewFacing = DungeonFacing.South;
  private bool championSheetVisible;
  private bool showChampionSlotNumbers = false;
  private string championSheetName;
  private bool championEyeMoved;
  private bool championHeldItemOverEye;
  private bool championEyeMiddle;
  private bool championEyePressed;
  private bool championEyeStatsVisible;
  private const int ChampionMouthX = 56;
  private const int ChampionMouthY = 46;
  private const int ChampionMouthSize = 16;
  private bool championMouthPressed;
  // Eating animation is independent of the mouse-button state.
  private double championEatAnimationStarted = -1;
  // Match the chewing cycle to the audio clip selected for this meal.
  // Owner 2026-12-23: every eaten or drunk item shows the whole chew. 0.83 s is
  // the length of Eating.wav; a longer sound keeps the longer animation.
  private const double ChampionMinimumChewSeconds = 0.83;
  private double championEatAnimationDurationSeconds = 0.48;
  private readonly Texture2D[] championEatFrames = new Texture2D[3];

  // Temporary FOOD depletion visual test: each champion starts at 100.
  // The per-champion value persists while the editor preview session is open.
  // Restore CSBwin starting nutrition when the test is complete.
  // Live champion values (rule 18). The names below forward to it.
  private readonly ChampionLiveState championState = new ChampionLiveState();
  private Dictionary<string, int> previewChampionMana => championState.Mana;
  private Dictionary<string, int> previewChampionStamina => championState.Stamina;
  // Current health per champion (owner 2026-12-10, for HEAL). Missing = full
  // (hero.Resources.Health is the maximum). Editor session only, like mana.
  private Dictionary<string, int> previewChampionHealth => championState.Health;
  private HashSet<string> previewPoisonedChampions => championState.Poisoned;
  // Remaining charges per physical item instance ID (owner 2026-12-10).
  private readonly Dictionary<string, int> previewItemCharges =
      new Dictionary<string, int>(System.StringComparer.Ordinal);
  // Starting charges by item key. dmweb item table: Wand (Tiggy's and the
  // Level 2 wand) Charges=15; Stormring Charges=4.
  private static readonly Dictionary<string, int> PreviewItemInitialCharges =
      new Dictionary<string, int> { { "WAND", 15 },
        { "STORMRING", 4 }, { "STORMRINGFULL", 4 }, { "STORMRINGEMPTY", 0 },
        // dmweb DM item table: the Level 12 Flamitt has Charges=7.
        { "FLAMITT", 7 }, { "FLAMITTFULL", 7 }, { "FLAMITTEMPTY", 0 },
        // Item data file: Bolt Blade ("Storm") Charges=14, Fury ("Ra Blade") 8.
        { "STORM", 14 }, { "BOLTBLADE", 14 }, { "BOLTBLADEFULL", 14 }, { "BOLTBLADEEMPTY", 0 },
        { "RABLADE", 8 }, { "FURY", 8 }, { "FURYFULL", 8 }, { "FURYEMPTY", 0 },
        // Item data file: Teowand Charges=15.
        { "TEOWAND", 15 },
        // Item data file: the two Yew Staffs have 10 and 12; 10 used.
        { "YEWSTAFF", 10 } };
  private Dictionary<string, int> previewWorldItemWeights;
  // Throw experience data per item key: weapon?, weapon class, kinetic energy.
  private Dictionary<string, (bool isWeapon, int itemClass, int kineticEnergy)> previewItemThrowInfo;
  private Dictionary<string, int> previewChampionFood => championState.Food;
  // Nutrition foundation: WATER is independent from FOOD, just as in CSBwin.
  // Do not decrement either bar until a real gameplay tick and mutable
  // champion stamina state are available for TenSecondUpdate parity.
  private Dictionary<string, int> previewChampionWater => championState.Water;
  private const int ChampionMaximumFood = 2048;
  private const int ChampionWaterStart = 1500;
  private const int ChampionMaximumWater = 2048;
  private const int ContainerWaterPerDrink = 800;
  private const double WaterDrinkCooldownSeconds = 1.0;
  private const string WaterDrinkSoundPath = "Assets/Audio/Swallow.wav";
  private double nextWaterDrinkTime;
  private const int ChampionFoodVisualTestStart = 100;
  private const int ChampionMinimumFood = -1023;
  private AudioClip cachedEatingSourceClip;
  private AudioClip cachedEatingPreviewClip;
  private float cachedEatingPreviewVolume = -1f;

  [System.NonSerialized]
  private DungeonAudioSettings cachedDungeonAudioSettings;
  [System.NonSerialized]
  private AudioClip cachedChampionExitClip;
  private AudioClip cachedChampionResurrectClip;
  private const string VolumePreviewAssetPath = "Assets/Editor/_VolumePreview.wav";
  private static (AudioClip source, string sourceName, int samples, int channels, int frequency,
      float volume, AudioClip imported) volumePreviewCache;
  private static AudioClip cachedLibraryPreviewClip;
  private static float cachedLibraryPreviewVolume = -1f;
  private AudioClip cachedChampionExitPreviewClip;
  private float cachedChampionExitPreviewVolume = -1f;
  private AudioClip cachedChampionResurrectPreviewClip;
  private float cachedChampionResurrectPreviewVolume = -1f;
  private AudioClip cachedSwitchPreviewClip;
  private float cachedSwitchPreviewVolume = -1f;
  private AudioClip cachedThrowPreviewClip;
  private float cachedThrowPreviewVolume = -1f;
  private AudioClip cachedWeaponThudPreviewClip;
  private float cachedWeaponThudPreviewVolume = -1f;
  private AudioClip cachedOtherThudPreviewClip;
  private float cachedOtherThudPreviewVolume = -1f;
  // Recruitment order for Champion Hall mirrors. The party can contain up to
  // four Champions. Slot positions are added/calibrated explicitly.
  [SerializeField] private List<string> recruitedChampionNames = new List<string>(4);
  private int previewDungeonLevel = PreviewDungeonLevel;
  private string previewLevelJumpText = string.Empty;
  private DungeonMap previewMiniMap;
  private readonly HashSet<Vector2Int> previewDoorTiles =
      new HashSet<Vector2Int>();
  private string previewMiniMapLoadError;
  private Vector2 previewMiniMapScroll;
  private bool previewMiniMapMuted;

  private const string InscriptionPositionsPath =
      "Assets/Editor/DungeonInscriptions.json";

  // Inscription source ownership is the original DAT TextString wall tile.
  // User-verified adjacent corridor coordinates remain the public ViewEdit label.
  private WallInscriptionEntry[] previewWallInscriptions = new WallInscriptionEntry[0];
  private const string InscriptionFontPath = "Assets/Art/Interface/Font/Inscription_Font_288x8.png";
  private const string DosInscriptionFrontPath = "Assets/Art/Interface/Wall_Inscription_Front_90x56.png";
  private const string DosInscriptionSidePath = "Assets/Art/Interface/Wall_Inscription_Side_10x42.png";
  // Graphic 558's inclusive bottom rows for one, two, and three F2 front lines.
  private static readonly int[] DosFrontInscriptionF2BottomRows = { 46, 53, 63 };
  private static readonly int[] DosFrontInscriptionF3BottomRows = { 43, 49, 56 };
  private const int DosInscriptionS2Height = 12;

  // Original map items are loaded from the same authoritative JSON used by Dungeon Features.
  // Their Pxxxxx IDs are retained across pickup, movement, and level changes.
  private static DungeonOriginalItemLoader.Record[] cachedSourceFloorRecords;
  private static FloorItemPlacement[] cachedOriginalFloorItems;
  private static FloorItemPlacement[] HallOfChampionsFloorItems
  {
    get
    {
      DungeonOriginalItemLoader.Record[] source = DungeonOriginalItemLoader.Load();
      if (cachedOriginalFloorItems != null && ReferenceEquals(source, cachedSourceFloorRecords))
        return cachedOriginalFloorItems;
      var result = new List<FloorItemPlacement>();
      foreach (DungeonOriginalItemLoader.Record record in source)
      {
        string name = DungeonOriginalItemLoader.DecodeFloorItemName(
            record.recordType, record.thing.Type);
        if (string.IsNullOrEmpty(name))
        {
          Debug.LogError("ORIGINAL FLOOR ITEM: Unknown " + record.recordType
              + " Type " + record.thing.Type + " at record " + record.id);
          continue;
        }
        if (record.direction != "N" && record.direction != "E"
            && record.direction != "S" && record.direction != "W")
        {
          Debug.LogError("ORIGINAL FLOOR ITEM: Invalid corner for " + record.id
              + ": " + record.direction);
          continue;
        }
        result.Add(new FloorItemPlacement
        {
          level = record.level, type = name, x = record.localX,
          y = record.localY, cell = record.direction, instanceId = record.id,
          inWallRecess = record.tileClass == "Wall"
        });
      }
      cachedSourceFloorRecords = source;
      cachedOriginalFloorItems = result.ToArray();
      return cachedOriginalFloorItems;
    }
  }

  private static readonly Regex DoorTileRegex =
      new Regex(
          @"\{\s*""x""\s*:\s*(?<x>-?\d+)\s*,\s*""y""\s*:\s*(?<y>-?\d+)\s*,[^{}]*?""type""\s*:\s*""Door""",
          RegexOptions.Compiled);

  private ChampionMirrorPlacement[] previewChampionMirrors =
      new ChampionMirrorPlacement[0];
  private WallOrnamentPlacement[] previewWallOrnaments =
      new WallOrnamentPlacement[0];
  private readonly HashSet<int> previewPuddleFloors = new HashSet<int>();
  private readonly HashSet<int> previewMossFloors = new HashSet<int>();
  private readonly HashSet<int> previewPressurePadFloors = new HashSet<int>();

  // Temporary per-pose ViewEdit feature visibility overrides. These are never
  // written to map/JSON data. Leaving the current pose clears the set so every
  // feature returns to the renderer's code-assigned default state.
  private readonly HashSet<string> previewDisabledFeatureKeys =
      new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);
  // Altar inscription starts unchecked; its Set checkbox may enable it temporarily.
  private bool altarInscriptionSet = true;
  // Temporary per-pose manual renderer selection for stairs reference images.
  // The ordinary Enabled checkbox remains the feature visibility control;
  // this separate set answers only whether ViewEdit should force the exact
  // stairs wall reference asset for that visible stairs row.
  private readonly HashSet<string> previewForcedStairsDownImageKeys =
      new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);
  // Temporary per-pose ViewEdit overrides for non-wall feature render placement.
  // Keys are the same stable feature keys used by Enabled. They are cleared
  // whenever the pose changes, so these are calibration/inspection controls only.
  private readonly Dictionary<string, Vector2Int> previewFeaturePositionOverrides =
      new Dictionary<string, Vector2Int>(System.StringComparer.OrdinalIgnoreCase);
  private readonly Dictionary<string, bool> previewFeatureMirrorOverrides =
      new Dictionary<string, bool>(System.StringComparer.OrdinalIgnoreCase);

  private const string AppliedOrnamentReferencesBeginMarker =
      "// BEGIN APPLIED ORNAMENT REFERENCES";
  private const string AppliedOrnamentReferencesEndMarker =
      "// END APPLIED ORNAMENT REFERENCES";

  // Redundant local backup. Apply writes both the source block above and
  // EditorPrefs. If an older ViewportLayoutEditor.cs is copied back over the
  // current file, these values can restore newer accepted references instead
  // of silently losing calibration work.
  private const string AppliedOrnamentReferencePrefsPrefix =
      "DM.ViewportLayoutEditor.AppliedOrnamentReference.";

  private static string GetAppliedOrnamentReferencePrefsKey(
      string projectionKey,
      string suffix)
  {
    return AppliedOrnamentReferencePrefsPrefix
        + (projectionKey ?? string.Empty)
        + "." + suffix;
  }

  private static void SaveBackedUpOrnamentReference(
      string projectionKey,
      AcceptedOrnamentReference value)
  {
    EditorPrefs.SetInt(
        GetAppliedOrnamentReferencePrefsKey(projectionKey, "X"), value.x);
    EditorPrefs.SetInt(
        GetAppliedOrnamentReferencePrefsKey(projectionKey, "Y"), value.y);
    EditorPrefs.SetBool(
        GetAppliedOrnamentReferencePrefsKey(projectionKey, "Mirror"),
        value.mirror);

    // EditorPrefs has no Int64 API. Store the revision as an invariant string.
    EditorPrefs.SetString(
        GetAppliedOrnamentReferencePrefsKey(projectionKey, "Revision"),
        value.revision.ToString(
            System.Globalization.CultureInfo.InvariantCulture));
  }

  // BEGIN APPLIED ORNAMENT REFERENCES
  // REF Inscription:1548:F1|80|118|false|639321047107952780
  // REF Inscription:85:F1|76|118|false|639294110666408029
  // END APPLIED ORNAMENT REFERENCES

  private static readonly Dictionary<string, AcceptedOrnamentReference>
      cachedAcceptedOrnamentReferences =
          new Dictionary<string, AcceptedOrnamentReference>(
              System.StringComparer.OrdinalIgnoreCase);
  private static bool acceptedOrnamentReferencesLoaded;

  private string GetThisEditorSourceAssetPath()
  {
    MonoScript script = MonoScript.FromScriptableObject(this);
    if (script == null)
      return null;
    return AssetDatabase.GetAssetPath(script);
  }

  private bool WriteAcceptedOrnamentReferencesBlock(
      string assetPath,
      bool importAsset)
  {
    if (string.IsNullOrEmpty(assetPath) || !File.Exists(assetPath))
      return false;

    string source = File.ReadAllText(assetPath);
    string beginLine = "  " + AppliedOrnamentReferencesBeginMarker;
    string endLine = "  " + AppliedOrnamentReferencesEndMarker;
    int begin = source.IndexOf(
        beginLine,
        System.StringComparison.Ordinal);
    if (begin < 0)
      return false;

    int end = source.IndexOf(
        endLine,
        begin + beginLine.Length,
        System.StringComparison.Ordinal);
    if (end <= begin)
      return false;

    List<string> keys =
        new List<string>(cachedAcceptedOrnamentReferences.Keys);
    keys.Sort(System.StringComparer.OrdinalIgnoreCase);

    System.Text.StringBuilder block = new System.Text.StringBuilder();
    block.Append(beginLine);
    block.Append('\n');
    for (int i = 0; i < keys.Count; i++)
    {
      string key = keys[i];
      AcceptedOrnamentReference value =
          cachedAcceptedOrnamentReferences[key];
      block.Append("  // REF ");
      block.Append(key);
      block.Append('|');
      block.Append(value.x);
      block.Append('|');
      block.Append(value.y);
      block.Append('|');
      block.Append(value.mirror ? "true" : "false");
      if (value.revision > 0)
      {
        block.Append('|');
        block.Append(value.revision);
      }
      block.Append('\n');
    }
    block.Append(endLine);

    int replaceEnd = end + endLine.Length;
    string updated = source.Substring(0, begin)
        + block.ToString()
        + source.Substring(replaceEnd);

    if (string.Equals(source, updated, System.StringComparison.Ordinal))
      return true;

    File.WriteAllText(assetPath, updated);
    if (importAsset)
      AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
    return true;
  }

  private void EnsureAcceptedOrnamentReferencesLoaded()
  {
    if (acceptedOrnamentReferencesLoaded)
      return;

    acceptedOrnamentReferencesLoaded = true;
    cachedAcceptedOrnamentReferences.Clear();

    string assetPath = GetThisEditorSourceAssetPath();
    if (string.IsNullOrEmpty(assetPath) || !File.Exists(assetPath))
      return;

    string source = File.ReadAllText(assetPath);
    string beginLine = "  " + AppliedOrnamentReferencesBeginMarker;
    string endLine = "  " + AppliedOrnamentReferencesEndMarker;
    int begin = source.IndexOf(
        beginLine,
        System.StringComparison.Ordinal);

    if (begin >= 0)
    {
      int end = source.IndexOf(
          endLine,
          begin + beginLine.Length,
          System.StringComparison.Ordinal);
      if (end > begin)
      {
        int contentStart = begin + beginLine.Length;
        string block = source.Substring(contentStart, end - contentStart);
        string[] lines = block.Split(new[] { '\r', '\n' },
            System.StringSplitOptions.RemoveEmptyEntries);

        for (int i = 0; i < lines.Length; i++)
        {
          string line = lines[i].Trim();
          if (!line.StartsWith("// REF ", System.StringComparison.Ordinal))
            continue;

          string payload = line.Substring(7);
          string[] parts = payload.Split('|');
          if (parts.Length != 4 && parts.Length != 5)
            continue;

          if (!int.TryParse(parts[1], out int x)
              || !int.TryParse(parts[2], out int y)
              || !bool.TryParse(parts[3], out bool mirror))
          {
            continue;
          }

          long revision = 0L;
          if (parts.Length == 5)
          {
            long.TryParse(
                parts[4],
                System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture,
                out revision);
          }

          if (!IsNonOrnamentReferenceKey(parts[0])) continue;
          cachedAcceptedOrnamentReferences[parts[0]] =
              new AcceptedOrnamentReference(x, y, mirror, revision);
        }
      }
    }


  }


  private void ApplyAcceptedOrnamentReference(
      string projectionKey,
      ref int x,
      ref int y,
      ref bool mirror)
  {
    if (!IsNonOrnamentReferenceKey(projectionKey))
      return;

    EnsureAcceptedOrnamentReferencesLoaded();
    if (cachedAcceptedOrnamentReferences.TryGetValue(
            projectionKey, out AcceptedOrnamentReference accepted))
    {
      x = accepted.x;
      y = accepted.y;
      mirror = accepted.mirror;
    }
  }

  private bool SaveAcceptedOrnamentReference(
      string projectionKey,
      int x,
      int y,
      bool mirror)
  {
    if (string.IsNullOrEmpty(projectionKey))
      return false;
    if (!IsNonOrnamentReferenceKey(projectionKey))
      return false;

    string assetPath = GetThisEditorSourceAssetPath();
    if (string.IsNullOrEmpty(assetPath) || !File.Exists(assetPath))
    {
      Debug.LogError(
          "ViewEdit Apply: could not locate ViewportLayoutEditor.cs; "
          + "reference was not saved.");
      return false;
    }

    EnsureAcceptedOrnamentReferencesLoaded();

    long revision = System.DateTime.UtcNow.Ticks;
    AcceptedOrnamentReference accepted =
        new AcceptedOrnamentReference(x, y, mirror, revision);

    // Backup first. Even if a later source replacement/undo rolls the .cs file
    // backwards, the newer accepted reference remains recoverable.
    SaveBackedUpOrnamentReference(projectionKey, accepted);
    cachedAcceptedOrnamentReferences[projectionKey] = accepted;

    if (!WriteAcceptedOrnamentReferencesBlock(assetPath, true))
    {
      Debug.LogError(
          "ViewEdit Apply: applied-reference marker block is missing; "
          + "the value is backed up locally but could not be written to source.");
      return false;
    }

    Debug.Log(
        "ViewEdit Apply: saved generic ornament reference "
        + projectionKey + " = X " + x + ", Y " + y
        + ", Mirror " + mirror + " into " + assetPath
        + " and backup storage.");
    return true;
  }


  // Separate ViewEdit test. Builds F2/F3 from the 96x56 extract at the
  // engine slot sizes instead of the measured 63x37 and 42x24 slots.
  private int previewDungeonLightStage = 1;
  private Texture2D cachedCharacterSheetTexture;
  private Texture2D cachedChampionsBackgroundTexture;
  private Texture2D cachedChampionInventoryTexture;
  private Texture2D cachedResurrectReincarnateTexture;
  private Texture2D cachedChampionEyeMovedTexture;
  private Texture2D cachedChampionEyeMiddleTexture;
  private Texture2D cachedChampionFoodLabelTexture;
  private Texture2D cachedChampionWaterLabelTexture;
  [System.NonSerialized]
  private readonly Dictionary<string, Texture2D> cachedReadableChampionPortraits =
      new Dictionary<string, Texture2D>(System.StringComparer.OrdinalIgnoreCase);
  private readonly Dictionary<string, Texture2D> cachedChampionInventoryItemTextures =
      new Dictionary<string, Texture2D>(System.StringComparer.OrdinalIgnoreCase);
  private readonly HashSet<string> missingChampionInventoryItemTextureKeys =
      new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);

  // New normal-wall pipeline foundation:
  // pose-store data may still exist, but normal-wall placement is restored from
  // one clean baseline before the relative-geometry resolver runs.
  private readonly Dictionary<string, NormalWallBaseline> normalWallBaselineByName =
      new Dictionary<string, NormalWallBaseline>();

  // Per-pose, transient normal-wall result. Never written to the layout asset
  // or pose store. This is the render-time assembly produced from map geometry.
  private readonly Dictionary<ViewportPiece, ResolvedNormalWallState>
      resolvedNormalWallByPiece =
          new Dictionary<ViewportPiece, ResolvedNormalWallState>();

  // ViewEdit-only normal-wall Mirror overrides. These exist only while the
  // current preview pose is stationary. They are never written to the layout
  // asset or pose store and are cleared on every pose/facing change.
  private readonly Dictionary<ViewportPiece, bool> previewMirrorOverrideByPiece =
      new Dictionary<ViewportPiece, bool>();

  // ViewEdit-only FrontF1 width overrides. Like the Mirror test, these exist
  // only while the current X/Y/Facing is unchanged and are never persisted.
  private readonly Dictionary<ViewportPiece, int> previewFrontF1WidthOverrideByPiece =
      new Dictionary<ViewportPiece, int>();

  // ViewEdit-only FrontF3 width override. FrontF3 is normally rendered by the
  // V17 D3 lane compositor, so this is deliberately a temporary inspection
  // control: touching Width draws exactly that many pixels from the full
  // FrontF3 source at the live FrontF3 destination for the stationary pose.
  private readonly Dictionary<ViewportPiece, int> previewFrontF3WidthOverrideByPiece =
      new Dictionary<ViewportPiece, int>();

  // ViewEdit-only normal-wall X/Y overrides. Like the temporary Mirror test,
  // these affect only the stationary preview pose and are discarded whenever
  // X/Y/Facing changes. They are never written to the layout asset/pose store.
  private readonly Dictionary<ViewportPiece, Vector2Int> previewPositionOverrideByPiece =
      new Dictionary<ViewportPiece, Vector2Int>();
  // Snapshot of the automatic/code Ref X/Y shown when the user first edits
  // a piece at the current pose. Manual X/Y changes must never move Ref X/Y.
  // Values are display/top-origin coordinates and are cleared on pose change.
  private readonly Dictionary<ViewportPiece, Vector2Int> previewPositionReferenceByPiece =
      new Dictionary<ViewportPiece, Vector2Int>();

  // ViewEdit-only Enabled override for exception pieces. This lets the user hide
  // an automatically active exception without fighting the exception rule.
  private readonly Dictionary<ViewportPiece, bool> previewEnabledOverrideByPiece =
      new Dictionary<ViewportPiece, bool>();
  private readonly Dictionary<ViewportPiece, DungeonGraphicType>
      previewGraphicOverrideByPiece =
          new Dictionary<ViewportPiece, DungeonGraphicType>();
  private bool previewMirrorChangedThisFrame;
  private bool previewFrontF1WidthChangedThisFrame;
  private bool previewFrontF3WidthChangedThisFrame;
  private bool previewPositionChangedThisFrame;
  private bool previewEnabledChangedThisFrame;
  private bool previewGraphicChangedThisFrame;

  // Temporary 320×200 presentation (restored on close / Play Mode).
  private bool presentationOverrideActive;
  private bool canvasScalerStateSaved;
  private CanvasScaler.ScaleMode savedScalerMode;
  private float savedScalerScaleFactor;
  private Vector2 savedScalerReferenceResolution;
  private float savedScalerMatchWidthOrHeight;
  private bool viewportRectSaved;
  private RectTransformSnapshot savedViewportRect;
  private bool gameplayRootRectSaved;
  private RectTransformSnapshot savedGameplayRootRect;
  private RectTransform cachedGameplayRoot;

  private Image cachedMovementArrows;
  private bool movementArrowsStateSaved;
  private bool savedMovementArrowsActive;
  private Transform savedMovementArrowsParent;
  private int savedMovementArrowsSiblingIndex;
  private RectTransformSnapshot savedMovementArrowsRect;
  private bool savedMovementArrowsPreserveAspect;
  private FilterMode savedMovementArrowsFilterMode;
  private bool movementArrowsFilterSaved;
  private Texture savedMovementArrowsFilterTexture;

  private static Object[] audioSettingsPreviousSelection;
  private static bool reopenViewEditAfterAudioSettings;

  [MenuItem("Tools/Audio Settings", false, 101)]
  public static void OpenDungeonAudioSettings()
  {
    const string audioSettingsPath = "Assets/Audio/AudioSettings/AudioSettings.asset";
    Object settings = AssetDatabase.LoadMainAssetAtPath(audioSettingsPath);
    if (settings == null)
    {
      Debug.LogError("DUNGEON AUDIO SETTINGS: Required asset not found at "
          + audioSettingsPath + ". No fallback asset will be selected.");
      return;
    }

    if (Selection.activeObject == settings)
    {
      Selection.objects = audioSettingsPreviousSelection ?? System.Array.Empty<Object>();
      audioSettingsPreviousSelection = null;
      bool reopen = reopenViewEditAfterAudioSettings;
      reopenViewEditAfterAudioSettings = false;
      if (reopen) Open();
      return;
    }

    audioSettingsPreviousSelection = Selection.objects;
    // ViewEdit floats over the Inspector and can cover its sliders.
    ViewportLayoutEditor viewEdit = FindOpenViewEditWindow();
    reopenViewEditAfterAudioSettings = viewEdit != null;
    if (viewEdit != null)
      viewEdit.Close();

    Selection.activeObject = settings;
    EditorGUIUtility.PingObject(settings);
    FindInspectorWindow()?.Focus();
    // Select the existing asset: its sliders appear in Unity's Inspector.
  }

  [MenuItem("Tools/ViewEdit &v", false, 125)]
  public static void Open()
  {
    EditorWindow inspector = FindInspectorWindow();
    OpenCoveringInspector(inspector != null ? inspector.position : default);
  }

  /// <summary>
  /// Open ViewEdit over the Inspector, only as wide as the widest row.
  /// GetWindow restores the last saved rect, which is the full 1920x1080
  /// display, so the content width is applied again after Unity shows it.
  /// </summary>
  private static void OpenCoveringInspector(Rect inspectorRect)
  {
    if (inspectorRect.width < 1f || inspectorRect.height < 1f)
    {
      EditorWindow inspector = FindInspectorWindow();
      if (inspector != null)
        inspectorRect = inspector.position;
    }

    if (inspectorRect.width < 1f || inspectorRect.height < 1f)
      inspectorRect = new Rect(80f, 80f, 420f, 640f);

    ViewportLayoutEditor window =
        GetWindow<ViewportLayoutEditor>("ViewEdit");
    window.fitWidthToContent = true;
    window.fittedContentRight = 0f;
    Rect contentRect = ContentRectOverInspector(window, inspectorRect);
    CoverInspector(window, contentRect);

    Rect capturedInspector = inspectorRect;
    EditorApplication.delayCall += () =>
    {
      if (window == null)
        return;

      Rect again = ContentRectOverInspector(window, capturedInspector);
      CoverInspector(window, again);
      EditorApplication.delayCall += () =>
      {
        if (window == null)
          return;

        CoverInspector(window, ContentRectOverInspector(window, capturedInspector));
      };
    };
  }

  /// <summary>
  /// Return the real desktop-monitor height used by a floating Unity editor
  /// window. Screen.currentResolution is intentionally not used here: inside
  /// the editor it can describe the Game display / a scaled resolution and can
  /// therefore leave ViewEdit short of the physical monitor bottom.
  /// </summary>
  private static float GetViewEditMonitorHeight()
  {
#if UNITY_EDITOR_WIN
    // Unity editor windows use desktop screen coordinates on Windows. Query the
    // monitor containing the centre of ViewEdit and use the monitor rectangle,
    // not the work area, so Y=0 + height reaches the true bottom of the screen.
    ViewportLayoutEditor existing = FindOpenViewEditWindow();

    Rect r = existing != null ? existing.position : new Rect(0f, 0f, 1f, 1f);
    POINT pt = new POINT
    {
      x = Mathf.RoundToInt(r.x + Mathf.Max(1f, r.width) * 0.5f),
      y = Mathf.RoundToInt(r.y + Mathf.Max(1f, r.height) * 0.5f)
    };

    System.IntPtr monitor = MonitorFromPoint(pt, MONITOR_DEFAULTTONEAREST);
    if (monitor != System.IntPtr.Zero)
    {
      MONITORINFO info = new MONITORINFO();
      info.cbSize = Marshal.SizeOf(typeof(MONITORINFO));
      if (GetMonitorInfo(monitor, ref info))
      {
        int monitorHeight = info.rcMonitor.bottom - info.rcMonitor.top;
        if (monitorHeight > 0)
          return monitorHeight;
      }
    }

    int systemHeight = GetSystemMetrics(SM_CYSCREEN);
    if (systemHeight > 0)
      return systemHeight;
#endif

    if (Screen.currentResolution.height > 0)
      return Screen.currentResolution.height;

    ViewportLayoutEditor fallback = FindOpenViewEditWindow();
    if (fallback != null && fallback.position.height > 1f)
      return fallback.position.height;

    return 1080f;
  }

#if UNITY_EDITOR_WIN
  private const uint MONITOR_DEFAULTTONEAREST = 2;
  private const int SM_CYSCREEN = 1;

  [StructLayout(LayoutKind.Sequential)]
  private struct POINT
  {
    public int x;
    public int y;
  }

  [StructLayout(LayoutKind.Sequential)]
  private struct RECT
  {
    public int left;
    public int top;
    public int right;
    public int bottom;
  }

  [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
  private struct MONITORINFO
  {
    public int cbSize;
    public RECT rcMonitor;
    public RECT rcWork;
    public uint dwFlags;
  }

  [DllImport("user32.dll")]
  private static extern System.IntPtr MonitorFromPoint(
      POINT pt, uint dwFlags);

  [DllImport("user32.dll", CharSet = CharSet.Auto)]
  [return: MarshalAs(UnmanagedType.Bool)]
  private static extern bool GetMonitorInfo(
      System.IntPtr hMonitor, ref MONITORINFO lpmi);

  [DllImport("user32.dll")]
  private static extern int GetSystemMetrics(int nIndex);
#endif

  /// <summary>
  /// Width of the widest fixed ViewEdit row, including the minimap and the
  /// help-box padding around a piece card. Rows use fixed control widths, so
  /// this is the window width that shows every control without a horizontal
  /// scrollbar.
  /// </summary>
  private float MeasureViewEditContentWidth()
  {
    float enabledWidth =
        EditorStyles.label.CalcSize(new GUIContent("Set")).x + 18f;

    // FrontF1 row: Width popup + X stepper + Y stepper + Ref.
    const float StepperWidth = 12f + 36f + 36f + 36f;
    float frontF1Row =
        38f + 52f + 4f + StepperWidth + StepperWidth + 10f + 125f;

    // Second Snap toolbar: All Walls, algorithm toggle, L1–L6.
    float toolbarRow = 90f + 8f + 140f + 8f + 174f;

    float featureRow = 48f + 48f + 210f + enabledWidth;

    float mapWidth = 0f;
    if (previewMiniMap != null && !previewMiniMapMuted)
      mapWidth = 18f + previewMiniMap.Width * 14f;

    float content = Mathf.Max(
        frontF1Row,
        toolbarRow,
        featureRow,
        mapWidth);

    RectOffset helpPad = EditorStyles.helpBox.padding;
    RectOffset helpMargin = EditorStyles.helpBox.margin;
    // Help-box chrome, gaps between fixed-width controls, and the vertical
    // scrollbar that appears once the piece list is taller than the window.
    float chrome = helpPad.left + helpPad.right
        + helpMargin.left + helpMargin.right
        + 40f
        + 16f;
    return content + chrome - 50f;
  }

  private void NoteContentRight()
  {
    if (Event.current == null)
      return;

    NoteContentRight(GUILayoutUtility.GetLastRect());
  }

  /// <summary>
  /// Record the right edge of a fixed-width control. Expanded groups report
  /// the whole window, which is the empty area that should not set the width.
  /// </summary>
  private void NoteContentRight(Rect rect)
  {
    if (!fitWidthToContent
        || Event.current == null
        || Event.current.type != EventType.Repaint)
    {
      return;
    }

    if (rect.width < 1f || rect.xMax < 1f)
      return;

    if (rect.xMax >= position.width - 4f && rect.width > position.width * 0.85f)
      return;

    if (rect.xMax > fittedContentRight)
      fittedContentRight = rect.xMax;
  }

  private void FinishContentWidthFit()
  {
    if (!fitWidthToContent
        || Event.current == null
        || Event.current.type != EventType.Repaint
        || fittedContentRight < 100f)
    {
      return;
    }

    fitWidthToContent = false;
    float contentRight = fittedContentRight;
    EditorApplication.delayCall += () => ApplyFittedContentWidth(contentRight);
  }

  private void ApplyFittedContentWidth(float contentRight)
  {
    if (this == null)
      return;

    float pad = EditorStyles.helpBox.padding.right
        + EditorStyles.helpBox.margin.right
        + 8f;
    float width = Mathf.Ceil(contentRight + pad) - 50f;
    Rect current = position;
    if (width < 1f || Mathf.Abs(current.width - width) < 2f)
      return;

    if (maximized)
      maximized = false;

    if (minSize.x > width)
      minSize = new Vector2(width, Mathf.Min(minSize.y, current.height));

    position = new Rect(current.x, current.y, width, current.height);
  }

  /// <summary>
  /// A pane shared with other tabs must be pulled out before its rect is set,
  /// otherwise the position write resizes that whole dock.
  /// </summary>
  private static void UndockIfShared(EditorWindow window)
  {
    object parent = GetEditorWindowParent(window);
    if (parent == null)
      return;

    BindingFlags flags =
        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    FieldInfo panesField = parent.GetType().GetField("m_Panes", flags);
    System.Collections.IList panes = panesField != null
        ? panesField.GetValue(parent) as System.Collections.IList
        : null;
    if (panes == null || panes.Count <= 1)
      return;

    MethodInfo removeTab = parent.GetType().GetMethod(
        "RemoveTab",
        flags,
        null,
        new System.Type[] { typeof(EditorWindow), typeof(bool) },
        null);
    if (removeTab == null)
      return;

    removeTab.Invoke(parent, new object[] { window, true });
    window.Show();
  }

  private void OnEnable()
  {
    // Script recompilation can restore transient EditorWindow cursor fields.
    // Never start a new editor session carrying champion equipment.
    ResetChampionEquipmentCursorAfterReload();
    titleContent = new GUIContent("ViewEdit");
    wantsMouseMove = true;

    RestorePersistedAssets();
    ReloadLayoutFromDisk();
    RestoreSessionPrefs();
    // A script reload must never reopen a champion sheet automatically.
    // Keep the current dungeon position/facing and recruited party, but require
    // the player to click the D1 champion mirror to open the sheet again.
    ResetChampionSheetAfterScriptReload();
    // The two original floor-item test records must be restored after script
    // reload. EditorWindow state may survive compilation, including picked-up
    // IDs or hidden feature flags from an earlier test session.
    RestoreOriginalFloorTestItemsAfterReload();
    RestoreItemSession();
    RestoreDosRefSession();
    RestoreMonsterSession();
    ReviveDeadChampionsAfterReload();
    EditorApplication.delayCall += ReturnClubToWuuf; // after the assets are back
    EditorApplication.delayCall += ResurrectPartyOnce; // TEMPORARY
    LoadPressurePadF1AcceptedCalibration();
    LoadPressurePadF2AcceptedCalibration();
    LoadPressurePadF3AcceptedCalibration();
    LoadPressurePadS1AcceptedCalibration();
    showOnlyWallsNeededForCurrentPose = true;
    showWallsActivFilter = true;
    StripObsoleteFrontWallF1ABPieces();
    EnsureLeftS3AndRightS3Pieces();
    CaptureNormalWallBaselinesFromLayout();
    ApplyCurrentPoseVisibilityToLayout();
    EditorApplication.playModeStateChanged += HandlePlayModeStateChanged;
    EditorApplication.update += UpdateChampionEatAnimation;
    EditorApplication.update -= UpdateDoorOpeningPreview;
    EditorApplication.update += UpdateDoorOpeningPreview;
    EditorApplication.update -= UpdateDosMonsterBehaviourPreview;
    EditorApplication.update += UpdateDosMonsterBehaviourPreview;
    EditorApplication.update -= UpdateTeleportHazePreview;
    EditorApplication.update += UpdateTeleportHazePreview;
    lastDoorOpeningPreviewTime = GameTime;
    EditorApplication.update -= UpdateSuspendedThrowLandings;
    EditorApplication.update += UpdateSuspendedThrowLandings;
    RecordGroundRegistryFileStamp();
    // Force a fresh compose from the current pose's Enabled flags.
    DestroyEditModePreviewTextureOnly();
    RefreshEditModePreview();

    // Domain reload can invoke OnEnable before the editor hierarchy/assets are
    // fully restored. Re-run the CURRENT saved pose one editor tick later so
    // the wall renderer is always authoritative after code changes.
    EditorApplication.delayCall -= ReapplyCurrentPoseToWallRendererAfterReload;
    EditorApplication.delayCall += ReapplyCurrentPoseToWallRendererAfterReload;

    if (!hookedViewEditGlobalNavigation)
    {
      RegisterViewEditGlobalNavigation();
      hookedViewEditGlobalNavigation = true;
    }
  }

  private void OnDisable()
  {
    EditorApplication.update -= ExpireDosMessageAreaLines;
    ClearPartyFormationCursor();
    pendingFloorArtworkInspection = null;
    pendingFloorArtworkClose = false;
    CloseFloorArtworkInspection();
    CloseFeatureArtworkInspection();
    pendingFeatureArtworkSource = null;
    CancelDosDoorButtonPress(false);
    genericThrowsInFlight.Clear();
    // Return an in-flight champion item before Unity serializes this window.
    ResetChampionEquipmentCursorAfterReload();
    if (previewHeldTorchCursor != null)
      Cursor.SetCursor(null, Vector2.zero, CursorMode.Auto);
    HideHeldItemPointerOverlay();
    EditorApplication.delayCall -= ReapplyCurrentPoseToWallRendererAfterReload;

    if (hookedViewEditGlobalNavigation)
    {
      UnregisterViewEditGlobalNavigation();
      hookedViewEditGlobalNavigation = false;
    }
    StripObsoleteFrontWallF1ABPieces();
    SaveAssetGuid(PrefsLayoutGuidKey, layout);
    SaveAssetGuid(PrefsGraphicsGuidKey, graphics);
    SaveSessionPrefs();
    SaveItemSession();
    SaveDosRefSession();
    SaveMonsterSession(); // before the monster preview is reset

    EditorApplication.playModeStateChanged -= HandlePlayModeStateChanged;
    EditorApplication.update -= UpdateChampionEatAnimation;
    EditorApplication.update -= UpdateDosMonsterBehaviourPreview;
    StopMonsterPreviewSounds();
    ResetDosMonsterPreview();
    EditorApplication.update -= UpdateDoorOpeningPreview;
    ClearGeneratedDoorPanels();
    EditorApplication.update -= UpdateSuspendedThrowLandings;
    EditorApplication.update -= UpdateTeleportHazePreview;
    teleportHazeVisible = false;
    EditorApplication.update -= UpdateReincarnationCursor;
    EditorApplication.update -= UpdateChampionAutoHighlights;

    if (cachedNativeFrontF2ReadableCopy != null)
    {
      DestroyImmediate(cachedNativeFrontF2ReadableCopy);
      cachedNativeFrontF2ReadableCopy = null;
    }

    if (cachedNativeFrontF3ReadableCopy != null)
    {
      DestroyImmediate(cachedNativeFrontF3ReadableCopy);
      cachedNativeFrontF3ReadableCopy = null;
    }

    if (cachedRight2SReadableCopy != null)
    {
      DestroyImmediate(cachedRight2SReadableCopy);
      cachedRight2SReadableCopy = null;
    }


    RepaintGameViews();
  }

  private void HandlePlayModeStateChanged(PlayModeStateChange state)
  {
    cachedViewportImage = null;

    if (state == PlayModeStateChange.ExitingEditMode
        || state == PlayModeStateChange.EnteredPlayMode)
    {
      StopMonsterPreviewSounds();
      ResetDosMonsterPreview();
      // Hand the RawImage back to the scene RenderTexture before Play runs.
      HideHeldItemPointerOverlay();
      RestoreViewportTextureAndDestroyPreview();
    }

    if (state == PlayModeStateChange.EnteredPlayMode)
    {
      // In Play Mode, ViewEdit becomes a live "what is actually active" wall view.
      // Clear list filters and show only wall pieces whose runtime Enabled flag is on.
      showOnlyWallsNeededForCurrentPose = true;
      pieceSearchFamilyIndex = 0;
      pieceSearchText = string.Empty;

      // Request a one-shot scroll-to-bottom after the Play Mode UI has
      // completed a real repaint. Setting the scroll position only here is too
      // early because Unity has not calculated the final content height yet.
      scrollToBottomOnNextRepaint = true;
      editorScroll = new Vector2(0f, float.MaxValue);

      Repaint();
    }

    if (state == PlayModeStateChange.EnteredEditMode)
    {
      // Re-apply preview pose after Play mutated live layout Enabled flags.
      StripObsoleteFrontWallF1ABPieces();
      ApplyCurrentPoseVisibilityToLayout();
      RefreshEditModePreview();
    }

    if (state == PlayModeStateChange.ExitingPlayMode)
      RepaintGameViews();
  }

  private void RefreshViewEditIfDynamicGeometryChanged()
  {
    if (Application.isPlaying)
      return;

    bool stairsDownRightD1Active =
        IsStairsDownRightD1ForCurrentPose();

    if (dynamicGeometrySignatureInitialized
        && cachedStairsDownRightD1Active == stairsDownRightD1Active)
    {
      return;
    }

    dynamicGeometrySignatureInitialized = true;
    cachedStairsDownRightD1Active = stairsDownRightD1Active;

    // Rebuild the wall visibility/list and the 320x200 preview from the same
    // current renderer state. This is especially important after recompiles:
    // the pose did not change, so the normal pose-change refresh would never
    // run and ViewEdit could otherwise keep stale RightF0 geometry.
    ApplyCurrentPoseVisibilityToLayout();
    ResetEditModeViewportLogCache();
    DestroyEditModePreviewTextureOnly();
    RefreshEditModePreview();
    RepaintGameViews();
    Repaint();
  }

  private void OnInspectorUpdate()
  {
    RefreshGroundRegistryIfChanged();
    if (Application.isPlaying)
    {
      Repaint();
      return;
    }

    RefreshViewEditIfDynamicGeometryChanged();
    AdvancePreviewGameClock();

    // Dungeon Features shares level/X/Y/facing through EditorPrefs. Apply a
    // requested level first so the following pose sync runs against the correct
    // map instead of the map from the previous level.
    int requestedLevel = Mathf.Clamp(
        EditorPrefs.GetInt(PrefsPreviewLevelKey, previewDungeonLevel),
        0,
        PreviewLevelMapPaths.Length - 1);
    if (requestedLevel != previewDungeonLevel)
    {
      previewLevelJumpText = requestedLevel.ToString();
      TryJumpToPreviewLevelFromField();
    }

    // Dungeon Features uses the existing preview X/Y EditorPrefs as a small
    // editor-to-editor bridge. If another editor requests a different tile,
    // apply it through the normal ViewEdit pose path so all geometry, walls,
    // preview texture, and per-pose state are refreshed exactly as usual.
    int requestedX = EditorPrefs.GetInt(PrefsPreviewXKey, previewX);
    int requestedY = EditorPrefs.GetInt(PrefsPreviewYKey, previewY);
    DungeonFacing requestedFacing = (DungeonFacing)EditorPrefs.GetInt(
        PrefsPreviewFacingKey,
        (int)previewFacing);

    if (requestedX != previewX
        || requestedY != previewY
        || requestedFacing != previewFacing)
    {
      // Owner 2026-12-18: no teleport onto a door tile or a tile with a monster.
      if ((requestedX != previewX || requestedY != previewY)
          && previewMiniMap != null && previewMiniMap.IsInside(requestedX, requestedY)
          && (IsDoorSourceTile(requestedX, requestedY)
              || FindPreviewMonsterAt(requestedX, requestedY) != null))
      {
        PlayEditorPreviewClip(AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Audio/Buzzer01.wav"));
        SaveSessionPrefs();
        return;
      }
      SwitchPreviewPose(
          requestedX,
          requestedY,
          requestedFacing);

      // SwitchPreviewPose refuses non-enterable cells. In that case restore
      // the shared prefs to the real ViewEdit pose so Dungeon Features snaps
      // back to the valid highlighted tile instead of drifting out of sync.
      if (previewX != requestedX
          || previewY != requestedY
          || previewFacing != requestedFacing)
      {
        // Owner 2026-12-18: a refused teleport plays Buzzer01.wav.
        PlayEditorPreviewClip(AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Audio/Buzzer01.wav"));
        SaveSessionPrefs();
      }
    }
  }

  private static void OpenDungeonFeaturesMaximized()
  {
    // Avoid a compile-time dependency on the separate DungeonFeatureEditor
    // script. A missing class/method is a hard error, not a substitute window.
    System.Type dungeonFeatureEditorType = null;
    System.Reflection.Assembly[] assemblies = System.AppDomain.CurrentDomain.GetAssemblies();
    for (int a = 0; a < assemblies.Length && dungeonFeatureEditorType == null; ++a)
    {
      System.Type[] types;
      try { types = assemblies[a].GetTypes(); }
      catch (System.Reflection.ReflectionTypeLoadException ex) { types = ex.Types; }
      for (int t = 0; t < types.Length; ++t)
      {
        if (types[t] != null && types[t].Name == "DungeonFeatureEditor")
        {
          dungeonFeatureEditorType = types[t];
          break;
        }
      }
    }
    if (dungeonFeatureEditorType == null)
    {
      Debug.LogError("ViewEdit: DungeonFeatureEditor class was not found. Cannot open Dungeon Features.");
      return;
    }
    MethodInfo openMethod = dungeonFeatureEditorType.GetMethod(
        "Open", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static,
        null, System.Type.EmptyTypes, null);
    if (openMethod == null)
    {
      Debug.LogError("ViewEdit: DungeonFeatureEditor.Open() was not found. Cannot open Dungeon Features.");
      return;
    }
    try { openMethod.Invoke(null, null); }
    catch (System.Exception ex)
    {
      Debug.LogError("ViewEdit: DungeonFeatureEditor.Open() failed: " + ex);
      return;
    }

    // DungeonFeatureEditor.Open may create/show the window at the end of this
    // editor update. Maximize it on the next update after Unity has attached
    // the new window to its host view.
    EditorApplication.delayCall += MaximizeDungeonFeaturesWindow;
  }

  private void OnGUI()
  {
    // Keep ViewEdit pinned to the full monitor height even if Unity restores an
    // older floating-window position or the user drags/resizes the window.
    // Top is always Y=0 and bottom is always the monitor maximum.
    Rect currentWindowRect = position;
    float monitorHeight = GetViewEditMonitorHeight();
    if (!maximized
        && (Mathf.Abs(currentWindowRect.y) > 0.01f
            || Mathf.Abs(currentWindowRect.height - monitorHeight) > 0.5f))
      position = new Rect(
          currentWindowRect.x,
          0f,
          currentWindowRect.width,
          monitorHeight);

    if (HandleViewEditRearMouseButton())
      return;


    // Resolve inspection changes before building the IMGUI layout tree.
    if (Event.current.type == EventType.Layout)
    {
      ApplyPendingFloorArtworkInspection();
      ApplyPendingFeatureArtworkInspection();
    }
    if (HandleFeatureArtworkInspectionClick()) return;
    if (HandleFloorArtworkInspectionClick())
      return;
    if (HandleViewEditRightClick())
      return;

    if (Event.current.type == EventType.Repaint)
    {
      floorArtworkInspectionRectValid = false;
      featureArtworkInspectionRectValid = false;
    }
    selectionChangedThisFrame = false;

    if (Application.isPlaying
        && (previewX != lastPlayModeScrollX
            || previewY != lastPlayModeScrollY
            || previewFacing != lastPlayModeScrollFacing))
    {
      lastPlayModeScrollX = previewX;
      lastPlayModeScrollY = previewY;
      lastPlayModeScrollFacing = previewFacing;
      scrollToBottomOnNextRepaint = true;
    }

    // Claim EditorWindow focus on click so existing keyboard nav can run.
    // Do not clear GUI.FocusControl here — a TextField/IntField on this
    // same MouseDown still needs to receive it.
    if (Event.current.type == EventType.MouseDown && Event.current.button == 0)
      Focus();

    // Arrow Up/Down must be handled before BeginScrollView — otherwise the
    // scroll view consumes them for scrolling and HandlePreviewMoveKeyboard
    // never sees a usable KeyDown (Left/Right strafe is unaffected).
    // Facing keys run here too so EnumPopup cannot override the same KeyDown.
    if (layout != null && !Application.isPlaying)
    {
      HandlePreviewMoveKeyboard();
      HandlePreviewFacingKeyboard();
      HandlePreviewStrafeKeyboard();
    }

    if (layout == null)
    {
      EditorGUILayout.HelpBox("Select a ViewportLayout asset.", MessageType.Info);
      return;
    }

    if (graphics == null)
    {
      EditorGUILayout.HelpBox(
          "Select a DungeonGraphics asset (textures for the Edit Mode preview).",
          MessageType.Warning);
    }

    bool layoutEditable = !Application.isPlaying;
    if (!layoutEditable)
    {
      EditorGUILayout.HelpBox(
          "ViewportLayout.asset is read-only in Play Mode. "
              + "Stop Play to edit and save layout coordinates/visibility.",
          MessageType.Warning);
    }

    ClampSelectedPieceIndex();

    // Keep the complete minimap outside the controls scroll area. The map is
    // always visible as one fixed ViewEdit header; only the wall/feature rows
    // below it scroll when the window eventually needs more vertical room.
    if (fitWidthToContent && Event.current.type == EventType.Repaint)
      fittedContentRight = 0f;

    DrawMapPosePreviewControls();
    // Owner 2026-12-30: the delay row stays here, above the scrolling list.
    DrawGenericThrowViewEditControls();

    editorScroll = EditorGUILayout.BeginScrollView(editorScroll);

    // Run the global ViewEdit right-click action only after DrawPreviewMiniMap
    // has had a chance to consume a right-click inside the minimap. This keeps
    // the existing "right-click anywhere else -> Search/top" behavior without
    // overruling the minimap mute toggle.
    HandleViewEditRightClickHome();

    using (new EditorGUI.DisabledScope(!layoutEditable))
    {
      EditorGUI.BeginChangeCheck();

      if (layoutEditable)
        Undo.RecordObject(layout, "Viewport Layout Change");

      DrawSnapToolbar();

      EditorGUILayout.BeginHorizontal();
      var searchLabel = new GUIContent("Search Pieces");
      GUIStyle searchLabelStyle = GetSearchPiecesLabelStyle();
      GUILayout.Label(searchLabel, searchLabelStyle,
          GUILayout.Width(Mathf.Ceil(searchLabelStyle.CalcSize(searchLabel).x)));

      GUIStyle searchPoseStyle = new GUIStyle(EditorStyles.boldLabel);
      Color brightBlue = new Color(0.2f, 0.7f, 1.0f);
      searchPoseStyle.normal.textColor = brightBlue;
      searchPoseStyle.hover.textColor = brightBlue;
      searchPoseStyle.focused.textColor = brightBlue;
      searchPoseStyle.active.textColor = brightBlue;
      var searchPose = new GUIContent(previewX + "/" + previewY + " " + previewFacing);
      GUILayout.Label(searchPose, searchPoseStyle,
          GUILayout.Width(Mathf.Ceil(searchPoseStyle.CalcSize(searchPose).x)));

      bool guiChangedBeforeSearch = GUI.changed;
      Rect searchPiecesPopupRect = EditorGUILayout.GetControlRect(
          GUILayout.Width(67.5f),
          GUILayout.ExpandWidth(false));
      Event searchEvent = Event.current;
      if (searchEvent.type == EventType.MouseDown
          && searchEvent.button == 0
          && searchPiecesPopupRect.Contains(searchEvent.mousePosition))
      {
        openSearchPiecesPopup = true;
        focusSearchPieces = true;
      }
      GUI.SetNextControlName(SearchPiecesControlName);
      pieceSearchText = EditorGUI.TextField(
          searchPiecesPopupRect,
          pieceSearchText ?? string.Empty);
      if (focusSearchPieces && Event.current.type == EventType.Repaint)
      {
        GUI.FocusControl(SearchPiecesControlName);
        EditorGUI.FocusTextInControl(SearchPiecesControlName);
        focusSearchPieces = false;
      }
      // Search is a list filter only — never treat it as a layout persist.
      GUI.changed = guiChangedBeforeSearch;
      if (openSearchPiecesPopup && Event.current.type != EventType.Layout)
      {
        openSearchPiecesPopup = false;
        bool previousEnabled = GUI.enabled;
        GUI.enabled = true;
        ShowSearchPiecesFamilyMenu(searchPiecesPopupRect);
        GUI.enabled = previousEnabled;
      }

      Rect doorMenuRect = EditorGUILayout.GetControlRect(GUILayout.Width(10f), GUILayout.ExpandWidth(false));
      string doorMenuLabel = comparisonDoor == null || comparisonLevel != previewDungeonLevel
          ? "Compare Door" : DoorComparisonLabel(comparisonDoor);
      if (EditorGUI.DropdownButton(doorMenuRect, new GUIContent(doorMenuLabel), FocusType.Keyboard))
        ShowDoorComparisonMenu(doorMenuRect);

      // Owner 2026-12-11: "Dismiss" directly right of the last entry in this row.
      DrawDismissPartyToggle();
      DrawSpellModeDropdown();
      DrawFrontDoorDropdown();
      DrawOwnSquareSecondsField();

      EditorGUILayout.EndHorizontal();

      ClampSearchFamilyToEnabledPieces();
      HandlePieceSearchKeyboard();

      if (layoutEditable)
      {
        StripObsoleteFrontWallF1ABPieces();
        EnsureLeftS3AndRightS3Pieces();
      }

      bool changed = false;

      List<int> displayIndices = new List<int>();
      for (int i = 0; i < layout.Pieces.Count; i++)
      {
        ViewportPiece piece = layout.Pieces[i];
        // Hide Walls keeps every row that was listed before it, unticked.
        bool keptByHideWalls = previewDisableAllWalls && piecesListedBeforeHide.Contains(piece);
        if (!keptByHideWalls
            && (IsHiddenFromEditorPieceList(piece) || !PieceMatchesSearchFilter(piece)))
          continue;

        displayIndices.Add(i);
      }

      if (!previewDisableAllWalls)
      {
        piecesListedBeforeHide.Clear();
        foreach (int index in displayIndices)
          piecesListedBeforeHide.Add(layout.Pieces[index]);
      }

      displayIndices.Sort(CompareViewEditPieceDisplayOrder);

      // The V17 native FrontF3 edge is rendered directly by the compositor,
      // so show its real controls as a standard wall row alongside other walls.
      // Keep it visible when manually disabled for this stationary pose.
      bool frontF3CardDrawn = false;
      for (int n = 0; n < displayIndices.Count; n++)
      {
        int i = displayIndices[n];
        if (!frontF3CardDrawn && layout.Pieces[i] != null
            && layout.Pieces[i].Name == "LeftF3")
        {
          DrawV17ActualWallRows();
          frontF3CardDrawn = true;
        }
        ViewportPiece piece = layout.Pieces[i];
        bool isSelected = i == selectedPieceIndex;
        DrawPieceCard(i, piece, isSelected, ref changed);
      }

      if (!frontF3CardDrawn)
        DrawV17ActualWallRows();

      DrawOuterD2WallCard(-1);
      DrawOuterD2WallCard(1);
      DrawFarOuterWallRow(-1);
      DrawFarOuterWallRow(1);

      // Non-wall map features are always listed directly below the wall rows
      // for the current pose. X/Y come first and the temporary Enabled switch
      // stays on the far right, so ViewEdit can be used as a visual checklist.
      DrawCurrentPoseFeatureRows();
      DrawFeatureArtworkInspection();

      bool editorChanged = EditorGUI.EndChangeCheck();
      if ((editorChanged || changed)
          && !previewMirrorChangedThisFrame
          && !previewFrontF1WidthChangedThisFrame
          && !previewFrontF3WidthChangedThisFrame
          && !previewPositionChangedThisFrame
          && !previewEnabledChangedThisFrame
          && !previewGraphicChangedThisFrame)
        PersistChanges();
      previewMirrorChangedThisFrame = false;
      previewFrontF1WidthChangedThisFrame = false;
      previewFrontF3WidthChangedThisFrame = false;
      previewPositionChangedThisFrame = false;
      previewEnabledChangedThisFrame = false;
      previewGraphicChangedThisFrame = false;
    }

    DrawMonsterModeRow(); // owner 2027-01-01: last line of the list
    EditorGUILayout.EndScrollView();

    if (scrollToBottomOnNextRepaint
        && Event.current.type == EventType.Repaint)
    {
      editorScroll = new Vector2(0f, float.MaxValue);
      scrollToBottomOnNextRepaint = false;
      Repaint();
    }

    // Click on empty / non-control area: release leftover text-field focus
    // so keyboard nav works. Controls that consume MouseDown (TextField,
    // IntField, buttons) are left alone here.
    if (Event.current.type == EventType.MouseDown && Event.current.button == 0)
    {
      GUI.FocusControl(null);
      Focus();
    }

    if (selectionChangedThisFrame)
    {
      RefreshEditModePreview();
      Repaint();
    }

    FinishContentWidthFit();
  }

  private bool IsCenterSightLineOpenBefore(int depth)
  {
    for (int step = 1; step < depth; step++)
    {
      Viewport17Cell nearer = SampleViewport17Cell(0, step);
      if (!nearer.IsInside || nearer.State == Viewport17CellState.Wall)
        return false;
    }

    return true;
  }

  private static bool IsPermanentSearchFamily(string family)
  {
    return family == "Arrows"
        || family == "Champion Slot 1"
        || family == "Champion Slot 2"
        || family == "Champion Slot 3"
        || family == "Champion Slot 4"
        || family == "Ceiling"
        || family == "Floor";
  }

  private static Rect InsetToggleFillRect(Rect toggleRect)
  {
    const float inset = 2f;
    return new Rect(
        toggleRect.x + inset,
        toggleRect.y + inset,
        toggleRect.width - inset * 2f,
        toggleRect.height - inset * 2f);
  }

  private static int GetViewEditDisplayFamilyGroup(ViewportPiece piece)
  {
    if (piece == null)
      return 3;

    if (IsFrontWallF1Card(piece)
        || IsFrontWallF2Card(piece)
        || IsFrontWallF3Card(piece))
    {
      return 0;
    }

    if (IsWallF0LeftPiece(piece)
        || IsWallF1LeftPiece(piece)
        || IsWallF2LeftPiece(piece)
        || IsWallF3LeftPiece(piece)
        || piece.Name == "LeftD3"
        || piece.Name == "Wall D3L2"
        || piece.Name == "LeftS3")
    {
      return 1;
    }

    if (IsWallF0RightPiece(piece)
        || IsWallF1RightPiece(piece)
        || IsWallF2RightPiece(piece)
        || IsWallF3RightPiece(piece)
        || piece.Name == "RightD3"
        || piece.Name == "Wall D3R2"
        || piece.Name == "RightS3")
    {
      return 2;
    }

    return 3;
  }

  private static int GetViewEditDisplayDistanceOrder(ViewportPiece piece)
  {
    if (piece == null)
      return 0;

    if (IsFrontWallF1Card(piece)
        || IsWallF0LeftPiece(piece)
        || IsWallF0RightPiece(piece))
    {
      return 0;
    }

    if (IsFrontWallF2Card(piece)
        || IsWallF1LeftPiece(piece)
        || IsWallF1RightPiece(piece))
    {
      return 1;
    }

    if (IsFrontWallF3Card(piece)
        || IsWallF2LeftPiece(piece)
        || IsWallF2RightPiece(piece))
    {
      return 2;
    }

    if (IsWallF3LeftPiece(piece) || IsWallF3RightPiece(piece))
      return 3;

    if (piece.Name == "LeftD3"
        || piece.Name == "Wall D3L2"
        || piece.Name == "RightD3"
        || piece.Name == "Wall D3R2")
    {
      return 4;
    }

    return 0;
  }

  /// <summary>
  /// Read-only canonical ViewEdit X/Y by piece name. Display only.
  /// One entry per wall piece. Null X/Y means not yet defined (Ref X/Y - / -).
  /// </summary>
  private static readonly (string Name, int? X, int? Y)[] CanonicalReferenceXYByName =
  {
    // Front
    ("FrontF0", null, null),
    ("FrontF1", 32, 42),
    ("FrontF2", 59, 52),
    ("FrontF3", 77, 58),
    ("Front Wall F1", null, null),
    ("Front Wall F2", null, null),
    ("Front Wall F3", null, null),

    // Left
    ("LeftF0", 0, 33),
    ("LeftF1", 0, 42),
    ("LeftF2", 0, 52),
    ("LeftF3", 7, 58),
    ("Wall F0Left", null, null),
    ("Wall F1Left", null, null),
    ("Wall F2Left", null, null),
    ("Wall F3Left", null, null),

    // Right
    ("RightF0", 191, 33),
    ("RightF1", 164, 42),
    ("RightF2", 146, 52),
    ("RightF3", 134, 58),
    ("Wall F0Right", null, null),
    ("Wall F1Right", null, null),
    ("Wall F2Right", null, null),
    ("Wall F3Right", null, null),

    // LeftD3
    ("LeftD3", 0, 58),
    ("Wall D3L2", null, null),

    // RightD3
    ("RightD3", 190, 58),
    ("Wall D3R2", null, null),

    // 2S (ViewEdit list only; no geometry yet)
    ("LeftS3", 0, 57),
    ("RightS3", 216, 57),

  };

  /// <summary>
  /// Runtime Adjust Ref overrides. Checked before the static table.
  /// Stores non-mirrored Ref X and Ref Y.
  /// </summary>
  private static readonly Dictionary<string, Vector2Int> CanonicalReferenceXYOverrides =
      new Dictionary<string, Vector2Int>();

  /// <summary>
  /// Read-only canonical ViewEdit X/Y by piece name. Display only.
  /// </summary>
  private static bool TryGetCanonicalReferenceXY(
      string pieceName,
      out int x,
      out int y)
  {
    x = 0;
    y = 0;
    if (string.IsNullOrEmpty(pieceName))
      return false;

    if (CanonicalReferenceXYOverrides.TryGetValue(
            pieceName, out Vector2Int overridden))
    {
      x = overridden.x;
      y = overridden.y;
      return true;
    }

    for (int i = 0; i < CanonicalReferenceXYByName.Length; i++)
    {
      (string Name, int? X, int? Y) entry = CanonicalReferenceXYByName[i];
      if (entry.Name != pieceName)
        continue;

      if (!entry.X.HasValue || !entry.Y.HasValue)
        return false;

      x = entry.X.Value;
      y = entry.Y.Value;
      return true;
    }

    return false;
  }

  private static void SetCanonicalReferenceXY(string pieceName, int x, int y)
  {
    if (string.IsNullOrEmpty(pieceName))
      return;

    CanonicalReferenceXYOverrides[pieceName] = new Vector2Int(x, y);
  }

  private static bool TryGetActiveCanonicalReferenceXY(
      ViewportPiece piece,
      bool mirror,
      out int x,
      out int y)
  {
    x = 0;
    y = 0;
    if (piece == null || string.IsNullOrEmpty(piece.Name))
      return false;

    string referenceName = piece.Name;
    if (TryGetSideWallCanonicalName(piece, out string canonicalName))
      referenceName = canonicalName;

    if (!TryGetCanonicalReferenceXY(referenceName, out x, out y))
      return false;

    // Mirror flips only the side-wall pixels. It never changes canonical X/Y.
    return true;
  }

  private static void SetActiveCanonicalReferenceXY(
      ViewportPiece piece,
      bool mirror,
      int x,
      int y)
  {
    if (piece == null || string.IsNullOrEmpty(piece.Name))
      return;

    SetCanonicalReferenceXY(piece.Name, x, y);
  }

  private static string GetViewEditDisplayName(ViewportPiece piece)
  {
    if (piece == null)
      return string.Empty;

    switch (piece.Name)
    {
      default: return piece.Name ?? string.Empty;
    }
  }

  private readonly Dictionary<ViewportPiece, (int x, int y, bool mirror)> appliedWallCardValues =
      new Dictionary<ViewportPiece, (int x, int y, bool mirror)>();

  private static void AddViewEditGlobalEventHandler(
      EditorApplication.CallbackFunction handler)
  {
    EventInfo evt = typeof(EditorApplication).GetEvent(
        "globalEventHandler",
        BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
    if (evt != null)
    {
      evt.GetAddMethod(true)?.Invoke(null, new object[] { handler });
      return;
    }

    FieldInfo field = typeof(EditorApplication).GetField(
        "globalEventHandler",
        BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
    if (field == null)
      return;

    var value = (EditorApplication.CallbackFunction)field.GetValue(null);
    value -= handler;
    value += handler;
    field.SetValue(null, value);
  }

  private static void RemoveViewEditGlobalEventHandler(
      EditorApplication.CallbackFunction handler)
  {
    EventInfo evt = typeof(EditorApplication).GetEvent(
        "globalEventHandler",
        BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
    if (evt != null)
    {
      evt.GetRemoveMethod(true)?.Invoke(null, new object[] { handler });
      return;
    }

    FieldInfo field = typeof(EditorApplication).GetField(
        "globalEventHandler",
        BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
    if (field == null)
      return;

    var value = (EditorApplication.CallbackFunction)field.GetValue(null);
    value -= handler;
    field.SetValue(null, value);
  }

  private static void AddViewEditBeforeEventProcessedHandler()
  {
    EventInfo evt = GetGuiViewBeforeEventProcessedEvent();
    if (evt == null)
      return;

    MethodInfo method = typeof(ViewportLayoutEditor).GetMethod(
        nameof(HandleViewEditBeforeEventProcessed),
        BindingFlags.Static | BindingFlags.NonPublic);
    if (method == null)
      return;

    s_viewEditBeforeEventProcessedHandler = System.Delegate.CreateDelegate(
        evt.EventHandlerType,
        method,
        false);
    if (s_viewEditBeforeEventProcessedHandler == null)
      return;

    evt.GetAddMethod(true)?.Invoke(
        null,
        new object[] { s_viewEditBeforeEventProcessedHandler });
  }

  private static void RemoveViewEditBeforeEventProcessedHandler()
  {
    EventInfo evt = GetGuiViewBeforeEventProcessedEvent();
    if (evt == null || s_viewEditBeforeEventProcessedHandler == null)
      return;

    evt.GetRemoveMethod(true)?.Invoke(
        null,
        new object[] { s_viewEditBeforeEventProcessedHandler });
    s_viewEditBeforeEventProcessedHandler = null;
  }

  private static void HandleViewEditBeforeEventProcessed(
      EventType type,
      KeyCode keyCode,
      EventModifiers modifiers)
  {
    if (type != EventType.KeyDown)
      return;

    if (keyCode == KeyCode.Escape && TryHandleViewEditEscape())
    {
      Event escapeEvent = Event.current;
      if (escapeEvent != null
          && escapeEvent.type == EventType.KeyDown
          && escapeEvent.keyCode == KeyCode.Escape)
      {
        escapeEvent.Use();
      }
      return;
    }

    // Fast Game View zoom shortcuts.
    // Ctrl + Numpad+ toggles the Game View between 100% and 300%.
    if ((modifiers & EventModifiers.Control) != 0
        && keyCode == KeyCode.KeypadPlus)
    {
      ToggleGameViewZoom100To300();
      Event current = Event.current;
      if (current != null
          && current.type == EventType.KeyDown
          && current.keyCode == keyCode)
      {
        current.Use();
      }
      return;
    }

    if ((modifiers & EventModifiers.Alt) != 0)
    {
      if (keyCode == KeyCode.KeypadPlus)
      {
        SetGameViewZoomScale(3f);
        return;
      }

      if (keyCode == KeyCode.KeypadMinus)
      {
        SetGameViewZoomScale(1f);
        return;
      }
    }

    if (!IsViewEditNavigationKey(keyCode))
      return;

    // Numpad 7/9 can be consumed by the currently focused IMGUI/UI Toolkit
    // control before ViewEdit's normal OnGUI handler sees them. Dispatch these
    // turn keys directly from GUIView.beforeEventProcessed, which runs before
    // the focused control gets a chance to swallow the key.
    if (keyCode == KeyCode.Keypad7 || keyCode == KeyCode.Keypad9)
    {
      if (TryDispatchViewEditTurnKeyDirect(keyCode))
      {
        s_lastPreprocessedTurnKey = keyCode;
        s_lastPreprocessedTurnTime = EditorApplication.timeSinceStartup;
        Event current = Event.current;
        if (current != null
            && current.type == EventType.KeyDown
            && current.keyCode == keyCode)
        {
          current.Use();
        }
      }
      return;
    }

    TryDispatchViewEditGlobalNavigation();
  }

  private static double s_lastGameViewZoomToggleTime = -1.0;

  private DungeonAudioSettings GetDungeonAudioSettings()
  {
    if (cachedDungeonAudioSettings != null)
      return cachedDungeonAudioSettings;

    string[] guids = AssetDatabase.FindAssets("t:DungeonAudioSettings");
    if (guids.Length == 0)
      return null;

    string path = AssetDatabase.GUIDToAssetPath(guids[0]);
    cachedDungeonAudioSettings =
        AssetDatabase.LoadAssetAtPath<DungeonAudioSettings>(path);
    return cachedDungeonAudioSettings;
  }

  // Sound attenuation uses actual distance travelled, never flight frame index.
  // The original F3 attenuation is held for more distant impacts.
  private const int MaximumItemThrowDistance = 6;

  /// <summary>
  /// Single Champion Mirror click path. A click on the current D1/F1 front
  /// Champion Mirror opens CharacterSheet_224x136.png. No legacy F1 click
  /// handler or old Zed-screen path is used. A later click, or a pose change,
  /// returns to the dungeon view.
  /// </summary>
  // Editor-session inventory transfers do not modify HeroDatabase definitions.
  private readonly ChampionItemState itemState = new ChampionItemState();
  private System.Collections.Generic.Dictionary<string, System.Collections.Generic.HashSet<int>> previewRemovedChampionItemIndexes => itemState.RemovedStartingItems;
  private System.Collections.Generic.Dictionary<string, System.Collections.Generic.Dictionary<int, Vector2Int>> previewChampionItemSlots => itemState.StartingItemSlots;
  private System.Collections.Generic.Dictionary<string, ChampionReceivedItem> previewReceivedChampionItems => itemState.ReceivedItems;
  private System.Collections.Generic.Dictionary<string, WorldWeaponInHand> previewWorldWeaponsInHands => itemState.WorldItems;

  private readonly Dictionary<string, double> previewAutoPlacementHighlights =
      new Dictionary<string, double>(System.StringComparer.OrdinalIgnoreCase);
  private const double ChampionAutoPlacementHighlightSeconds = 30.0;

  private string previewHeldChampionName;
  private int previewHeldChampionItemIndex = -1;
  private Texture2D previewHeldChampionCursor;
  private Vector2Int previewHeldChampionSourceSlot = new Vector2Int(-1, -1);
  private System.Collections.Generic.Dictionary<string, ItemInstance> previewItemInstances => itemState.Instances;
  private System.Collections.Generic.Dictionary<string, string> previewChampionItemInstanceIds => itemState.StartingItemIds;
  private int previewItemInstanceSerial
  {
    get => itemState.InstanceSerial;
    set => itemState.InstanceSerial = value;
  }
  private readonly Dictionary<string, ChampionFloorIdentity> previewChampionFloorIds =
      new Dictionary<string, ChampionFloorIdentity>(System.StringComparer.Ordinal);
  private int previewChampionFloorSerial;


  private static Vector2Int[] ChampionQuiverSlots => ItemSlotRules.ChampionQuiverSlots;

  private const int PartyStatusWidth = 67;
  private const int PartyStatusPitch = 69;
  private const int PartyStatusHeight = 29;
  private const int PartyNameStripWidth = 43;
  private const int PartyNameStripHeight = 8;

  private Texture2D partyFormationCursor;
  private readonly int[] partyFormationPositions = { 0, 1, 2, 3 };
  private int heldPartyFormationSlot = -1;
  // A Game view click can be dispatched twice (UITK PointerDown and IMGUI).
  // The duplicate arrives directly after the first dispatch has finished,
  // including its synchronous preview redraw, so it is measured from the end
  // of handling. This does not depend on mouse-up delivery, which proved
  // unreliable in live ViewEdit tests (2026-12-07).
  private bool partyFormationLeftHandledByImGui;
  private double partyFormationLeftHandledAt = double.NegativeInfinity;
  private double partyFormationRightHandledAt = double.NegativeInfinity;
  private const double PartyFormationDuplicatePressSeconds = 0.12;
  private static readonly int[] PartyStatusReadingRank = { 0, 1, 3, 2 };
  private const int PartyFormationIconWidth = 19;
  private const int PartyFormationIconHeight = 14;

  // Canonical fixed hand slots, shared by hit-testing and permissions.
  private const int ChampionSheetRightHandX = ItemSlotRules.ChampionSheetRightHandX;
  private const int ChampionSheetRightHandY = ItemSlotRules.ChampionSheetRightHandY;
  private const int ChampionSheetLeftHandX = ItemSlotRules.ChampionSheetLeftHandX;
  private const int ChampionSheetLeftHandY = ItemSlotRules.ChampionSheetLeftHandY;

  // Worn-slot rectangles on Inventory_224x136. Screen Y is local Y + 33.
  // Order: head, neck, torso, legs, feet, right hand, left hand, upper pouch.
  // The upper pouch is numbered all-purpose slot #1 at (65,32); it must not
  // also be registered as a second overlapping slot at (61,32).
  private static readonly int[] ChampionSheetEquipSlotXY =
  {
    33, 25,
    5, 32,
    33, 45,
    33, 65,
    33, 85,
    61, 52,
    5, 52,
    65, 32 // Same physical cell as all-purpose slot #1; no overlapping alias.
  };

  // Additional equipment locations outside the eight primary worn slots.
  private static readonly int[] ChampionSheetAdditionalSlotXY =
  {
    5, 72,
    5, 89, // Bottom-left side pouch, 17 px below the upper pouch.
    65, 32,
    ChampionSheetRightHandX, 72
  };

  private const int ChampionSheetItemSize = 16;

  // Authored slot IDs remain distinct from the exact sprite rectangles.
  // CharacterSheet_224x136.png has SHARED backpack borders: pitch=17,
  // not 18. Keep these IDs consistent for occupancy and item storage.
  private const int ChampionSheetBackpackPitch = 17;
  private static readonly Vector2Int[] ChampionSheetAllItemSlots =
      BuildChampionSheetAllItemSlots();

  private const int ChampionSheetSlotSize = 18;
  private const int ChampionSheetInventoryScreenTop = 33;
  private const int ChampionSheetPortraitX = 7;
  private const int ChampionSheetPortraitScreenTop = 0;
  private const int ChampionSheetPortraitWidth = 32;
  private const int ChampionSheetPortraitHeight = 29;

  // Built and validated once when ViewportLayoutEditor is first initialized.
  // All inspection/status drawing shares the same complete glyph table.
  private static readonly Dictionary<char, Color32[]> ChampionSheetFont =
      CreateChampionSheetStatusGlyphs();
  private static readonly HashSet<char> ChampionSheetUnknownGlyphErrors =
      new HashSet<char>();

  private const int ChampionSheetGlyphWidth = 5;
  private const int ChampionSheetGlyphHeight = 5;
  private const int ChampionSheetGlyphAdvance = 6;

  private static string GetHeroTextMember(
      object instance,
      params string[] memberNames)
  {
    if (instance == null || memberNames == null)
      return string.Empty;

    System.Type type = instance.GetType();
    const System.Reflection.BindingFlags flags =
        System.Reflection.BindingFlags.Instance
        | System.Reflection.BindingFlags.Public
        | System.Reflection.BindingFlags.IgnoreCase;

    for (int i = 0; i < memberNames.Length; i++)
    {
      string memberName = memberNames[i];
      if (string.IsNullOrEmpty(memberName))
        continue;

      System.Reflection.PropertyInfo property = type.GetProperty(memberName, flags);
      if (property != null && property.PropertyType == typeof(string))
      {
        string value = property.GetValue(instance, null) as string;
        if (!string.IsNullOrEmpty(value))
          return value;
      }

      System.Reflection.FieldInfo field = type.GetField(memberName, flags);
      if (field != null && field.FieldType == typeof(string))
      {
        string value = field.GetValue(instance) as string;
        if (!string.IsNullOrEmpty(value))
          return value;
      }
    }

    return string.Empty;
  }

  // Never suppress missing inventory artwork errors, including HALK equipment.
  private const bool SuppressHalkEquipmentSpriteErrors = false;

  // Original DOS Halk item artwork measured from the 320x200 Champion sheet.
  // These are item-type masks, so any Champion using the same item gets the
  // same exact inventory artwork.
  private static readonly string[] ChampionSheetBerserkerHelmMask =
  {
    "ddddddmmmmmmmmmmmm",
    "ddddddmppppppppppp",
    "ddddddmppppppppppp",
    "ddddddmpppppppKKKK",
    "ddddddmppKKKKKKKKK",
    "ddddddmppppppppppp",
    "ddddddmpppKbKbKbbK",
    "ddddddmpKbbKKbKKKb",
    "ddddddmpbKKWGgggWK",
    "ddddddmpKWWggKKggW",
    "ddddddmbWWWggKKggW",
    "ddddddmpbbWWggggWW",
    "ddddddmpppbbWWWWWb",
    "ddddddmpppppbbbbbp",
    "ddddddmppppppppppp",
    "ddddddmppppppppppp",
    "ddddddmppppppppppp",
    "ddddddmmmmmmmmmmmm",
  };

  private static readonly string[] ChampionSheetBarbarianHideMask =
  {
    "mmmmmmmmmmmmmmmmmm",
    "mdddbbbbwwwbbqqddm",
    "mddqqqqqwwwqqqqddm",
    "mdqqqbqbbbbqbqqbdm",
    "mddbqbbbqbqqqqqddm",
    "mdbqbqbbbbbbbqqbdm",
    "mddbqbbbbbbqbbqqdm",
    "mdbdqbqqbbqqqbqddm",
    "mdddbdqqqqqqbqdqdm",
    "mdddddqdddqdqdbddm",
    "mddddddddddddddddm",
    "mddddddddddddddddm",
    "mddddddddddddddddm",
    "mddddddddddddddddm",
    "mddddddddddddddddm",
    "mddddddddddddddddm",
    "mddddddddddddddddm",
    "mmmmmmmmmmmmmmmmmm",
  };

  private static readonly string[] ChampionSheetClubMask =
  {
    "mmmmmmmmmmmmmmmmmm",
    "mddddddddddddbbbdm",
    "mddddddddddbbbbbbm",
    "mdddddddddbbbbbqqm",
    "mdddddddddbbbKqqqm",
    "mddddddddbbbKKqqdm",
    "mddddddbdbbbbqqqdm",
    "mddddddbbbqbbqqddm",
    "mddddddbbbbqqqdddm",
    "mddddddbbbqqqddddm",
    "mdddddbbbqqddddddm",
    "mddddbbqbqdddddddm",
    "mdddbbbqdddddddddm",
    "mddbbbqddddddddddm",
    "mdbbqddddddddddddm",
    "mbbqdddddddddddddm",
    "mbqddddddddddddddm",
    "mmmmmmmmmmmmmmmmmm",
  };

  // Original DOS inventory artwork measured from Elija's Champion sheet.
  // These are item-type fallbacks, not Elija-specific: any Champion wearing
  // the same item receives the same original 18x18 inventory art.
  private static readonly string[] ChampionSheetRobeBodyMask =
  {
    "mmmmmmmmmmmmmmmmmm",
    "mddddgKKKKKKKmdddm",
    "mddggggKKKKKKmggdm",
    "mdgwwwgmKKKKmgggwm",
    "mgwwmgwmKKKmmgwgwm",
    "mwwmmwggmKmmgmgwwm",
    "mwmmwwgwmKmmgmmgwm",
    "mmmmwgwggmKmggmmgm",
    "mmmwwgwggmKmggmmmm",
    "mmmwmgwggmmKmgmmmm",
    "mddwmwgggmmKmmgmdm",
    "mddmmwgggmmKgmgmdm",
    "mdddmwgggmggKmmddm",
    "mdddwgggmmgmKmmddm",
    "mddddgggmmgmKmmddm",
    "mddddwgmgggmKmmddm",
    "mddddbbbbbqbbbqqdm",
    "mmmmmmmmmmmmmmmmmm",
  };

  private static readonly string[] ChampionSheetRobeLegsMask =
  {
    "mmmmmmmmmmmmmmmmmm",
    "mddddbbbbbbqbbqqdm",
    "mddddwmggbqqKgmKdm",
    "mddddwwggbgmbgmKdm",
    "mddddwggmgmKggmKdm",
    "mdddwwggmgmKggmmKm",
    "mdddwgwgmgmKgmgmKm",
    "mdddwgwgmgmKgmgmKm",
    "mdddwgwgmmKgmmgmKm",
    "mdddwggmgmKgmmgmKm",
    "mdddwggmgmKgmggmKm",
    "mdddwgmgmKwgmggmKm",
    "mdddwgggmKggmggmKm",
    "mddwwggmmKgmgggmKm",
    "mddwwggmKmgmggmmKm",
    "mddwggmmKmmgggmKKm",
    "mdwggmmKKKgggmmKKm",
    "mmmmmmmmmmmmmmmmmm",
  };

  private static readonly string[] ChampionSheetSandalsMask =
  {
    "mmmmmmmmmmmmmmmmmm",
    "mddddddddddddddddm",
    "mddddddddddddddddm",
    "mddddddddddddddddm",
    "mddddddddddddddddm",
    "mddddddddddddddddm",
    "mddddddddddddddddm",
    "mddddbbbbdbbbddddm",
    "mddddbddddddbddddm",
    "mddddbbbbKbbbddddm",
    "mddddbKKKKqqbddddm",
    "mdddbbbqqKqbKbdddm",
    "mdddbKKbKKbKqqbddm",
    "mdbbbKqKddKqbbKbdm",
    "mdbKqbKddddKbKqbKm",
    "mqqbKKddddddKqbKqm",
    "mqqKdddddddddKKqqm",
    "mmmmmmmmmmmmmmmmmm",
  };

  private static readonly string[] ChampionSheetBlueMagicalBoxMask =
  {
    "ddddmmmmmmmmmmmmmm",
    "ddddmddddddddddddd",
    "ddddmdddddddCCCddd",
    "ddddmdddCCCCCCCCdd",
    "ddddmdCCCCCCCKCCCd",
    "ddddmdWCCCKKKKKCCC",
    "ddddmdWWCCCKCCCCCC",
    "ddBBmdKWWCCCCCCCBB",
    "BBddmdWKWWCCCBBBWB",
    "ddddmdWWKWWBBBWWKK",
    "ddddmdWWWKWBBKKWBB",
    "ddddmdWWWWKKKBBWWB",
    "ddddmdWWWWWBBBWBBB",
    "ddddmddWWWWBBBBBBB",
    "ddddmdddWWWBBBBBBB",
    "ddddmddddWWBBBBBdd",
    "ddddmdddddWBBddddd",
    "ddddmmmmmmmmmmmmmm",
  };

  // Original DOS Ghi, measured in the (10,4) North torso slot.
  private static readonly string[] ChampionSheetGhiMask =
  {
    "..................",
    "......w.....w.....",
    "...wWWWw...wWWWw..",
    "..WWWWWWw.wWWWWWW.",
    ".WWWwWwWwg.WWwWWW.",
    ".WWwwwWWWw.wWwwwW.",
    ".WwwgwWWWw.wWWgww.",
    ".wwgwwwWWW.gWWggg.",
    ".wg.wWWwWWg.wWggg.",
    ".g..gwWWWWw.wWg.g.",
    "....gwWWWWw.gWg...",
    "....wgWWWWw.gWg...",
    "....wWwWWWw.gwg...",
    "....gWWWwWw.gwg...",
    "....gwWWWWg.gwg...",
    ".....wWWWw..wg....",
    ".....gwWWw.gwg....",
    "..................",
  };

  // Original DOS white leg clothes with the red waist, from the same sheet.
  private static readonly string[] ChampionSheetHosenMask =
  {
    "..................",
    "....bRRRRRRRRb....",
    "....bRRRRRRRRRR...",
    "....gwWWWWWwgRgR..",
    "....wWWWWWWWwgR...",
    "...gWwWWWWWWWgR...",
    "...wWWWWgWWWWwg...",
    "...wwWWWWgWWWwg...",
    "...wWWWWggWwWWg...",
    "...wWWWWg.wWWWg...",
    "...wWWWwg.wWWWg...",
    "...wWWWwg.wWWwg...",
    "...wWWWwg.wWWwg...",
    "...wWWWwg.wWWwg...",
    "...wWWwwg.wWWwg...",
    "...wWwwwg.wWwwg...",
    "...wWWWwg.wWWwg...",
    "..................",
  };


  // Original DOS Zed Blue Pants, measured from the original 320x200
  // Champion sheet legs slot. Full 18x18 slot pixels are preserved exactly.
  private static readonly string[] ChampionSheetBluePantsMask =
  {
    "mmmmmmmmmmmmmmmmmm",
    "mdddCBBBBBKBKKKddm",
    "mdddCBBBKBKBBKKddm",
    "mddCCCBBBBKBBKKKdm",
    "mddCCBBBKBKBKKKKdm",
    "mddCBCBBBBKBKBKKdm",
    "mddCCBBBKBKBBBKKdm",
    "mddCCBBCBKKCBBKKdm",
    "mddCBCBBKKCCBBKKdm",
    "mddCBBKBKdCBBKKKdm",
    "mddCCBBKKdCBBKKKdm",
    "mddCCBBKKdCBKBKKdm",
    "mddCCBBKKdCBBBKKdm",
    "mddCBBBKKdCBCBKKdm",
    "mddCBBCKKdCCBBKKdm",
    "mddCBCCKKdCBCCKKdm",
    "mddCBBBKKdCBBBKKdm",
    "mmmmmmmmmmmmmmmmmm",
  };

  // Original DOS Zed Hosen, measured from the original 320x200
  // Champion sheet feet slot. Kept separate from Iaido's Ghi Trousers art.
  private static readonly string[] ChampionSheetZedHosenFeetMask =
  {
    "mmmmmmmmmmmmmmmmmm",
    "mdddddgdmdWdgddddm",
    "mddddWdgdddgdmdddm",
    "mdddwdgdmdWdgddddm",
    "mddddWdgdddgdmdddm",
    "mdddwdgdmdWdgddddm",
    "mddddWdgdddgdmdddm",
    "mdddwdgdmdWdgddddm",
    "mddddwdgdddgdmdddm",
    "mdddgdmdmdwdwddddm",
    "mddddwdgdddgdmdddm",
    "mdddWdgdmdwdgddddm",
    "mddwdmdgdddwdgdddm",
    "mdWdgdmdddgdwdmddm",
    "mddmdgdddddgdwdmdm",
    "mWgdgdddddddgdmdmm",
    "mgmgdddddddddgdmgm",
    "mmmmmmmmmmmmmmmmmm",
  };

  // Original DOS Zed Mail Aketon, measured from the original 320x200
  // Champion sheet. This includes the complete 18x18 worn-slot pixels so the
  // mail pattern is reproduced exactly instead of using the old generic block.
  private static readonly string[] ChampionSheetMailAketonMask =
  {
    "mmmmmmmmmmmmmmmmmm",
    "mddddggdddddggdddm",
    "mddwdwwgdwdgwwdmdm",
    "mdwdgwwdgdgdwwgdmm",
    "mwdgdwwgdwdgwwdgdm",
    "mdgdwwwwgdgwwwgdgm",
    "mgdmdwwgwwwwwmdmdm",
    "mdmdmgwgwwwmmmmdmm",
    "mmddgggwgggwwmKddm",
    "mdddgwwwwwwwwmKddm",
    "mdddgwwgwwwwgmKddm",
    "mdddgwwggwggwmKddm",
    "mdddgwwwwggwwmKddm",
    "mdddgwgwwgwwmmKddm",
    "mddddwwwwgwgwKdddm",
    "mdddbbbbbbqqqqqddm",
    "mddddgwgwgwgmKdddm",
    "mmmmmmmmmmmmmmmmmm",
  };

  // Original DOS Zed torch, measured from the original 320x200 Champion
  // sheet. Keep this separate from world torch rendering; this is inventory
  // artwork only.
  private static readonly string[] ChampionSheetTorchMask =
  {
    "mmmmmmmmmmmmmmmmmm",
    "mdddddddddddRRRddm",
    "mdddddddddRdRORddm",
    "mddddddddddROYORdm",
    "mddddddddddROYORdm",
    "mdddddddddROYYOddm",
    "mdddddddddRYYORddm",
    "mddddddddbOYORdddm",
    "mdddddddbbbOdddddm",
    "mdddddddqqbddddddm",
    "mddddddbqqdddddddm",
    "mddddddqqddddddddm",
    "mddddbqqdddddddddm",
    "mdddqqqddddddddddm",
    "mddqqddddddddddddm",
    "mdqqdddddddddddddm",
    "mqqddddddddddddddm",
    "mmmmmmmmmmmmmmmmmm",
  };

  // Original DOS sword, measured in the (10,4) North weapon-hand slot.
  private static readonly string[] ChampionSheetSwordMask =
  {
    "..................",
    "...............W..",
    "...............WW.",
    "..............gWw.",
    "..............WW..",
    ".............wWw..",
    "............gWw...",
    "............WW....",
    "...........WWg....",
    "..........WWw.....",
    ".........WWw......",
    "........WWw.......",
    "....W.wWWg........",
    "....KWWW..........",
    "...KKWw...........",
    ".KKKK.W...........",
    ".KK...............",
    "..................",
  };

  private static bool IsEditorTextOrNumericInputActive()
  {
    if (EditorGUIUtility.editingTextField)
      return true;

    EditorWindow focused = focusedWindow;
    if (focused == null)
      return false;

    UnityEngine.UIElements.VisualElement root = focused.rootVisualElement;
    if (root == null)
      return false;

    UnityEngine.UIElements.Focusable focusedElement =
        root.focusController != null
            ? root.focusController.focusedElement
            : null;
    return IsUiToolkitTextOrNumericInput(focusedElement);
  }

  private static bool IsUiToolkitTextOrNumericInput(
      UnityEngine.UIElements.Focusable focused)
  {
    if (focused == null)
      return false;

    for (System.Type type = focused.GetType(); type != null; type = type.BaseType)
    {
      System.Type check = type.IsGenericType ? type.GetGenericTypeDefinition() : type;
      string name = check.Name;
      if (name == "TextInputBaseField`1"
          || name == "TextField"
          || name == "SearchFieldBase`1"
          || name == "ToolbarSearchField")
      {
        return true;
      }
    }

    return false;
  }

  // Clear the previous Console messages at the BEGINNING of each script compile.
  // Compile errors and other new messages remain visible for diagnosis.
  [InitializeOnLoadMethod]
  private static void RegisterViewEditCompilationStarted()
  {
    UnityEditor.Compilation.CompilationPipeline.compilationStarted -= HandleViewEditCompilationStarted;
    UnityEditor.Compilation.CompilationPipeline.compilationStarted += HandleViewEditCompilationStarted;
  }

  private static void HandleViewEditCompilationStarted(object compilationContext)
  {
    // Restore the active ViewEdit window once its post-reload preview is ready.
    SessionState.SetBool(
        ViewEditFocusAfterCompileKey, focusedWindow is ViewportLayoutEditor && !Application.isPlaying);

    // Unity does not expose Console.Clear through a public Editor API.
    // Keep this optional and silent, so it cannot interfere with recompilation.
    try
    {
      System.Type logEntries = typeof(EditorWindow).Assembly.GetType("UnityEditor.LogEntries");
      MethodInfo clear = logEntries == null ? null : logEntries.GetMethod(
          "Clear", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static,
          null, System.Type.EmptyTypes, null);
      if (clear != null)
        clear.Invoke(null, null);
    }
    catch (System.Exception)
    {
      // Console-clear is cosmetic; never interrupt compilation.
    }
  }

  // Unity's focused IMGUI/UI Toolkit control can consume numpad 7 before the
  // normal ViewEdit event paths see it. Register numpad 7 with Unity's Shortcut
  // Manager as a final editor-level route so numpad 7 always means TURN LEFT
  // while ViewEdit is open.
  [UnityEditor.ShortcutManagement.Shortcut(
      "Dungeon Master/ViewEdit Turn Left",
      KeyCode.Keypad7)]
  private static void ViewEditTurnLeftShortcut()
  {
    if (Application.isPlaying)
      return;

    ViewportLayoutEditor window = FindOpenViewEditWindow();
    if (window == null || window.layout == null)
      return;

    window.PreviewNavigateTurnLeft();
    window.Repaint();
  }

  // Tools > Kill Monster: all monsters in the 3x3 tiles around the party.
  [MenuItem("Tools/Kill Monster &k", false, 111)]
  private static void ViewEditKillMonsterMenu()
  {
    if (Application.isPlaying)
      return;

    ViewportLayoutEditor window = focusedWindow as ViewportLayoutEditor ?? FindOpenViewEditWindow();
    if (window != null && window.layout != null)
      window.DefeatNearbyPreviewMonsters();
  }

  /// <summary>
  /// Fresh lookup of the RawImage actually shown in Game View (by name).
  /// Does not use cachedViewportImage.
  /// </summary>
  private RawImage FindLiveDungeonViewportRawImage()
  {
    RawImage[] images = Object.FindObjectsByType<RawImage>(
        FindObjectsInactive.Exclude);

    foreach (RawImage image in images)
    {
      if (image == null)
        continue;

      if (image.gameObject.name == "DungeonViewport")
        return image;
    }

    // Prefer the RawImage currently displaying our preview texture.
    foreach (RawImage image in images)
    {
      if (image == null)
        continue;

      if (editModePreviewTexture != null
          && image.texture == editModePreviewTexture)
      {
        return image;
      }
    }

    foreach (RawImage image in images)
    {
      if (image == null)
        continue;

      if (image.texture is RenderTexture)
        return image;
    }

    return null;
  }

  private void RestorePersistedAssets()
  {
    string savedLayoutGuid =
        EditorPrefs.GetString(PrefsLayoutGuidKey, string.Empty);

    layout = LoadViewportLayoutByGuid(savedLayoutGuid);

    if (layout == null)
    {
      layout = AssetDatabase.LoadAssetAtPath<ViewportLayout>(
          DefaultViewportLayoutPath);
    }

    if (layout == null)
      layout = FindSingleViewportLayoutAsset();

    if (layout != null)
      SaveAssetGuid(PrefsLayoutGuidKey, layout);

    graphics = LoadDungeonGraphicsByGuid(
        EditorPrefs.GetString(PrefsGraphicsGuidKey, string.Empty));

    if (graphics == null)
      graphics = FindSingleDungeonGraphicsAsset();

    if (graphics != null)
      SaveAssetGuid(PrefsGraphicsGuidKey, graphics);
  }

  /// <summary>
  /// Re-load ViewportLayout from disk so Edit Mode preview matches the .asset
  /// Enabled flags (avoids stale in-memory ScriptableObject state).
  /// </summary>
  private void ReloadLayoutFromDisk()
  {
    if (layout == null)
      return;

    string path = AssetDatabase.GetAssetPath(layout);
    if (string.IsNullOrEmpty(path))
      return;

    AssetDatabase.ImportAsset(
        path,
        ImportAssetOptions.ForceUpdate
            | ImportAssetOptions.ForceSynchronousImport);

    ViewportLayout reloaded =
        AssetDatabase.LoadAssetAtPath<ViewportLayout>(path);
    if (reloaded != null)
      layout = reloaded;
  }

  private void RestoreSessionPrefs()
  {
    int savedLevel = EditorPrefs.GetInt(
        PrefsPreviewLevelKey,
        PreviewDungeonLevel);
    if (savedLevel >= 0 && savedLevel < PreviewLevelMapPaths.Length)
      previewDungeonLevel = savedLevel;

    EnsurePreviewMiniMapLoaded();

    bool hasSavedPose =
        EditorPrefs.HasKey(PrefsPreviewXKey)
        && EditorPrefs.HasKey(PrefsPreviewYKey)
        && EditorPrefs.HasKey(PrefsPreviewFacingKey);

    if (hasSavedPose)
    {
      previewX = EditorPrefs.GetInt(PrefsPreviewXKey, 0);
      previewY = EditorPrefs.GetInt(PrefsPreviewYKey, 0);
      int facingInt = EditorPrefs.GetInt(
          PrefsPreviewFacingKey,
          (int)DungeonFacing.South);
      previewFacing = facingInt >= (int)DungeonFacing.North
          && facingInt <= (int)DungeonFacing.West
          ? (DungeonFacing)facingInt
          : DungeonFacing.South;

      if (previewMiniMap != null && !previewMiniMap.CanEnter(previewX, previewY))
      {
        previewX = previewMiniMap.StartX;
        previewY = previewMiniMap.StartY;
        previewFacing = previewMiniMap.StartFacing;
      }
    }
    else if (previewMiniMap != null)
    {
      previewX = previewMiniMap.StartX;
      previewY = previewMiniMap.StartY;
      previewFacing = previewMiniMap.StartFacing;
    }

    selectedPieceIndex = EditorPrefs.GetInt(PrefsSelectedPieceIndexKey, 0);
    ClampSelectedPieceIndex();
    RestoreChampionPartySession();
    RestoreStoredLightLevel();
  }

  private void SaveSessionPrefs()
  {
    EditorPrefs.SetInt(PrefsPreviewXKey, previewX);
    EditorPrefs.SetInt(PrefsPreviewYKey, previewY);
    EditorPrefs.SetInt(PrefsPreviewFacingKey, (int)previewFacing);
    EditorPrefs.SetInt(PrefsPreviewLevelKey, previewDungeonLevel);
    EditorPrefs.SetInt(PrefsSelectedPieceIndexKey, selectedPieceIndex);
    SaveChampionPartySession();
  }

  private static ViewportLayout FindSingleViewportLayoutAsset()
  {
    string[] guids = AssetDatabase.FindAssets("t:ViewportLayout");
    if (guids == null || guids.Length != 1)
      return null;

    string path = AssetDatabase.GUIDToAssetPath(guids[0]);
    if (string.IsNullOrEmpty(path))
      return null;

    return AssetDatabase.LoadAssetAtPath<ViewportLayout>(path);
  }

  private static DungeonGraphics FindSingleDungeonGraphicsAsset()
  {
    string[] guids = AssetDatabase.FindAssets("t:DungeonGraphics");
    if (guids == null || guids.Length != 1)
      return null;

    string path = AssetDatabase.GUIDToAssetPath(guids[0]);
    if (string.IsNullOrEmpty(path))
      return null;

    return AssetDatabase.LoadAssetAtPath<DungeonGraphics>(path);
  }

  private bool TryGetViewportRawImage(out RawImage viewportImage)
  {
    if (cachedViewportImage == null)
      cachedViewportImage = FindViewportRawImage();

    // Unity fake-null: drop a destroyed cached reference.
    if (cachedViewportImage == null)
    {
      viewportImage = null;
      return false;
    }

    viewportImage = cachedViewportImage;
    return true;
  }

  private RawImage FindViewportRawImage()
  {
    RawImage[] images = Object.FindObjectsByType<RawImage>(
        FindObjectsInactive.Exclude);

    foreach (RawImage image in images)
    {
      if (image == null)
        continue;

      if (image.gameObject.name == "DungeonViewport")
        return image;
    }

    foreach (RawImage image in images)
    {
      if (image == null)
        continue;

      if (image.texture is RenderTexture)
        return image;

      // After the first steal, the dungeon RawImage holds our preview Texture2D
      // (not a RenderTexture) — still treat it as the viewport target.
      if (editModePreviewTexture != null
          && image.texture == editModePreviewTexture)
      {
        return image;
      }
    }

    return null;
  }

  private static string DescribeTextureSize(Texture2D texture)
  {
    if (texture == null)
      return "null";

    return texture.width + "x" + texture.height;
  }
  private static string FormatRelativeViewportCell(RelativeViewportCell cell)
  {
    return cell.IsInside
        ? cell.Type + " (" + cell.X + "," + cell.Y + ")"
        : "OUT (" + cell.X + "," + cell.Y + ")";
  }

  private static string FormatRelativeViewportCellShort(RelativeViewportCell cell)
  {
    if (!cell.IsInside)
      return "X";

    if (IsViewEditGeometryWall(cell))
      return "W";

    string type = cell.Type.ToString();
    if (type.IndexOf("STONE", System.StringComparison.OrdinalIgnoreCase) >= 0
        || type.IndexOf("WALL", System.StringComparison.OrdinalIgnoreCase) >= 0)
      return "W";

    if (type.IndexOf("DOOR", System.StringComparison.OrdinalIgnoreCase) >= 0)
      return "D";

    if (type.IndexOf("PIT", System.StringComparison.OrdinalIgnoreCase) >= 0)
      return "P";

    if (type.IndexOf("STAIR", System.StringComparison.OrdinalIgnoreCase) >= 0)
      return "S";

    if (type.IndexOf("TELE", System.StringComparison.OrdinalIgnoreCase) >= 0)
      return "T";

    if (type.IndexOf("FALSE", System.StringComparison.OrdinalIgnoreCase) >= 0)
      return "F";

    return "O";
  }

  private string BuildViewportGeometryOverlayText()
  {
    EnsurePreviewMiniMapLoaded();
    if (previewMiniMap == null)
      return "GEOM: NO MAP";

    RelativeViewportGeometry g =
        RelativeViewportGeometry.Calculate(
            previewMiniMap,
            previewX,
            previewY,
            previewFacing);

    return "F0 L" + FormatRelativeViewportCellShort(g.F0Left)
        + " R" + FormatRelativeViewportCellShort(g.F0Right)
        + "\nF1 L" + FormatRelativeViewportCellShort(g.F1Left)
        + " C" + FormatRelativeViewportCellShort(g.F1Center)
        + " R" + FormatRelativeViewportCellShort(g.F1Right)
        + "\nF2 L" + FormatRelativeViewportCellShort(g.F2Left)
        + " C" + FormatRelativeViewportCellShort(g.F2Center)
        + " R" + FormatRelativeViewportCellShort(g.F2Right)
        + "\nF3 L" + FormatRelativeViewportCellShort(g.F3Left)
        + " C" + FormatRelativeViewportCellShort(g.F3Center)
        + " R" + FormatRelativeViewportCellShort(g.F3Right);
  }

  private (int level, int x, int y, DungeonFacing facing) CurrentCalibrationPose =>
      (previewDungeonLevel, previewX, previewY, previewFacing);
  private (int level, int x, int y, DungeonFacing facing)? calibrationPose;
  private readonly Dictionary<((int level, int x, int y, DungeonFacing facing) pose, ViewportPiece piece),
      (int x, int y, bool mirror, int bufferY)> appliedWallsByPose =
      new Dictionary<((int, int, int, DungeonFacing), ViewportPiece), (int, int, bool, int)>();
  private readonly Dictionary<((int level, int x, int y, DungeonFacing facing) pose, int side),
      (int x, int y, bool mirror)> appliedOuterWallsByPose =
      new Dictionary<((int, int, int, DungeonFacing), int), (int, int, bool)>();

  private static readonly string ChampionMirrorVerifiedFacesPath =
      "Assets/Data/Features/ChampionMirrorVerifiedFaces.json";

  private void PersistChanges()
  {
    if (Application.isPlaying || layout == null)
      return;

    StripObsoleteFrontWallF1ABPieces();
    EditorUtility.SetDirty(layout);
    AssetDatabase.SaveAssets();

    RefreshDungeonRenderer();
    RefreshEditModePreview();
  }

  private bool TryGetCurrentRelativeViewportGeometry(out RelativeViewportGeometry geometry)
  {
    geometry = default;
    EnsurePreviewMiniMapLoaded();
    if (previewMiniMap == null)
      return false;

    geometry = RelativeViewportGeometry.Calculate(
        previewMiniMap,
        previewX,
        previewY,
        previewFacing);
    return true;
  }

  /// <summary>
  /// When V17 Walls owns Game View, ViewEdit shows the same Enabled / X /
  /// Y / Width / Mirror that Compose actually blits. Stationary-pose ViewEdit
  /// Enabled / Mirror / X/Y tests are applied afterward and still win.
  /// </summary>
  private static string s_v17LeftEdgeSelectionLog;
  private static string s_v17S3ShortConsoleKey;



  private bool[] CaptureWorkingEnabledFlags()
  {
    if (layout == null || layout.Pieces == null)
      return System.Array.Empty<bool>();

    bool[] flags = new bool[layout.Pieces.Count];
    for (int i = 0; i < layout.Pieces.Count; i++)
    {
      ViewportPiece piece = layout.Pieces[i];
      flags[i] = piece != null && piece.Enabled;
    }

    return flags;
  }

  private void ApplyWorkingEnabledFlags(bool[] flags)
  {
    if (layout == null || layout.Pieces == null || flags == null)
      return;

    int count = Mathf.Min(flags.Length, layout.Pieces.Count);
    for (int i = 0; i < count; i++)
    {
      ViewportPiece piece = layout.Pieces[i];
      if (piece != null)
        piece.Enabled = flags[i];
    }
  }

  private void ApplyKitBaselineEnabledToLayout()
  {
    if (layout == null || layout.Pieces == null)
      return;

    for (int i = 0; i < layout.Pieces.Count; i++)
    {
      ViewportPiece piece = layout.Pieces[i];
      if (piece == null)
        continue;


      bool found = false;
      for (int b = 0; b < KitBaselineEnabled.Length; b++)
      {
        if (KitBaselineEnabled[b].Name == piece.Name)
        {
          piece.Enabled = KitBaselineEnabled[b].Enabled;
          found = true;
          break;
        }
      }

      // Unknown kit pieces must not keep a prior pose's Enabled.
      if (!found)
        piece.Enabled = false;
    }
  }

  // D18B: Explicit Refresh only. Navigation and animation never reimport assets.
  private void ReloadViewEditArtworkForExplicitRefresh()
  {
    var options = ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport;
    AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
    // Force door imports even when an external replacement retained its old timestamp.
    const string doorFolder = "Assets/Art/Doors";
    int imported = 0;
    if (Directory.Exists(doorFolder))
    {
      foreach (string file in Directory.GetFiles(doorFolder, "*.png", SearchOption.AllDirectories))
      {
        AssetDatabase.ImportAsset(file.Replace('\\', '/'), options);
        imported++;
      }
    }
    foreach (string path in new[] { DosDoorPanelPreviewDataPath, DosDoorArtworkRulesPath,
        DosDoorFramePreviewDataPath, DosDoorLateralFrameDataPath, DosDoorTopFramePreviewDataPath })
      if (File.Exists(path)) AssetDatabase.ImportAsset(path, options);
    ClearGeneratedDoorPanels();
    // Re-emit a single cyan diagnostic if replacement artwork is still invalid.
    DoorArtworkDiagnostics.Clear();
    RepairRegisteredDoorPanelImports();
    RepairDosDoorButtonImport();
    // These are owned readable copies, not imported assets.
    if (cachedNativeFrontF1ReadableCopy != null) DestroyImmediate(cachedNativeFrontF1ReadableCopy);
    if (cachedNativeFrontF2ReadableCopy != null) DestroyImmediate(cachedNativeFrontF2ReadableCopy);
    if (cachedNativeFrontF3ReadableCopy != null) DestroyImmediate(cachedNativeFrontF3ReadableCopy);
    if (cachedRight2SReadableCopy != null) DestroyImmediate(cachedRight2SReadableCopy);
    cachedNativeFrontF1ReadableCopy = null;
    cachedNativeFrontF2ReadableCopy = null;
    cachedNativeFrontF3ReadableCopy = null;
    cachedRight2SReadableCopy = null;
  }

  private void ApplyExact320x200EditModePresentation(RawImage dungeonImage)
  {
    if (dungeonImage == null)
      return;

    ApplyConstantPixelCanvasScaler(dungeonImage);

    RectTransform gameplayRoot = FindGameplayRoot(dungeonImage);
    if (gameplayRoot != null)
    {
      if (!gameplayRootRectSaved)
      {
        savedGameplayRootRect =
            RectTransformSnapshot.Capture(gameplayRoot);
        gameplayRootRectSaved = true;
        cachedGameplayRoot = gameplayRoot;
      }

      ApplyCentered320x200Rect(gameplayRoot);
      // Centered (194 + 320) frame: info panel at x 0..193, screen at 194..513.
      gameplayRoot.anchoredPosition = new Vector2(InfoPanelWidth * 0.5f, 0f);
    }

    RectTransform viewportRect = dungeonImage.rectTransform;
    if (!viewportRectSaved)
    {
      savedViewportRect = RectTransformSnapshot.Capture(viewportRect);
      viewportRectSaved = true;
    }

    ApplyCentered320x200Rect(viewportRect);
    if (gameplayRoot == null || !viewportRect.IsChildOf(gameplayRoot))
      viewportRect.anchoredPosition = new Vector2(InfoPanelWidth * 0.5f, 0f);
    presentationOverrideActive = true;
    EnsureInfoPanel(dungeonImage);
  }

  private void ApplyConstantPixelCanvasScaler(RawImage dungeonImage)
  {
    if (dungeonImage.canvas == null)
      return;

    CanvasScaler scaler =
        dungeonImage.canvas.GetComponent<CanvasScaler>();
    if (scaler == null)
      return;

    if (!canvasScalerStateSaved)
    {
      savedScalerMode = scaler.uiScaleMode;
      savedScalerScaleFactor = scaler.scaleFactor;
      savedScalerReferenceResolution = scaler.referenceResolution;
      savedScalerMatchWidthOrHeight = scaler.matchWidthOrHeight;
      canvasScalerStateSaved = true;
    }

    scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
    scaler.scaleFactor = 1f;
  }

  private static void ApplyCentered320x200Rect(RectTransform rect)
  {
    rect.anchorMin = new Vector2(0.5f, 0.5f);
    rect.anchorMax = new Vector2(0.5f, 0.5f);
    rect.pivot = new Vector2(0.5f, 0.5f);
    rect.anchoredPosition = Vector2.zero;
    rect.sizeDelta = new Vector2(PreviewWidth, PreviewHeight);
    rect.localScale = Vector3.one;
    rect.localRotation = Quaternion.identity;
  }

  private static RectTransform FindGameplayRoot(RawImage dungeonImage)
  {
    if (dungeonImage == null)
      return null;

    Transform t = dungeonImage.transform;
    while (t != null)
    {
      if (t.name == "GameplayRoot")
        return t as RectTransform;
      t = t.parent;
    }

    if (dungeonImage.canvas == null)
      return null;

    Transform found =
        dungeonImage.canvas.transform.Find("GameplayRoot");
    return found as RectTransform;
  }

  private void RestoreEditModePresentationOverrides()
  {
    RestoreMovementArrowsOverride();
    DestroyInfoPanel();

    if (!presentationOverrideActive
        && !canvasScalerStateSaved
        && !viewportRectSaved
        && !gameplayRootRectSaved)
    {
      return;
    }

    RawImage dungeonImage = null;
    TryGetViewportRawImage(out dungeonImage);

    if (viewportRectSaved && dungeonImage != null)
      savedViewportRect.Apply(dungeonImage.rectTransform);

    if (canvasScalerStateSaved
        && dungeonImage != null
        && dungeonImage.canvas != null)
    {
      CanvasScaler scaler =
          dungeonImage.canvas.GetComponent<CanvasScaler>();
      if (scaler != null)
      {
        scaler.uiScaleMode = savedScalerMode;
        scaler.scaleFactor = savedScalerScaleFactor;
        scaler.referenceResolution =
            savedScalerReferenceResolution;
        scaler.matchWidthOrHeight =
            savedScalerMatchWidthOrHeight;
      }
    }

    if (gameplayRootRectSaved)
    {
      RectTransform gameplayRoot = cachedGameplayRoot;
      if (gameplayRoot == null && dungeonImage != null)
        gameplayRoot = FindGameplayRoot(dungeonImage);

      if (gameplayRoot != null)
        savedGameplayRootRect.Apply(gameplayRoot);
    }

    canvasScalerStateSaved = false;
    viewportRectSaved = false;
    gameplayRootRectSaved = false;
    cachedGameplayRoot = null;
    presentationOverrideActive = false;
  }

  // Only recorded after a wall blit actually executes. Not a visibility prediction.
  // ViewEdit-only diagnostic override; does not change the V17 geometry recipe.
  private bool previewAllowFrontF3Left16 = true;
  // Native FrontF3 D3 left-edge crop: calibrated reference values.
  // X=-20, Y=93, W=29, H=49, mirror=true. Geometry still gates visibility.
  private int previewFrontF3Left16X = -20;
  private int previewFrontF3Left16Width = 29;
  private int previewFrontF3Left16Height = 49;
  private bool previewFrontF3CropMirror = true;
  private int previewFrontF3Left16YOffset = 0;
  private const int FrontF3Left16ReferenceY = 93;
  // FrontF3 editor follows ordinary wall-card draft semantics.
  // Baselines are updated only by Apply; un-applied edits reset on pose changes.
  private int frontF3AppliedX = -20;
  private int frontF3AppliedY = 93;
  private int frontF3AppliedWidth = 29;
  private int frontF3AppliedHeight = 49;
  private bool frontF3AppliedMirror = true;
  private bool frontF3AppliedEnabled = true;

  // Diagnostic master switch: disables every native D3 FrontF3 blit, not side walls.
  private bool previewAllowAllFrontF3 = true;
  private readonly List<string> v17DrawnWalls = new List<string>();

  private readonly Dictionary<int, (bool enabled, bool mirror, int x, int y)> outerD2WallOverrides =
      new Dictionary<int, (bool enabled, bool mirror, int x, int y)>();

  private readonly HashSet<int> coveredOuterD2Walls = new HashSet<int>();
  private readonly Dictionary<int, (int x, int y, bool mirror)> appliedOuterD2WallValues =
      new Dictionary<int, (int x, int y, bool mirror)>();

  private (bool enabled, bool mirror, int x, int y) GetOuterD2WallState(int side)
  {
    return outerD2WallOverrides.TryGetValue(side, out var state)
        ? state : (true, GetSideWallMirrorFromPose(), side < 0 ? 0 : 216, 57);
  }


  // D13: fixed provisional DOS-reference timing; no editable timing file.
  private static readonly int[] DoorStepMilliseconds = { 200, 271, 214, 228 };
  // D14: four logical DOS steps, subdivided into selectable visual steps.
  private const string DoorFramePreference = "DM.ViewEdit.DoorAnimationFrames";
  private static readonly int[] DoorFrameOptions = { 4, 16, 24, 32, 48 };
  private static readonly string[] DoorFrameLabels = { "4", "16", "24", "32", "48" };
  private int DoorAnimationFrames
  {
    get
    {
      int frames = EditorPrefs.GetInt(DoorFramePreference, 4);
      return System.Array.IndexOf(DoorFrameOptions, frames) >= 0 ? frames : 4;
    }
  }

  private string lastDoorVisualSignature;
  private double lastDoorOpeningPreviewTime;

  // D7D: request the native rattle at each actual door-state transition.
  // Use the existing editor audio playback path; no separate sound timer.
  private const string DoorRattlePreviewPath = "Assets/Audio/Door_Rattle.wav";
  private bool doorRattleMissingReported;

  // D19: verified DOS F1 button projection, common to every button-bearing door.
  // Coordinates are viewport-local; GameView has a 33-pixel top HUD offset.
  private const string DosDoorButtonF1Path = "Assets/Art/Doors/Door Button_F1_8x9.png";
  private static readonly RectInt DosDoorButtonF1Rect = new RectInt(167, 43, 8, 9);
  private bool renderedDoorButtonF1;
  private Vector2Int renderedDoorButtonTile;
  // D19G: editor-only momentary F1 interaction. F2/F3 are display-only.
  private bool dosDoorButtonPressActive, dosDoorButtonPointerInside;
  // D19J: a down rejected during motion cannot become a valid press until mouse-up.
  private EditorWindow dosDoorButtonBlockedPressGameView;
  private int dosDoorButtonPressLevel, dosDoorButtonPressX, dosDoorButtonPressY;
  private DungeonFacing dosDoorButtonPressFacing;
  private Vector2Int dosDoorButtonPressTile;
  private EditorWindow dosDoorButtonPressGameView;

  // D19F: DOS-reference F2 and F3 button calibration.
  private static readonly RectInt DosDoorButtonF2Rect = new RectInt(150, 42, 5, 6);
  private static readonly RectInt DosDoorButtonF3Rect = new RectInt(137, 41, 3, 4);
  private static readonly RectInt DosDoorButtonF3RightRect = new RectInt(197, 39, 3, 4);
  // DOS screenshot-calibrated medium button index map. Unobserved indices
  // retain D19D medium values; not a verified general-purpose DOS palette.
  private static readonly int[] DosDoorButtonMediumPalette =
      { 0, 12, 1, 3, 4, 3, 6, 7, 5, 9, 10, 11, 12, 2, 14, 13 };
  private bool renderedDoorButtonF2, renderedDoorButtonF3;
  private Vector2Int renderedDoorButtonF2Tile, renderedDoorButtonF3Tile;

  // Native geometry remains registry-driven.
  private const string DosDoorPanelPreviewDataPath = "Assets/Editor/DosDoorPanelPreviewData.json";

  // Explicit acquisition policy, independent of the installed geometry registry.
  private const string DosDoorArtworkRulesPath = "Assets/Editor/DosDoorArtworkRules.json";
  // Door-ornament depth palettes (Graphic 558, documented in ScummVM DM
  // drawDoorOrnament). Distinct from wall-ornament palettes. DOS PC match
  // still requires visual confirmation. Native per-distance panels bypass these.
  private static readonly byte[] DosDoorOrnamentMediumColorMap =
  { 0, 1, 2, 3, 4, 3, 6, 7, 5, 9, 10, 11, 12, 13, 14, 15 };
  private static readonly byte[] DosDoorOrnamentFarColorMap =
  { 0, 12, 1, 3, 4, 3, 0, 6, 3, 9, 10, 11, 0, 2, 0, 13 };
  private readonly Dictionary<string, GeneratedDoorPanel> generatedDoorPanels =
      new Dictionary<string, GeneratedDoorPanel>(System.StringComparer.Ordinal);

  private DosDoorPanelView comparisonDoor;
  private Vector2Int comparisonDoorTile;
  private int comparisonLevel;

  // Shared native door frames, selected by relative map geometry.
  private const string DosDoorFramePreviewDataPath = "Assets/Editor/DosDoorFramePreviewData.json";
  private readonly List<DosDoorFramePreviewRow> renderedDosDoorFrameRows =
      new List<DosDoorFramePreviewRow>();
  private readonly Dictionary<string, Vector2Int> dosDoorFrameOffsetDrafts =
      new Dictionary<string, Vector2Int>(System.StringComparer.Ordinal);

  private readonly Dictionary<string, bool> dosDoorTopMirrorDrafts =
      new Dictionary<string, bool>(System.StringComparer.Ordinal);

  private const string DosDoorLateralFrameDataPath = "Assets/Editor/DosDoorLateralFramePreviewData.json";

  // D7F: static native top frame, independent of the animated panel state.
  private const string DosDoorTopFramePreviewDataPath = "Assets/Editor/DosDoorTopFramePreviewData.json";

  // Native DOS floor decorations: separate artwork per perspective, no scaling.
  private const string DosFloorPreviewDataPath = "Assets/Editor/DosFloorOrnamentPreviewData.json";
  private readonly List<DosFloorPixelTrace> dosFloorPixelTrace = new List<DosFloorPixelTrace>();
  private readonly List<DosFloorPreviewRow> renderedDosFloorRows = new List<DosFloorPreviewRow>();
  private readonly HashSet<string> dosFloorPreviewDiagnostics = new HashSet<string>();

  // Stage M3: centered F1, F2 and F3 geometry test. Original DOS resource data is
  // external; no creature-specific geometry or map coordinates in the renderer.
  private const string DosMonsterPreviewDataPath = "Assets/Editor/DosMonsterPreviewData.json";

  private DosMonsterPreviewRoot dosMonsterPreviewData;
  private System.DateTime dosMonsterPreviewWriteTime;
  private readonly HashSet<string> dosMonsterPreviewDiagnostics = new HashSet<string>();
  private readonly List<RenderedDosMonsterRow> renderedDosMonsterRows = new List<RenderedDosMonsterRow>();
  private readonly Dictionary<string, Vector2Int> dosMonsterOffsetDrafts = new Dictionary<string, Vector2Int>();
  private string dosMonsterPreviewStatus = "M4: refresh preview";

  private const int MaxPreviewPartyFootsteps = 32;
  private const double PreviewPartyFootstepLifetime = 12.0;
  private const double AggressivePartyFootstepLifetime = 24.0;
  [System.NonSerialized] private bool monsterTestEnabled;
  // Owner 2026-12-31: the Dos/CodeRed toggle of the Monster Overview is the
  // only monster switch; CodeRed is the former "Monster +".
  private bool aggressiveMonsterAi => MonsterTuningStore.AnyCodeRed;
  private readonly List<(Vector2Int from, Vector2Int to, double time, long sequence)> previewPartyFootsteps =
      new List<(Vector2Int from, Vector2Int to, double time, long sequence)>(MaxPreviewPartyFootsteps);
  private long previewPartyFootstepSequence;

  private readonly Queue<DosMonsterPlacementRow> pendingStairPursuers = new Queue<DosMonsterPlacementRow>();
  private Vector2Int pendingPursuerStair;

  private readonly List<(AudioSource source, AudioClip generatedClip, int level, double endsAt, bool movement,
      string path, int x, int y, AudioLowPassFilter rearFilter, float clipVolume)> monsterPreviewSounds =
      new List<(AudioSource, AudioClip, int, double, bool, string, int, int, AudioLowPassFilter, float)>();

  // Zero means no wall was painted; other values encode wall depth + 1.
  private readonly byte[] paintedWallDepths = new byte[PreviewWidth * PreviewHeight];
  private readonly byte[] paintedLateralDoorDepths = new byte[PreviewWidth * PreviewHeight];

  private readonly List<(int index, int depth, Color32 color, F1MonsterHit hit)> doorwayMonsterPixels =
      new List<(int, int, Color32, F1MonsterHit)>();
  private readonly byte[] paintedMonsterDepths = new byte[PreviewWidth * PreviewHeight];

  private const string MonsterDeathCloudPath = "Assets/Art/Explosion/Death_Cloud_147x91.png";
  private const double MonsterDeathCloudTickSeconds = 0.183; // as CSBwin, until DOS footage

  private readonly F1MonsterHit[] f1MonsterHitPixels = new F1MonsterHit[PreviewWidth * PreviewHeight];
  private readonly Dictionary<(DosMonsterPlacementRow monster, int position), MonsterCloudAnchor>
      renderedMonsterCloudAnchors = new Dictionary<(DosMonsterPlacementRow, int), MonsterCloudAnchor>();
  private readonly List<MonsterDeathCloud> monsterDeathClouds = new List<MonsterDeathCloud>();

#if UNITY_EDITOR_WIN
  [DllImport("winmm.dll", EntryPoint = "PlaySoundW", CharSet = CharSet.Unicode, ExactSpelling = true)]
  [return: MarshalAs(UnmanagedType.Bool)]
  private static extern bool PlayWindowsWaveFile(string path, System.IntPtr module, uint flags);
#endif

  private bool TryGetStrictDosGeometry(out DosOrnamentGeometryResolver resolver)
  {
    resolver = null;
    string path = DosOrnamentGeometryResolver.ProjectDataPath(Application.dataPath);
    try
    {
      if (!File.Exists(path))
      {
        dosOrnamentGeometry = null;
        ReportStrictOrnamentMissing("Registry", "geometry asset", path);
        return false;
      }
      System.DateTime stamp = File.GetLastWriteTimeUtc(path);
      if (dosOrnamentGeometry == null || stamp != dosOrnamentGeometryWriteTime)
      {
        dosOrnamentGeometry = new DosOrnamentGeometryResolver(File.ReadAllBytes(path));
        dosOrnamentGeometryWriteTime = stamp;
      }
      resolver = dosOrnamentGeometry;
      return true;
    }
    catch (System.Exception ex)
    {
      dosOrnamentGeometry = null;
      ReportStrictOrnamentMissing("Registry", "geometry asset", path + ": " + ex.Message);
      return false;
    }
  }

  // Map the actual physical wall face to a standard DOS view index. Do not
  // reinterpret perpendicular corner faces as side views. Existing V17
  // visibility remains the authority for which wall surfaces were drawn.
  private bool TryGetStrictDosStandardView(WallOrnamentPlacement ornament, out int view)
  {
    view = -1;
    DungeonMap.GetForwardOffset(previewFacing, out int fx, out int fy);
    DungeonMap.GetRightOffset(previewFacing, out int rx, out int ry);
    int x = ornament.x, y = ornament.y;
    string face = ornament.wall;
    string forward = FacingName(previewFacing);
    string back = OppositeFacingName(previewFacing);
    string left = FacingName(TurnPreviewFacingLeft(previewFacing));
    string right = FacingName(TurnPreviewFacingRight(previewFacing));
    if (!ornament.wallTilePlacement)
    {
      if (string.Equals(face, forward, System.StringComparison.OrdinalIgnoreCase))
      { x += fx; y += fy; face = back; }
      else if (string.Equals(face, left, System.StringComparison.OrdinalIgnoreCase))
      { x -= rx; y -= ry; face = right; }
      else if (string.Equals(face, right, System.StringComparison.OrdinalIgnoreCase))
      { x += rx; y += ry; face = left; }
      else return false;
    }
    int dx = x - previewX, dy = y - previewY;
    int depth = dx * fx + dy * fy, lane = dx * rx + dy * ry;
    if (depth < 1 || depth > 3) return false;
    if (lane == 0 && string.Equals(face, back, System.StringComparison.OrdinalIgnoreCase))
      view = depth == 1 ? 14 : depth == 2 ? 10 : 5;
    else if (depth == 2 && (lane == -1 || lane == 1)
        && string.Equals(face, back, System.StringComparison.OrdinalIgnoreCase))
      view = lane == -1 ? 9 : 11;
    else if (depth == 3 && (lane == -1 || lane == 1)
        && string.Equals(face, back, System.StringComparison.OrdinalIgnoreCase))
      view = lane == -1 ? 4 : 6;
    else if (lane == -1 && string.Equals(face, right, System.StringComparison.OrdinalIgnoreCase))
      view = depth == 1 ? 12 : depth == 2 ? 7 : 2;
    else if (lane == 1 && string.Equals(face, left, System.StringComparison.OrdinalIgnoreCase))
      view = depth == 1 ? 13 : depth == 2 ? 8 : 3;
    else if (depth == 3 && lane == -2 && string.Equals(face, right, System.StringComparison.OrdinalIgnoreCase))
      view = 0;
    else if (depth == 3 && lane == 2 && string.Equals(face, left, System.StringComparison.OrdinalIgnoreCase))
      view = 1;
    return view >= 0;
  }

  // D23R: report real failures from the most recent preview composition,
  // independently of the automatic once-per-location Console suppression.
  private readonly List<string> dosCurrentOrnamentFailures = new List<string>();
  private string dosCurrentOrnamentGeometry = "";

  // Native portrait filenames explicitly registered from the supplied artwork.
  private static readonly Dictionary<string, string> StrictDosChampionPortraitFiles =
      new Dictionary<string, string>(System.StringComparer.Ordinal)
  {
    { "ALEX", "Alex.png" },
    { "AZIZI", "Azizi.png" },
    { "BORIS", "Boris.png" },
    { "CHANI", "Chani.png" },
    { "DAROOU", "Daroou.png" },
    { "ELIJA", "Elija.png" },
    { "GANDO", "Gando.png" },
    { "GOTHMOG", "Gothmog.png" },
    { "HALK", "Halk.png" },
    { "HAWK", "Hawk.png" },
    { "HISSSSA", "Hissssa.png" },
    { "IAIDO", "Iaido.png" },
    { "LEIF", "Leif.png" },
    { "LEYLA", "Leyla.png" },
    { "LINFLAS", "Linflas.png" },
    { "MOPHUS", "Mophus.png" },
    { "NABI", "Nabi.png" },
    { "SONJA", "Sonja.png" },
    { "STAMM", "Stamm.png" },
    { "SYRA", "Syra.png" },
    { "TIGGY", "Tiggy.png" },
    { "WUUF", "Wuuf.png" },
    { "WUTSE", "Wu_Tse.png" },
    { "ZED", "Zed.png" },
  };

  private static void ApplyDungeonViewportLightPalette(
      Color32[] pixels,
      int stage)
  {
    if (pixels == null || pixels.Length < PreviewWidth * PreviewHeight)
      return;

    int stageIndex = Mathf.Clamp(stage, 1, 6) - 1;
    if (stageIndex == 0)
      return;

    Color32[] brightPalette = DungeonViewportLightPalettes[0];
    Color32[] targetPalette = DungeonViewportLightPalettes[stageIndex];

    // The visible 224x136 dungeon view is screen X=0..223, Y=33..168.
    // Texture2D/preview-buffer Y uses a bottom-left origin, so that becomes
    // framebuffer Y=31..166 inclusive.
    const int dungeonScreenTop = 33;
    int minY = Mathf.Max(
        0,
        PreviewHeight - dungeonScreenTop - DungeonViewportHeight);
    int maxYExclusive = Mathf.Min(
        PreviewHeight,
        minY + DungeonViewportHeight);
    int maxX = Mathf.Min(DungeonViewportWidth, PreviewWidth);

    for (int y = minY; y < maxYExclusive; y++)
    {
      int row = y * PreviewWidth;
      for (int x = 0; x < maxX; x++)
      {
        int pixelOffset = row + x;
        Color32 source = pixels[pixelOffset];

        if (source.a == 0
            || (source.r == 255 && source.g == 0 && source.b == 255))
          continue;

        // The original renderer kept a 4-bit colour index and changed only
        // the active 16-colour viewport palette. Our Unity framebuffer is
        // RGBA, so recover the most likely Stage-1 DM palette index first,
        // then emit the colour at the same index from the requested stage.
        // Nearest-colour matching is intentional: screenshot-derived PNGs
        // and converted Atari colours can differ by one RGB quantisation step.
        int bestPaletteIndex = 0;
        int bestDistance = int.MaxValue;
        for (int paletteIndex = 0; paletteIndex < 16; paletteIndex++)
        {
          Color32 candidate = brightPalette[paletteIndex];
          int dr = source.r - candidate.r;
          int dg = source.g - candidate.g;
          int db = source.b - candidate.b;
          int distance = dr * dr + dg * dg + db * db;
          if (distance >= bestDistance)
            continue;

          bestDistance = distance;
          bestPaletteIndex = paletteIndex;
          if (distance == 0)
            break;
        }

        Color32 mapped = targetPalette[bestPaletteIndex];
        mapped.a = source.a;
        pixels[pixelOffset] = mapped;
      }
    }
  }

  private static string lastEditModeViewportLogMessage;
  private static int lastEditLoggedPoseX = int.MinValue;
  private static int lastEditLoggedPoseY = int.MinValue;
  private static DungeonFacing lastEditLoggedPoseFacing =
      (DungeonFacing)(-1);

  /// <summary>
  /// Allow the current Edit Mode POS/wall line to log again after an
  /// external Console clear (e.g. returning from Play Mode).
  /// </summary>
  public static void ResetEditModeViewportLogCache()
  {
    lastEditModeViewportLogMessage = null;
    lastEditLoggedPoseX = int.MinValue;
    lastEditLoggedPoseY = int.MinValue;
    lastEditLoggedPoseFacing = (DungeonFacing)(-1);
  }

  /// <summary>
  /// Console POS/wall line for Edit Mode (same FormatConsoleLine as Play).
  /// Uses live preview pose and Enabled layout pieces. Deduped until cache reset.
  /// Pose key (X/Y/Facing) always refreshes even when wall lists match.
  /// </summary>
  internal void LogCurrentViewportStateToConsole()
  {
    if (layout == null)
      return;

    List<ViewportWallDebugEntry> walls =
        new List<ViewportWallDebugEntry>(12);
    ViewportWallDebugText.CollectEnabledFromLayout(layout, walls);

    string message = ViewportWallDebugText.FormatConsoleLine(
        previewX,
        previewY,
        previewFacing,
        walls
    );

    bool poseChanged =
        previewX != lastEditLoggedPoseX
        || previewY != lastEditLoggedPoseY
        || previewFacing != lastEditLoggedPoseFacing;

    if (!poseChanged && message == lastEditModeViewportLogMessage)
      return;

    lastEditLoggedPoseX = previewX;
    lastEditLoggedPoseY = previewY;
    lastEditLoggedPoseFacing = previewFacing;
    lastEditModeViewportLogMessage = message;
  }

  private static DungeonBitmapFont FindEditModeBitmapFont()
  {
    DungeonBitmapFont[] fonts =
        Resources.FindObjectsOfTypeAll<DungeonBitmapFont>();

    for (int i = 0; i < fonts.Length; i++)
    {
      DungeonBitmapFont font = fonts[i];
      if (font == null)
        continue;

      if (font.AlphabetGrid == null)
        continue;

      if (EditorUtility.IsPersistent(font))
        continue;

      if (!font.gameObject.scene.IsValid() || !font.gameObject.scene.isLoaded)
        continue;

      return font;
    }

    return null;
  }


  private Texture2D GetRight2STexture()
  {
    if (right2SSourceTexture == null)
    {
      // First use the actual RightS3 ViewEdit piece if it already has a real
      // DungeonGraphicType assigned.  Older layout assets may still carry the
      // source under RightS2 / Right2S naming.
      ViewportPiece rightS3Piece = FindLayoutPieceByName("RightS3")
          ?? FindLayoutPieceByName("RightS2")
          ?? FindLayoutPieceByName("Right2S");
      if (rightS3Piece != null
          && rightS3Piece.Graphic != DungeonGraphicType.None
          && graphics != null)
      {
        right2SSourceTexture = graphics.GetTexture(rightS3Piece.Graphic);
      }

      // The right S3 source has existed under more than one filename during
      // extraction/authoring.  Try the known spellings before doing a broader
      // texture-name search.  This is preview-only and does not modify assets.
      if (right2SSourceTexture == null)
      {
        string[] knownPaths =
        {
          "Assets/Art/Walls/Right2S.png",
          "Assets/Art/Walls/Right 2S.png",
          "Assets/Art/Walls/RightS2.png",
          "Assets/Art/Walls/Right S2.png",
          "Assets/Art/Walls/RightS3.png",
          "Assets/Art/Walls/Right S3.png",
          "Assets/Art/Walls/Right3S.png",
          "Assets/Art/Walls/Right 3S.png"
        };

        for (int i = 0; i < knownPaths.Length; i++)
        {
          right2SSourceTexture =
              AssetDatabase.LoadAssetAtPath<Texture2D>(knownPaths[i]);
          if (right2SSourceTexture != null)
            break;
        }
      }

      if (right2SSourceTexture == null)
      {
        string[] guids = AssetDatabase.FindAssets(
            "t:Texture2D",
            new[] { "Assets/Art/Walls" });
        for (int i = 0; i < guids.Length; i++)
        {
          string candidatePath = AssetDatabase.GUIDToAssetPath(guids[i]);
          Texture2D candidate =
              AssetDatabase.LoadAssetAtPath<Texture2D>(candidatePath);
          if (candidate == null)
            continue;

          string normalizedName = (candidate.name ?? string.Empty)
              .Replace(" ", string.Empty)
              .Replace("_", string.Empty)
              .Replace("-", string.Empty);

          bool isRightS3Source =
              string.Equals(normalizedName, "Right2S", System.StringComparison.OrdinalIgnoreCase)
              || string.Equals(normalizedName, "RightS2", System.StringComparison.OrdinalIgnoreCase)
              || string.Equals(normalizedName, "RightS3", System.StringComparison.OrdinalIgnoreCase)
              || string.Equals(normalizedName, "Right3S", System.StringComparison.OrdinalIgnoreCase);
          if (!isRightS3Source)
            continue;

          right2SSourceTexture = candidate;
          break;
        }
      }
    }

    if (right2SSourceTexture == null)
      return null;

    if (right2SSourceTexture.isReadable)
      return right2SSourceTexture;

    if (cachedRight2SReadableCopy != null)
      return cachedRight2SReadableCopy;

    // Preview blitting uses GetPixels32().  If Unity imported the right S3
    // source as non-readable, load a temporary CPU-readable copy from the
    // exact asset path.  This does not modify the texture importer or asset.
    string assetPath = AssetDatabase.GetAssetPath(right2SSourceTexture);
    if (string.IsNullOrEmpty(assetPath))
      return null;

    string projectRoot = Path.GetDirectoryName(Application.dataPath);
    string absolutePath = string.IsNullOrEmpty(projectRoot)
        ? assetPath
        : Path.Combine(projectRoot, assetPath);

    if (!File.Exists(absolutePath))
      return null;

    byte[] pngBytes = File.ReadAllBytes(absolutePath);
    Texture2D readableCopy =
        new Texture2D(2, 2, TextureFormat.RGBA32, false);
    readableCopy.name = "RightS3_ReadablePreview";
    readableCopy.filterMode = FilterMode.Point;
    readableCopy.wrapMode = TextureWrapMode.Clamp;
    readableCopy.hideFlags = HideFlags.HideAndDontSave;

    if (!readableCopy.LoadImage(pngBytes, false))
    {
      DestroyImmediate(readableCopy);
      return null;
    }

    cachedRight2SReadableCopy = readableCopy;
    return cachedRight2SReadableCopy;
  }


  // The door artwork has one canonical physical path. Do not search old
  // Walls paths or silently substitute another image.
  private static readonly HashSet<string> DoorArtworkDiagnostics =
      new HashSet<string>(System.StringComparer.Ordinal);

  // A successful ViewEdit persistence write must carry a fresh filesystem
  // modification time. UTC is stored by the filesystem; Windows displays
  // it in the machine's local time zone (Europe/Berlin on the project PC).
  private static void WriteViewEditTextWithTimestamp(string path, string contents)
  {
    File.WriteAllText(path, contents);
    File.SetLastWriteTimeUtc(path, System.DateTime.UtcNow);
  }

  private const string OrnamentOffsetsJsonPath = "Assets/Editor/OrnamentCalibration.json";

  private static string NormaliseFeatureTypeName(string type)
  {
    if (string.Equals(
            type,
            "WallGrate",
            System.StringComparison.OrdinalIgnoreCase))
      return "Grate";

    // The placement database uses AltarOfVi, while the live altar renderers
    // use ViAltar as their canonical type name. Normalise the database name
    // here so D1/D2/D3 all see the same type.
    if (string.Equals(
            type,
            "AltarOfVi",
            System.StringComparison.OrdinalIgnoreCase))
      return "ViAltar";

    return type;
  }

  private static string NormaliseFeatureFaceName(string face)
  {
    if (string.IsNullOrEmpty(face))
      return null;

    switch (char.ToUpperInvariant(face[0]))
    {
      case 'N': return "North";
      case 'E': return "East";
      case 'S': return "South";
      case 'W': return "West";
      default: return null;
    }
  }

  // The currently displayed item rows share one caption column. Recompute
  // when the map pose changes; never pin it to a particular item (Waterskin).
  private float viewEditItemCaptionMaxWidth;
  private float viewEditYellowNameMaxWidth;
  private int viewEditItemCaptionPoseX = int.MinValue;
  private int viewEditItemCaptionPoseY = int.MinValue;
  private int viewEditItemCaptionPoseLevel = int.MinValue;
  private DungeonFacing viewEditItemCaptionPoseFacing;

  // A front mirror is stored on the wall face that points back at the party.
  // From 10,5 South, ZED at (10,6) is stored North, and ViewEdit shows South.
  // ViewEdit champion coordinates describe the party position from which
  // the mirror/champion is directly ahead at F1, not the map tile that
  // stores the mirror wall face. Example: a North-facing mirror stored at
  // (10,6) is viewed from party position (10,5), facing South.
  private bool IsMapCellInCurrentFeatureCone(int mapX, int mapY)
  {
    DungeonMap.GetForwardOffset(
        previewFacing,
        out int forwardX,
        out int forwardY);
    DungeonMap.GetRightOffset(
        previewFacing,
        out int rightX,
        out int rightY);

    int dx = mapX - previewX;
    int dy = mapY - previewY;
    int depth = dx * forwardX + dy * forwardY;
    int lane = dx * rightX + dy * rightY;

    // ViewEdit's current wall renderer reaches through D3 and also uses the
    // immediate left/right F0 cells. Keep the feature checklist to that same
    // local neighbourhood; exact rendering/occlusion remains owned by each
    // feature renderer.
    if (depth < 0 || depth > 3)
      return false;

    int maxLane = depth == 0 ? 1 : depth;
    return Mathf.Abs(lane) <= Mathf.Max(1, maxLane);
  }

  // DOS wall-pixel calibration behind REBIRTH at the verified F1 pose.
  // Dots preserve the wall. The other entries are grayscale palette indices.
  private static readonly string[] AltarInscriptionMortarRows =
  {
    "2.22", "...D", "...D", "....", "...D", "...D", "D..D", "F..D", "...D",
    "..D2", "..DD", ".DD2", ".DD.", ".DDD", "DDDD", ".DD2", "..D2", "..2D",
    ".DDD", "DDDD", "DDDD", "F2D2", "22DD", ".DDD", "DDDD", "..22"
  };

  // Save relative offsets only. Never replace a failed read with an empty store.
  private static bool SaveStrictDosOffset(string key, Vector2Int value, bool? doorTopMirror = null)
  {
    if (!TryReadOrnamentOffsets(out OrnamentCalibrationJsonStore data)) return false;
    string temporary = OrnamentOffsetsJsonPath + "." + System.Guid.NewGuid().ToString("N") + ".tmp";
    try
    {
      OrnamentPlacementOffsetEntry existing = null;
      foreach (var entry in data.offsets)
      {
        if (entry == null || !string.Equals(entry.key, key, System.StringComparison.OrdinalIgnoreCase)) continue;
        if (existing != null) throw new System.IO.InvalidDataException("Duplicate calibration key " + key);
        existing = entry;
      }
      if (existing == null)
      {
        existing = new OrnamentPlacementOffsetEntry { key = key };
        data.offsets.Add(existing);
      }
      existing.dx = value.x;
      existing.dy = value.y;
      if (doorTopMirror.HasValue) existing.doorTopMirror = doorTopMirror.Value;
      File.WriteAllText(temporary, JsonUtility.ToJson(data, true) + "\n");
      File.Replace(temporary, OrnamentOffsetsJsonPath, null);
      return true;
    }
    catch (System.Exception ex)
    {
      LogMissingArtworkCyan("ViewEdit: cannot save ornament offset " + key + ": " + ex.Message);
      return false;
    }
    finally
    {
      try { if (File.Exists(temporary)) File.Delete(temporary); }
      catch (System.Exception ex) { LogMissingArtworkCyan("ViewEdit: temporary calibration cleanup: " + ex.Message); }
    }
  }

  internal const string TeleportHazePath = "Assets/Art/Effects/Teleport_Haze_32x32.png";
  // CSBwin Normal speed redraws the dungeon after 15 vertical blanks of 17 ms.
  private const double TeleportHazeTickSeconds = 15 * 0.017;
  private bool teleportHazeVisible;
  private int drawnTeleportHazeTick = -1;
  private uint teleportHazeRandomState = 12345;
  private int teleportHazeWrapVariation;
  private int teleportHazeStartBlock;

  // Width of each opaque row in the DOS S0 side mask, Graphic 75.
  private static readonly byte[] TeleportHazeSideMaskWidths =
  {
    12, 14, 16, 19, 22, 24, 27, 30, 32, 33, 33, 33, 33, 33, 33, 33, 33,
    33, 33, 33, 33, 33, 33, 33, 33, 33, 33, 33, 33, 33, 33, 33, 33, 33,
    33, 33, 33, 33, 33, 33, 33, 33, 33, 33, 33, 33, 33, 33, 33, 33, 33,
    33, 33, 33, 33, 33, 33, 33, 33, 33, 33, 33, 33, 33, 33, 33, 33, 33,
    33, 33, 33, 33, 33, 33, 33, 33, 33, 33, 33, 33, 33, 33, 33, 33, 33,
    33, 33, 33, 33, 33, 33, 33, 33, 33, 33, 33, 33, 33, 33, 33, 33, 33,
    33, 33, 33, 33, 33, 33, 33, 33, 33, 33, 33, 33, 33, 33, 33, 33, 33,
    32, 31, 30, 29, 28, 27, 26, 25, 24, 23, 22, 21, 20, 19, 18, 17, 16,
  };

  // The source array is immutable. Runtime transfers retain the same instance
  // instead of deleting/recreating a static map entry.
  private readonly HashSet<string> previewPickedFloorItemIds = new HashSet<string>();
  private readonly Dictionary<string, FloorItemPlacement> previewMovedFloorItems =
      new Dictionary<string, FloorItemPlacement>();
  // Explicit insertion order: dictionary enumeration order is not gameplay order.
  // Source map items precede moved items; moved items keep their insertion order.
  private readonly List<string> previewMovedFloorItemOrder = new List<string>();
  private string previewHeldFloorItemId;
  private FloorItemPlacement previewHeldFloorItem;
  // Set only after a successful click transfer; a stale record is not a held cursor.
  private bool previewFloorPickupCompleted;

  // Explicit once-per-failure diagnostics: missing/moved floor-item assets must
  // never disappear silently or be replaced by an unrelated fallback sprite.
  private readonly HashSet<string> loggedFloorItemTextureErrors =
      new HashSet<string>(System.StringComparer.Ordinal);

  // Non-fatal missing/wrong-sized/unreadable artwork remains visible in cyan.
  // All original validity checks and no-fallback returns stay unchanged.
  private static void LogMissingArtworkCyan(string message)
  {
    Debug.Log("<color=cyan>" + message + "</color>");
  }

  // Strict ornament rendering: one cyan message for each unavailable native
  // source or missing verified geometry; never substitute a legacy bitmap.
  private static readonly HashSet<string> StrictOrnamentMissingDiagnostics =
      new HashSet<string>(System.StringComparer.Ordinal);

  private const string ItemArtworkRegistryPath =
      "Assets/Editor/ItemArtworkRegistry.json";

  // External replacements of the artwork registry do not recompile C#.
  // Detect them while ViewEdit is open and force Unity to import the JSON.
  private System.DateTime lastGroundRegistryWriteUtc = System.DateTime.MinValue;
  private long lastGroundRegistrySize = -1;
  // Content check also catches external ZIP replacements that retain timestamp and size.
  private string lastGroundRegistryContents;
  private double nextGroundRegistryCheckTime;

  // DOS-native per-zone calibration offsets.
  private const string NativeDosFloorCalibrationPrefix = "DOS_NATIVE_OFFSET_";
  private const string FloorProjectionCalibrationPath =
      "Assets/Editor/FloorItemRenderingCalibration.json";
  private readonly Dictionary<string, FloorProjectionCalibrationEntry> floorProjectionDrafts =
      new Dictionary<string, FloorProjectionCalibrationEntry>(System.StringComparer.Ordinal);

  // Original DOS FIRES DS:2D52 floor distance remap.
  private static readonly int[] DosFloorFarPalette =
      { 0, 12, 1, 3, 4, 3, 0, 6, 3, 9, 10, 11, 0, 2, 14, 13 };

  // Original DOS FIRES DS:2D62 floor distance remap.
  private static readonly int[] DosFloorMediumPalette =
      { 0, 1, 2, 3, 4, 3, 6, 7, 5, 9, 10, 11, 12, 13, 14, 15 };
  private bool useCustomFloorDepthPalette;
  private CustomFloorDepthPaletteData customFloorDepthPalette;

  private bool showCustomFloorPaletteEditor;
  private int customFloorPaletteBand;
  private int customFloorPaletteSource = 4;
  private bool customFloorPaletteDirty;
  // The crop is the visible sprite footprint, not the padded source dimensions.
  // D23C: shared native artwork inspection, separate from scene composition.
  private Texture2D featureArtworkInspection, pendingFeatureArtworkSource;
  private string featureArtworkCaption, pendingFeatureArtworkCaption;
  private bool pendingFeatureArtworkMirror, pendingFeatureArtworkClose, pendingFeatureOpaqueOnly;
  private int pendingFeatureTopClip, pendingFeatureBottomClip;
  private int featureInspectionLevel, featureInspectionX, featureInspectionY;
  private DungeonFacing featureInspectionFacing;
  private Rect featureArtworkInspectionScreenRect;
  private bool featureArtworkInspectionRectValid;
  private Texture2D floorArtworkInspection;
  private string floorArtworkInspectionKey;
  private FloorItemPlacement pendingFloorArtworkInspection;
  private string pendingFloorArtworkInspectionKey;
  private bool pendingFloorArtworkClose;
  private string floorArtworkInspectionStatus;
  private string floorTrace;
  private Color32[] floorTraceAfter;
  private List<int> floorTraceIndices;
  private Rect floorArtworkInspectionScreenRect;
  private bool floorArtworkInspectionRectValid;
#if UNITY_EDITOR_WIN
  [DllImport("user32.dll", EntryPoint = "GetActiveWindow")] private static extern System.IntPtr FloorClipboardActiveWindow();
  [DllImport("user32.dll", EntryPoint = "GetForegroundWindow")] private static extern System.IntPtr FloorClipboardForegroundWindow();
  [DllImport("user32.dll", EntryPoint = "GetWindowThreadProcessId")] private static extern uint FloorClipboardWindowProcess(System.IntPtr window, out uint processId);
  [DllImport("user32.dll", EntryPoint = "OpenClipboard")] private static extern bool FloorClipboardOpen(System.IntPtr owner);
  [DllImport("user32.dll", EntryPoint = "CloseClipboard")] private static extern bool FloorClipboardClose();
  [DllImport("user32.dll", EntryPoint = "EmptyClipboard")] private static extern bool FloorClipboardEmpty();
  [DllImport("user32.dll", EntryPoint = "SetClipboardData")] private static extern System.IntPtr FloorClipboardSet(uint format, System.IntPtr data);
  [DllImport("kernel32.dll", EntryPoint = "GlobalAlloc")] private static extern System.IntPtr FloorClipboardAlloc(uint flags, System.UIntPtr bytes);
  [DllImport("kernel32.dll", EntryPoint = "GlobalLock")] private static extern System.IntPtr FloorClipboardLock(System.IntPtr memory);
  [DllImport("kernel32.dll", EntryPoint = "GlobalUnlock")] private static extern bool FloorClipboardUnlock(System.IntPtr memory);
  [DllImport("kernel32.dll", EntryPoint = "GlobalFree")] private static extern System.IntPtr FloorClipboardFree(System.IntPtr memory);
  private static bool CopyFloorInspectionBitmap(Texture2D texture)
  {
    // CF_DIB, 24-bit BGR, bottom-up rows with 4-byte alignment.
    int w = texture.width, h = texture.height, stride = (w * 3 + 3) & ~3;
    byte[] bytes = new byte[40 + stride * h];
    using (var stream = new MemoryStream(bytes))
    using (var writer = new BinaryWriter(stream))
    {
      writer.Write(40); writer.Write(w); writer.Write(h);
      writer.Write((ushort)1); writer.Write((ushort)24);
      writer.Write(0); writer.Write(stride * h);
    }
    Color32[] pixels = texture.GetPixels32();
    for (int y = 0; y < h; y++)
      for (int x = 0; x < w; x++)
      {
        Color32 c = pixels[y * w + x]; int i = 40 + y * stride + x * 3;
        bytes[i] = c.b; bytes[i + 1] = c.g; bytes[i + 2] = c.r;
      }
    System.IntPtr mem = FloorClipboardAlloc(2, new System.UIntPtr((uint)bytes.Length));
    if (mem == System.IntPtr.Zero) return false;
    try
    {
      System.IntPtr ptr = FloorClipboardLock(mem);
      if (ptr == System.IntPtr.Zero) return false;
      try { Marshal.Copy(bytes, 0, ptr, bytes.Length); }
      finally { FloorClipboardUnlock(mem); }
      // A real owner window is needed when EmptyClipboard assigns ownership.
      System.IntPtr owner = FloorClipboardActiveWindow();
      using (var process = System.Diagnostics.Process.GetCurrentProcess())
      {
        if (owner == System.IntPtr.Zero)
        {
          System.IntPtr foreground = FloorClipboardForegroundWindow();
          if (foreground != System.IntPtr.Zero &&
              FloorClipboardWindowProcess(foreground, out uint pid) != 0 && pid == (uint)process.Id)
            owner = foreground;
        }
        if (owner == System.IntPtr.Zero) owner = process.MainWindowHandle;
      }
      if (owner == System.IntPtr.Zero || !FloorClipboardOpen(owner)) return false;
      try
      {
        if (!FloorClipboardEmpty() || FloorClipboardSet(8, mem) == System.IntPtr.Zero) return false;
        mem = System.IntPtr.Zero; // Windows owns the memory after success.
        return true;
      }
      finally { FloorClipboardClose(); }
    }
    finally { if (mem != System.IntPtr.Zero) FloorClipboardFree(mem); }
  }
#endif

  private void DrawFloorItemRows()
  {
    EnsurePreviewMiniMapLoaded();
    if (previewMiniMap == null)
      return;

    FloorItemPlacement[] items = GetCurrentFloorItems();
    for (int i = 0; i < items.Length; i++)
    {
      FloorItemPlacement item = items[i];
      if (!TryProjectFloorItem(item, out FloorItemDepth depth, out bool isRight))
        continue;




      string key = GetFloorItemFeatureKey(item);
      EditorGUILayout.BeginHorizontal(GUILayout.ExpandWidth(false));

      string depthLabel = GetViewEditFloorItemDistance(item);
      // One compact ViewEdit line per pickable item: name, Set, X, Y, Apply.
      // Map coordinates and the redundant second calibration line are omitted.
      GUIStyle pickableLabelStyle = new GUIStyle(EditorStyles.boldLabel);
      pickableLabelStyle.normal.textColor = Color.green;
      pickableLabelStyle.hover.textColor = Color.green;
      pickableLabelStyle.clipping = TextClipping.Clip;
      // Show the descriptive item text in the requested order:
      // item name [distance] [left/right] [direction].
      string floorItemCaption = item.type + " " + depthLabel + " "
          + (isRight ? "R" : "L") + " " + item.cell;
      // Keep Set immediately after each item caption, regardless of item type.
      float floorItemCaptionWidth = GetViewEditItemCaptionWidth(pickableLabelStyle, floorItemCaption);
      bool inspectFloorItem = GUILayout.Button(floorItemCaption, pickableLabelStyle,
          GUILayout.Width(floorItemCaptionWidth));
      if (Event.current.type == EventType.Repaint)
        EditorGUIUtility.AddCursorRect(GUILayoutUtility.GetLastRect(), MouseCursor.Link);

      bool enabledBefore = IsPreviewFeatureEnabled(key);
      bool enabledAfter = DrawCompactMouseOnlyToggle("Set", enabledBefore, false);
      if (IsNativeDosFloorItem(item))
      {
        if (!item.inWallRecess)
        {
          try
          {
            DrawNativeDosFloorCalibration(item);
          }
          catch (System.Exception ex) { ReportFloorItemTextureProblem(item.type, ItemArtworkRegistryPath, ex.Message); }
        }
      }
      else GUILayout.Label("Missing Registration " + item.type.Trim().Replace(' ', '_')
          + "_F1_WxH.png", EditorStyles.miniLabel);
      EditorGUILayout.EndHorizontal();

      if (inspectFloorItem)
      {
        pendingFloorArtworkInspection = item;
        pendingFloorArtworkInspectionKey = FloorArtworkInspectionKey(item);
        Repaint();
      }
      DrawFloorArtworkInspection(item);

      if (enabledAfter != enabledBefore)
      {
        SetPreviewFeatureEnabled(key, enabledAfter);
        previewEnabledChangedThisFrame = true;
        RefreshEditModePreview();
        RepaintGameViews();
        Repaint();
      }
    }
  }














  // Original Dungeon Master wall-ornament distance colour maps recovered
  // from the wall-decoration data. These maps are shared by the generic
  // wall-ornament renderer; the ornament's coordinate set supplies the target
  // rectangle, while the depth selects Medium (F2) or Far (F3).
  // Stored values 0,10,20,...150 become final 4-bit palette indices / 10.
  private static readonly byte[] WallOrnamentMediumColorMap =
  {
    0, 12, 1, 3,
    4, 3, 6, 7,
    5, 9, 10, 11,
    0, 2, 14, 13
  };

  private static readonly byte[] WallOrnamentFarColorMap =
  {
    0, 0, 12, 3,
    4, 3, 0, 6,
    3, 9, 10, 11,
    0, 1, 0, 2
  };

  private static int DosSixBitSample(int step, int destinationIndex, int sourceSize)
  {
    return Mathf.Clamp((int)(((long)(step >> 1) + (long)destinationIndex * step) >> 6), 0, sourceSize - 1);
  }

  /// <summary>
  /// The far-distance map turns a few gray samples on the top edge black.
  /// Those pixels should keep the colour of the other pixels on that row.
  /// A fully black top row is cleared so the wall colour shows through.
  /// </summary>




  /// <summary>
  /// Recover exact original DM palette indices whenever the RGBA source pixel
  /// matches a known stage-1 palette colour. This is shared by generated wall
  /// ornaments; nearest-colour matching is only a fallback for unexpected RGBs.
  /// </summary>
  private static int FindExactDmPaletteIndexOrNearest(
      Color32 source,
      Color32[] palette)
  {
    if (TryGetExactDmPaletteIndex(source, out int exactPaletteIndex))
      return exactPaletteIndex;

    return FindNearestDmPaletteIndexFallback(source, palette);
  }

  private static bool TryGetExactDmPaletteIndex(
      Color32 source,
      out int paletteIndex)
  {
    // Ignore alpha for the source-palette lookup. Imported textures may carry
    // alpha 254 on some opaque pixels, but their RGB still identifies the
    // exact original DM palette colour.
    int rgb = (source.r << 16) | (source.g << 8) | source.b;
    switch (rgb)
    {
      case (0 << 16) | (0 << 8) | 0:
        paletteIndex = 0;
        return true;
      case (109 << 16) | (109 << 8) | 109:
        paletteIndex = 1;
        return true;
      case (146 << 16) | (146 << 8) | 146:
        paletteIndex = 2;
        return true;
      case (0 << 16) | (146 << 8) | 0:
        paletteIndex = 6;
        return true;
      case (0 << 16) | (219 << 8) | 0:
        paletteIndex = 7;
        return true;
      case (255 << 16) | (0 << 8) | 0:
        paletteIndex = 8;
        return true;
      case (219 << 16) | (146 << 8) | 109:
        paletteIndex = 10;
        return true;
      case (255 << 16) | (255 << 8) | 0:
        paletteIndex = 11;
        return true;
      case (73 << 16) | (73 << 8) | 73:
        paletteIndex = 12;
        return true;
      case (182 << 16) | (182 << 8) | 182:
        paletteIndex = 13;
        return true;
      case (255 << 16) | (255 << 8) | 255:
        paletteIndex = 15;
        return true;
      default:
        paletteIndex = 0;
        return false;
    }
  }

  private static int FindNearestDmPaletteIndexFallback(
      Color32 source,
      Color32[] palette)
  {
    int bestPaletteIndex = 0;
    int bestDistance = int.MaxValue;

    for (int paletteIndex = 0; paletteIndex < 16; paletteIndex++)
    {
      Color32 candidate = palette[paletteIndex];
      int dr = source.r - candidate.r;
      int dg = source.g - candidate.g;
      int db = source.b - candidate.b;
      int distance = dr * dr + dg * dg + db * db;
      if (distance >= bestDistance)
        continue;

      bestDistance = distance;
      bestPaletteIndex = paletteIndex;
      if (distance == 0)
        break;
    }

    return bestPaletteIndex;
  }






















  // Holder state is independent of viewing distance and facing. Only an
  // original full fixture can own a torch; pickup/return uses rendered F1
  // bounds and preserves the existing holder-derived item identity.
  private readonly HashSet<string> previewRemovedTorchHolderKeys =
      new HashSet<string>();
  private string previewHeldTorchId;
  private Texture2D previewHeldTorchCursor;
  // Location changes, not identity changes. A torch on the floor keeps its
  // original holder-derived ID, and the holder remains empty.
  private readonly Dictionary<string, DroppedTorch> previewDroppedTorches =
      new Dictionary<string, DroppedTorch>();
  // Explicit drop/landing order: the last torch added to a floor pile is
  // the first one picked up. Do not rely on Dictionary iteration order.
  private readonly List<string> previewDroppedTorchOrder = new List<string>();
  private Texture2D previewHeldFloorItemCursor;


  // Diagnostic of the ACTUAL flying sprite rectangle, after the chosen flight
  // projection. Floor graphics are not affected.
  private const string UnityThrowTraceFileName = "Unity_DOS_Flight_Trace.csv";

  // Hero-independent CSBwin missile movement experiment.
  // Strength, mastery, item weight and random launch power are deliberately deferred.
  private const int TestThrowInitialRange = 44; // Apple trace reference, not an item property.
  private const int TestThrowDecay = 10;         // Test value, not champion-derived.
  private readonly List<SuspendedThrownItem> suspendedThrownItems =
      new List<SuspendedThrownItem>();
  private readonly List<GenericThrowInFlight> genericThrowsInFlight =
      new List<GenericThrowInFlight>();

  // Editor repaint is asynchronous. Queue sound at the next editor update,
  // alongside the first release-frame presentation; do not delay it by an
  // arbitrary number of milliseconds. The release sprite is already active.
  private int pendingReleaseFrameThrowSounds;

  // Experimental DOS/FTL visual projection for APPLE FLIGHT ONLY.
  // Stable visible-pixel rectangles measured from the native 320x200 DOSBox
  // recording. Simulation stages 0..5 display the six observed positions;
  // stage 0 is the initial release image and stage 5 is the final image.
  // This NEVER changes map coordinates, collisions, timing, or floor placement.
  // The last two DOS stages have the SAME 6x5 observed silhouette, but
  // the sixth is 3 pixels farther left and 1 pixel lower (right-hand throw).
  // The first stable right-hand stage has visible center (155.5, 75).
  // Each later center is on the SAME line toward the configurable vanishing
  // point, with perspective progress tied to relative visible sprite width.
  // Preserve this projection for stages 0..4; the sixth has its own
  // measured small translation, mirrored horizontally for left-side throws.
  private static readonly int[] DosAppleFlightW = { 15, 13, 10, 8, 6, 6 };
  private static readonly int[] DosAppleFlightH = { 12, 10, 7, 6, 5, 5 };
  private const float DosAppleStartCenterX = 155.5f;
  private const float DosAppleStartCenterY = 75.0f;

  // Crop transparent borders for the measured DOS flying-sprite experiment only.
  private static bool TryGetFlyingVisiblePixels(Color32[] pixels, int width, int height,
      out RectInt bounds)
  {
    int minX = width, minY = height, maxX = -1, maxY = -1;
    for (int y = 0; y < height; y++)
      for (int x = 0; x < width; x++)
        if (pixels[y * width + x].a != 0)
        {
          if (x < minX) minX = x;
          if (x > maxX) maxX = x;
          if (y < minY) minY = y;
          if (y > maxY) maxY = y;
        }
    bounds = maxX < minX ? new RectInt() :
        new RectInt(minX, minY, maxX - minX + 1, maxY - minY + 1);
    return maxX >= minX;
  }

  // ZOKATHRA spell flight (owner 2026-12-14): DOS object scales per square of
  // distance on the measured Apple path. Not compared with DOS.
  private static readonly int[] ZokathraFlightScales = { 32, 27, 21, 18, 14, 12 };

  private bool TryGetZokathraFlightRect(SuspendedThrownItem item, out Rect rect)
  {
    rect = new Rect();
    if (item.flightStage < 0 || item.texture == null) return false;
    int squaresAhead = Mathf.Min((item.flightStage + 1) / 2,
        ZokathraFlightScales.Length - 1);
    float scale = ZokathraFlightScales[squaresAhead] / 32f;
    int width = Mathf.RoundToInt(item.texture.width * scale);
    int height = Mathf.RoundToInt(item.texture.height * scale);
    float centerX = DosAppleVanishingX + (DosAppleStartCenterX - DosAppleVanishingX) * scale;
    float centerY = DosAppleVanishingY + (DosAppleStartCenterY - DosAppleVanishingY) * scale;
    if (!item.right) centerX = 224f - centerX;
    rect = new Rect(Mathf.RoundToInt(centerX - width * 0.5f),
        Mathf.RoundToInt(centerY - height * 0.5f), width, height);
    return true;
  }

  // Only measured DOS projectile projection is permitted (ZOKATHRA: owner request).
  private bool TryGetActiveFlyingRect(SuspendedThrownItem item, out Rect rect)
  {
    if (item != null && previewItemInstances.TryGetValue(item.id,
        out ItemInstance instance) && instance != null
        && string.Equals(instance.ItemType, "Apple",
            System.StringComparison.OrdinalIgnoreCase))
      return TryGetDosAppleFlightRect(item, out rect);
    if (item != null && ItemSlotRules.IsNeverStorable(item.itemType))
      return TryGetZokathraFlightRect(item, out rect);
    // Every other thrown item (boulder, rock, ...): its visible sprite follows the
    // measured Apple path, scaled by the Apple's per-stage width ratio.
    return TryGetGenericFlightRect(item, out rect);
  }

  private bool TryGetGenericFlightRect(SuspendedThrownItem item, out Rect rect)
  {
    rect = new Rect();
    if (item == null || item.flightStage < 0 || item.texture == null
        || !item.texture.isReadable) return false;
    Texture2D tex = item.texture;
    if (!TryGetFlyingVisiblePixels(tex.GetPixels32(), tex.width, tex.height,
        out RectInt vis)) return false;
    int stage = Mathf.Clamp(item.flightStage, 0, DosAppleFlightW.Length - 1);
    float scale = DosAppleFlightW[stage] / (float)DosAppleFlightW[0];
    int width = Mathf.Max(1, Mathf.RoundToInt(vis.width * scale));
    int height = Mathf.Max(1, Mathf.RoundToInt(vis.height * scale));
    // Measured DOS sizes from Assets/Data/ThrowRanges.json override the Apple ratio.
    if (TryGetThrowBehavior(item.itemType, out ThrowRangeRow row)
        && row.flightWidths != null && row.flightWidths.Length > 0
        && row.flightWidths[0] > 0)
    {
      int last = row.flightWidths.Length - 1;
      int s = Mathf.Min(item.flightStage, last);
      scale = row.flightWidths[s] / (float)row.flightWidths[0];
      width = Mathf.Max(1, row.flightWidths[s]);
      height = row.flightHeights != null && row.flightHeights.Length > 0
          ? Mathf.Max(1, row.flightHeights[Mathf.Min(s, row.flightHeights.Length - 1)])
          : Mathf.Max(1, Mathf.RoundToInt(vis.height * scale));
    }
    float centerX = DosAppleVanishingX + (DosAppleStartCenterX - DosAppleVanishingX) * scale;
    float centerY = DosAppleVanishingY + (DosAppleStartCenterY - DosAppleVanishingY) * scale;
    if (!item.right) centerX = 224f - centerX;
    int x = Mathf.RoundToInt(centerX - width * 0.5f);
    int y = Mathf.RoundToInt(centerY - height * 0.5f);
    if (stage == 5) { x += item.right ? -3 : 3; y += 1; }
    rect = new Rect(x, y, width, height);
    return true;
  }

  private static UnityEngine.UIElements.VisualElement s_heldItemPointerOverlay;
  private static UnityEngine.UIElements.VisualElement s_heldItemHotspotOverlay;
  private static EditorWindow s_heldItemPointerOverlayWindow;

  // The Edit-mode GameView sometimes consumes mouse move events inside its
  // IMGUI surface. Poll the desktop pointer during EditorApplication.update
  // rather than relying on UITK PointerMove/MouseMove callbacks alone.
#if UNITY_EDITOR_WIN
  [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
  private struct NativeCursorPoint { public int x; public int y; }

  [System.Runtime.InteropServices.DllImport("user32.dll")]
  [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
  private static extern bool GetCursorPos(out NativeCursorPoint point);

  [DllImport("user32.dll")]
  private static extern System.IntPtr GetKeyboardLayout(uint threadId);

  [DllImport("user32.dll", EntryPoint = "VkKeyScanExW", CharSet = CharSet.Unicode, ExactSpelling = true)]
  private static extern short VkKeyScanEx(char character, System.IntPtr keyboardLayout);

  [DllImport("user32.dll", EntryPoint = "MapVirtualKeyExW", ExactSpelling = true)]
  private static extern uint MapVirtualKeyEx(uint code, uint mapType, System.IntPtr keyboardLayout);

  [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "ShowCursor")]
  private static extern int ShowNativeHeldItemCursor(
      [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)] bool show);
  [System.Runtime.InteropServices.DllImport("user32.dll")]
  private static extern System.IntPtr GetForegroundWindow();
  [System.Runtime.InteropServices.DllImport("user32.dll")]
  private static extern uint GetWindowThreadProcessId(System.IntPtr window, out uint processId);
  [System.Runtime.InteropServices.DllImport("kernel32.dll")]
  private static extern uint GetCurrentProcessId();
  private static int s_heldItemNativeHideCalls;
#endif

  private static bool IsHeldItemCursorApplicationActive()
  {
#if UNITY_EDITOR_WIN
    System.IntPtr foreground = GetForegroundWindow();
    if (foreground == System.IntPtr.Zero) return false;
    return GetWindowThreadProcessId(foreground, out uint processId) != 0
        && processId == GetCurrentProcessId();
#else
    return true;
#endif
  }

  private readonly WallSwitchHit[] wallSwitchHits = new WallSwitchHit[PreviewWidth * PreviewHeight];

  // D24P: key identity is independent of shared floor graphic 517/561.
  // DOS inventory icon indices 176 through 191, in ObjectInfo order.
  private static readonly string[] DosKeyNames =
  {
    "Iron Key", "Key of B", "Solid Key", "Square Key",
    "Tourquoise Key", "Cross Key", "Onyx Key", "Skeleton Key",
    "Gold Key", "Winged Key", "Topaz Key", "Sapphire Key",
    "Emerald Key", "Ruby Key", "Ra Key", "Master Key"
  };

  private const string KeyDropSoundPath = "Assets/Audio/Metallic_Thud.wav";
  private LastKeyUndo lastKeyUndo;

  private static string FacingName(DungeonFacing facing)
  {
    return facing switch
    {
      DungeonFacing.North => "North",
      DungeonFacing.East => "East",
      DungeonFacing.South => "South",
      DungeonFacing.West => "West",
      _ => string.Empty
    };
  }

  private static string OppositeFacingName(DungeonFacing facing)
  {
    return facing switch
    {
      DungeonFacing.North => "South",
      DungeonFacing.East => "West",
      DungeonFacing.South => "North",
      DungeonFacing.West => "East",
      _ => string.Empty
    };
  }

  private void StealViewportTextureIfNeeded(RawImage dungeonImage)
  {
    if (viewportTextureStolen)
      return;

    savedViewportTexture = dungeonImage.texture;
    viewportTextureStolen = true;
  }

  // Uniform width of editable X/Y number boxes throughout ViewEdit.
  private const float ViewEditCoordinateInputWidth = 25f;

  private static int UnityYToDisplayY(int storedUnityY, int pieceHeight)
  {
    int height = Mathf.Max(1, pieceHeight);
    return PreviewHeight - storedUnityY - height;
  }

  private static int DisplayYToUnityY(int displayY, int pieceHeight)
  {
    int height = Mathf.Max(1, pieceHeight);
    return PreviewHeight - displayY - height;
  }
}
