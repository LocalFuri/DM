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

// Part of ViewportLayoutEditor (partial class). Viewport17 surface, face and render-command pipeline.
// Calibration constants written by Apply buttons and the REF block stay in
// ViewportLayoutEditor.cs, because the editor rewrites that file.
public partial class ViewportLayoutEditor
{


  private bool IsViewport17NearCenterStairsDown()
  {
    EnsurePreviewMiniMapLoaded();
    if (previewMiniMap == null)
      return false;

    // Generic relative-cell rule: a down-stair directly ahead occupies the
    // D2 center opening. Map coordinates never participate in this decision.
    return SampleViewport17Cell(0, 1).IsStairsDown;
  }

  private Viewport17Inspection BuildViewport17Inspection()
  {
    Viewport17Inspection inspection = new Viewport17Inspection
    {
      Cells = new List<Viewport17Cell>(16)
    };

    // The order in the list is not used for visibility. Keeping rows in
    // near-to-far order makes the footprint definition easy to audit.
    // D2/D3 include the outer LL/RR context cells so a corridor and an
    // alcove classify as the same 19-slot geometry anywhere on the map.
    AddViewport17Row(inspection.Cells, 0, -1, 1);
    AddViewport17Row(inspection.Cells, 1, -1, 1);
    AddViewport17Row(inspection.Cells, 2, -2, 2);
    AddViewport17Row(inspection.Cells, 3, -2, 2);

    Viewport17Cell backProbe = SampleViewport17Cell(0, -1);
    Viewport17Cell leftProbe = FindViewport17Cell(inspection.Cells, -1, 0);
    Viewport17Cell rightProbe = FindViewport17Cell(inspection.Cells, 1, 0);

    inspection.BackFace = new Viewport17FaceEvaluation
    {
      Name = "BACK",
      RelativeProbe = "[0,-1]",
      IsSolid = IsViewport17Solid(backProbe),
      ProbeCell = backProbe
    };

    inspection.LeftInnerFace = new Viewport17FaceEvaluation
    {
      Name = "LEFT INNER",
      RelativeProbe = "[-1,0]",
      IsSolid = IsViewport17Solid(leftProbe),
      ProbeCell = leftProbe
    };

    inspection.RightInnerFace = new Viewport17FaceEvaluation
    {
      Name = "RIGHT INNER",
      RelativeProbe = "[1,0]",
      IsSolid = IsViewport17Solid(rightProbe),
      ProbeCell = rightProbe
    };

    return inspection;
  }

  private void AddViewport17Row(
      List<Viewport17Cell> cells,
      int depth,
      int minLocalX,
      int maxLocalX)
  {
    for (int localX = minLocalX; localX <= maxLocalX; localX++)
      cells.Add(SampleViewport17Cell(localX, depth));
  }

  private static void GetViewport17RowLocalXBounds(
      int depth,
      out int minLocalX,
      out int maxLocalX)
  {
    // D0/D1: L / C / R. D2/D3: LL / L / C / R / RR.
    if (depth >= 2)
    {
      minLocalX = -2;
      maxLocalX = 2;
      return;
    }

    minLocalX = -1;
    maxLocalX = 1;
  }

  private static bool IsViewport17DrawableSidePair(int depth, int leftLocalX)
  {
    // The DOS D2 compositor draws outer walls separately using zones 707/708.
    // These cells do not generate ordinary side-pair commands. D3 outer cells
    // map to LeftD3/RightD3 and remain drawable here.
    if (depth < 3 && (leftLocalX <= -2 || leftLocalX >= 1))
      return false;

    return true;
  }

  private Viewport17Cell SampleViewport17Cell(int localX, int depth)
  {
    DungeonMap.GetForwardOffset(
        previewFacing,
        out int forwardX,
        out int forwardY);
    DungeonMap.GetRightOffset(
        previewFacing,
        out int rightX,
        out int rightY);

    int mapX = previewX + forwardX * depth + rightX * localX;
    int mapY = previewY + forwardY * depth + rightY * localX;
    bool isInside = previewMiniMap != null && previewMiniMap.IsInside(mapX, mapY);

    DungeonTileType tileType = default;
    bool hasStairs = false;
    bool stairsUp = false;
    Viewport17CellState state = Viewport17CellState.Outside;

    if (isInside)
    {
      var tile = previewMiniMap.GetTile(mapX, mapY);
      tileType = tile.Type;
      hasStairs = tile.TryGetStairsDirection(out stairsUp);
      state = IsViewport17WallType(tileType)
          ? Viewport17CellState.Wall
          : Viewport17CellState.Open;
    }

    return new Viewport17Cell
    {
      LocalX = localX,
      Depth = depth,
      MapX = mapX,
      MapY = mapY,
      IsInside = isInside,
      Type = tileType,
      HasStairs = hasStairs,
      StairsUp = stairsUp,
      IsStairsDown = hasStairs && !stairsUp,
      State = state
    };
  }

  private static bool IsViewport17WallType(DungeonTileType type)
  {
    string typeName = type.ToString();
    return typeName.IndexOf(
               "STONE",
               System.StringComparison.OrdinalIgnoreCase) >= 0
        || typeName.IndexOf(
               "WALL",
               System.StringComparison.OrdinalIgnoreCase) >= 0;
  }

  private static Viewport17Cell FindViewport17Cell(
      List<Viewport17Cell> cells,
      int localX,
      int depth)
  {
    TryFindViewport17Cell(cells, localX, depth, out Viewport17Cell cell);
    return cell;
  }

  private static bool TryFindViewport17Cell(
      List<Viewport17Cell> cells,
      int localX,
      int depth,
      out Viewport17Cell cell)
  {
    cell = default;
    if (cells == null)
      return false;

    for (int i = 0; i < cells.Count; i++)
    {
      Viewport17Cell candidate = cells[i];
      if (candidate.LocalX == localX && candidate.Depth == depth)
      {
        cell = candidate;
        return true;
      }
    }

    return false;
  }

  private static bool IsViewport17Solid(Viewport17Cell cell)
  {
    return cell.State == Viewport17CellState.Wall
        || cell.State == Viewport17CellState.Outside;
  }

  private static bool IsViewport17LaneOpenAt(
      Viewport17Inspection inspection,
      int localX,
      int depth)
  {
    if (depth < 0)
      return true;

    if (!TryFindViewport17Cell(inspection.Cells, localX, depth, out Viewport17Cell cell))
      return true;

    return !IsViewport17Solid(cell);
  }

  // An open center corridor reaches D3 while the left lane terminates there.
  // When the D3 right lane is open, the original view uses the outer edge of
  // FrontF3 at X=0..15 rather than the oblique LeftS3 face. This is a
  // relative-geometry test; no absolute dungeon coordinates are consulted.
  private static bool IsViewport17LeftD3FrontF3Extension(
      Viewport17Inspection inspection)
  {
    if (inspection.Cells == null)
      return false;

    return IsViewport17LaneOpenAt(inspection, -1, 0)
        && IsViewport17LaneOpenAt(inspection, -1, 1)
        && IsViewport17LaneOpenAt(inspection, -1, 2)
        && IsViewport17Solid(FindViewport17Cell(inspection.Cells, -1, 3))
        && IsViewport17LaneOpenAt(inspection, 0, 1)
        && IsViewport17LaneOpenAt(inspection, 0, 2)
        && IsViewport17LaneOpenAt(inspection, 0, 3)
        && IsViewport17LaneOpenAt(inspection, 1, 3);
  }

  // One mirrored S3 lane-end geometry rule for both handed sides.
  // localSide = -1 (LeftS3), +1 (RightS3). The inspection cells already
  // follow the player's facing direction (N/E/S/W).
  // Outside stays solid per V17 boundary semantics; accessible floor does not.
  private static bool IsViewport17S3OuterSideSolid(
      Viewport17Inspection inspection, int localSide)
  {
    return inspection.Cells != null
        && TryFindViewport17Cell(
            inspection.Cells, 2 * localSide, 2, out Viewport17Cell outerCell)
        && (outerCell.State == Viewport17CellState.Wall
            || outerCell.State == Viewport17CellState.Outside);
  }

  // Core corridor configuration WITHOUT the outer D2 tile, allowing the
  // Console diagnostic to report ALLOW/SUPPRESS at that deciding tile.
  private static bool IsViewport17S3LaneEndCore(
      Viewport17Inspection inspection, int localSide)
  {
    return inspection.Cells != null
        && IsViewport17Solid(FindViewport17Cell(inspection.Cells, 0, 1))
        && IsViewport17LaneOpenAt(inspection, localSide, 0)
        && IsViewport17LaneOpenAt(inspection, localSide, 1)
        && IsViewport17LaneOpenAt(inspection, localSide, 2)
        && IsViewport17Solid(
            FindViewport17Cell(inspection.Cells, localSide, 3));
  }

  private static bool IsViewport17S3LaneEnd(
      Viewport17Inspection inspection, int localSide)
  {
    return IsViewport17S3LaneEndCore(inspection, localSide)
        && IsViewport17S3OuterSideSolid(inspection, localSide);
  }

  // A fully open three-lane approach to a one-lane D3 passage has
  // both D3 shoulders at the outer screen edges (DOS 15,4 West test).
  // Classify relative geometry, never absolute map coordinates.
  private static bool IsViewport17D3OpenApproachNarrowPassage(
      Viewport17Inspection inspection)
  {
    if (inspection.Cells == null) return false;
    for (int depth = 0; depth <= 2; depth++)
      for (int lane = -1; lane <= 1; lane++)
        if (!IsViewport17LaneOpenAt(inspection, lane, depth)) return false;
    return IsViewport17LaneOpenAt(inspection, 0, 3)
        && IsViewport17Solid(FindViewport17Cell(inspection.Cells, -1, 3))
        && IsViewport17Solid(FindViewport17Cell(inspection.Cells, 1, 3))
        && IsViewport17Solid(FindViewport17Cell(inspection.Cells, -2, 3))
        && IsViewport17Solid(FindViewport17Cell(inspection.Cells, 2, 3));
  }

  private static int GetViewport17LeftF3LaneEndDisplayX(
      Viewport17Inspection inspection)
  {
    return IsViewport17S3LaneEndBlockedByFloor(inspection, -1)
        || IsViewport17D3OpenApproachNarrowPassage(inspection)
        ? 0
        : NativeD3LeftF3DestX;
  }

  private static int GetViewport17RightF3DisplayX(Viewport17Inspection inspection)
  {
    return IsViewport17D3OpenApproachNarrowPassage(inspection) ? 141 : 134;
  }

  private static bool IsViewport17RightS3OuterSideSolid(
      Viewport17Inspection inspection)
  {
    return IsViewport17S3OuterSideSolid(inspection, +1);
  }

  private static bool IsViewport17RightS3LaneEndCore(
      Viewport17Inspection inspection)
  {
    return IsViewport17S3LaneEndCore(inspection, +1);
  }

  private static bool IsViewport17RightS3RightLaneEnd(
      Viewport17Inspection inspection)
  {
    return IsViewport17S3LaneEnd(inspection, +1);
  }

  private static bool IsViewport17LeftS3OuterSideSolid(
      Viewport17Inspection inspection)
  {
    return IsViewport17S3OuterSideSolid(inspection, -1);
  }

  private static bool IsViewport17LeftS3LaneEndCore(
      Viewport17Inspection inspection)
  {
    return IsViewport17S3LaneEndCore(inspection, -1);
  }

  private static bool IsViewport17LeftS3LeftLaneEnd(
      Viewport17Inspection inspection)
  {
    return IsViewport17S3LaneEnd(inspection, -1);
  }

  /// <summary>
  /// Open left corridor through D0/D1/D2 into a full D3 L+C+R front plane,
  /// with a nearer center front already occupying D1 or D2. Original DM then
  /// exposes only the dest-X gutter left of native LeftF3. The verified
  /// FrontF3 recipe draws 14px at X=-7, leaving source columns 7..13 visible
  /// at viewport X=0..6; LeftF3 then starts at X=7. LeftS3 is not a side-wall
  /// continuation of this front plane.
  /// </summary>
  /// <summary>
  /// Verified original-DM RightD3 sliver geometry (7,11 South class).
  /// A D0 right inner wall is present, while the center and right corridor
  /// stay open through D2. At D3 the center terminates but the right lane
  /// remains open. The outer RightD3 face must survive behind RightF0.
  /// Manual original-DM calibration for this geometry is X=178, Y=58,
  /// Mirror ON. Geometry only: no map-coordinate exception.
  /// </summary>
  private static bool IsViewport17RightD3F0Sliver(
      Viewport17Inspection inspection)
  {
    if (inspection.Cells == null)
      return false;

    return IsViewport17Solid(FindViewport17Cell(inspection.Cells, 1, 0))
        && IsViewport17LaneOpenAt(inspection, 0, 1)
        && IsViewport17LaneOpenAt(inspection, 1, 1)
        && IsViewport17LaneOpenAt(inspection, 0, 2)
        && IsViewport17LaneOpenAt(inspection, 1, 2)
        && IsViewport17Solid(FindViewport17Cell(inspection.Cells, 0, 3))
        && IsViewport17LaneOpenAt(inspection, 1, 3);
  }

  /// <summary>
  /// Verified original-DM outer-corridor RightD3 sliver geometry
  /// (9,9 East class). A nearer RightF0 exists, but the center/right corridor
  /// remains open through D3 while the outer-right context wall continues at
  /// D2/D3. Original DM still exposes the far-right D3 oblique face behind
  /// RightF0. Manual calibration is X=180, Y=58, Mirror ON. Geometry only.
  /// </summary>
  private static bool IsViewport17RightD3OuterCorridorSliver(
      Viewport17Inspection inspection)
  {
    if (inspection.Cells == null)
      return false;

    return IsViewport17Solid(FindViewport17Cell(inspection.Cells, 1, 0))
        && IsViewport17LaneOpenAt(inspection, 0, 1)
        && IsViewport17LaneOpenAt(inspection, 1, 1)
        && IsViewport17LaneOpenAt(inspection, 0, 2)
        && IsViewport17LaneOpenAt(inspection, 1, 2)
        && IsViewport17Solid(FindViewport17Cell(inspection.Cells, 2, 2))
        && IsViewport17LaneOpenAt(inspection, 0, 3)
        && IsViewport17LaneOpenAt(inspection, 1, 3)
        && IsViewport17Solid(FindViewport17Cell(inspection.Cells, 2, 3));
  }

  // Verified original CSBwin: Level 0 (14,12), facing West, exposes an
  // 8-pixel gap at the far left. The FrontF3 pass must not paint over it.
  // Match the entire viewer-relative V17 footprint, NOT map coordinates or
  // compass direction. Rotations of this arrangement therefore match too.
  // '#' = solid wall/outside; '.' = any non-solid traversable cell.
  // Only this visually verified footprint is suppressed; other FrontF3
  // geometry classes (including the approved 10,4 South) remain unchanged.
  private static bool IsViewport17VerifiedOpenLeftGap(
      Viewport17Inspection inspection)
  {
    if (inspection.Cells == null)
      return false;

    string[] rows = { "...", "..#", "..##.", ".###." };
    for (int depth = 0; depth < rows.Length; depth++)
    {
      int minLocalX = depth < 2 ? -1 : -2;
      for (int index = 0; index < rows[depth].Length; index++)
      {
        if (!TryFindViewport17Cell(
                inspection.Cells, minLocalX + index, depth,
                out Viewport17Cell cell))
          return false;
        bool expectedSolid = rows[depth][index] == '#';
        if (IsViewport17Solid(cell) != expectedSolid)
          return false;
      }
    }
    return true;
  }

  private static bool HasViewport17OuterD3Edge(Viewport17Inspection inspection, int side)
  {
    return inspection.Cells != null
        && IsViewport17LaneOpenAt(inspection, side, 0)
        && IsViewport17LaneOpenAt(inspection, side, 1)
        && IsViewport17LaneOpenAt(inspection, side, 2)
        && IsViewport17Solid(FindViewport17Cell(inspection.Cells, side, 3))
        && IsViewport17Solid(FindViewport17Cell(inspection.Cells, side * 2, 3));
  }

  private static bool IsViewport17D3LeftEdgeFrontGutter(
      Viewport17Inspection inspection)
  {
    if (inspection.Cells == null || HasViewport17OuterD3Edge(inspection, -1))
      return false;

    if (!IsViewport17LaneOpenAt(inspection, -1, 0)
        || !IsViewport17LaneOpenAt(inspection, -1, 1)
        || !IsViewport17LaneOpenAt(inspection, -1, 2))
    {
      return false;
    }

    if (!IsViewport17Solid(FindViewport17Cell(inspection.Cells, -1, 3))
        || !IsViewport17Solid(FindViewport17Cell(inspection.Cells, 0, 3))
        || !IsViewport17Solid(FindViewport17Cell(inspection.Cells, 1, 3)))
    {
      return false;
    }

    return !IsViewport17LaneOpenAt(inspection, 0, 1)
        || !IsViewport17LaneOpenAt(inspection, 0, 2);
  }

  /// <summary>
  /// Open right corridor through D0/D1/D2 into a D3 right-lane wall while
  /// the D3 center stays open and the outer-right D3 context is solid.
  /// Original DM then exposes the tiny viewport-edge front face immediately
  /// after RightF3. The verified recipe is the full 141px FrontF3 at X=216,
  /// Y=58, Mirror OFF; viewport clipping leaves only the right-edge sliver.
  /// This is the right-edge counterpart to the verified 6,1-West gutter, but
  /// it intentionally uses the 9,4-East source/placement recipe.
  /// </summary>
  private static bool IsViewport17D3RightEdgeFrontGutter(
      Viewport17Inspection inspection)
  {
    if (inspection.Cells == null || HasViewport17OuterD3Edge(inspection, 1))
      return false;

    if (!IsViewport17LaneOpenAt(inspection, 1, 0)
        || !IsViewport17LaneOpenAt(inspection, 1, 1)
        || !IsViewport17LaneOpenAt(inspection, 1, 2))
    {
      return false;
    }

    // The verified 9,4-East shape is a right-side termination, not a full
    // D3 front plane: C remains open, R is solid, and RR is solid context.
    return IsViewport17LaneOpenAt(inspection, 0, 3)
        && IsViewport17Solid(FindViewport17Cell(inspection.Cells, 1, 3))
        && IsViewport17Solid(FindViewport17Cell(inspection.Cells, 2, 3));
  }


  /// <summary>
  /// Verified 10,5-West-class right-front shape. D1 is open, D2 terminates
  /// on L+C while the right lane remains open, and D3 is a full L+C+R front
  /// plane. The verified manual FrontF3 placement is the full 141px source
  /// at X=185, Y=58, Mirror OFF.
  /// </summary>
  private bool IsViewport17D3RightOpenSlitFront()
  {
    // Read the geometry directly from the minimap rather than relying on a
    // previously built V17 inspection. This keeps the verified 10,5-West
    // recipe authoritative in both Game View and ViewEdit after a script/domain
    // reload, while remaining a coordinate-free geometry rule.
    EnsurePreviewMiniMapLoaded();
    if (previewMiniMap == null)
      return false;

    DungeonMap.GetForwardOffset(
        previewFacing,
        out int forwardX,
        out int forwardY);
    DungeonMap.GetRightOffset(
        previewFacing,
        out int rightX,
        out int rightY);

    bool IsWall(int localX, int depth)
    {
      int mapX = previewX + forwardX * depth + rightX * localX;
      int mapY = previewY + forwardY * depth + rightY * localX;
      if (!previewMiniMap.IsInside(mapX, mapY))
        return true;
      return IsViewport17WallType(previewMiniMap.GetTile(mapX, mapY).Type);
    }

    bool IsOpen(int localX, int depth)
    {
      int mapX = previewX + forwardX * depth + rightX * localX;
      int mapY = previewY + forwardY * depth + rightY * localX;
      return previewMiniMap.IsInside(mapX, mapY)
          && !IsViewport17WallType(previewMiniMap.GetTile(mapX, mapY).Type);
    }

    return IsOpen(-1, 1)
        && IsOpen(0, 1)
        && IsOpen(1, 1)
        && IsWall(-1, 2)
        && IsWall(0, 2)
        && IsOpen(1, 2)
        && IsWall(-1, 3)
        && IsWall(0, 3)
        && IsWall(1, 3);
  }

  /// <summary>
  /// A D2 corridor side can remain visible through the 32px side opening of a
  /// nearer D1 CENTER front wall. The side lane itself must still be open at
  /// D1; the existing LeftF2/RightF2 command proves there is a D2 side face.
  /// Verified original-DM example: (7,11) West keeps LeftF2 at X=0/Y=52
  /// beside the nearer FrontF1 center. Geometry only; no pose exception.
  /// </summary>
  private static bool IsViewport17F2SideVisiblePastD1CenterFront(
      Viewport17Inspection inspection,
      Viewport17RenderCommand command)
  {
    if (inspection.Cells == null || command.Depth != 2)
      return false;

    bool leftF2 = command.PieceFamily == "LeftF2";
    bool rightF2 = command.PieceFamily == "RightF2";
    if (!leftF2 && !rightF2)
      return false;

    int sideLocalX = leftF2 ? -1 : 1;

    return IsViewport17Solid(FindViewport17Cell(inspection.Cells, 0, 1))
        && IsViewport17LaneOpenAt(inspection, sideLocalX, 1);
  }

  /// <summary>
  /// Inner LeftF/RightF faces that nearer geometry already hides.
  ///
  /// A spanning D3 inner third beside an open D2 side and a surviving D3
  /// center FrontF3 is LeftF3/RightF3. The opposite D3 inner lane being
  /// open does not hide that third.
  /// </summary>
  private static bool IsViewport17OccludedInnerSide(
      Viewport17Inspection inspection,
      Viewport17RenderCommand command)
  {
    int localX = command.LocalX < 0 ? -1 : 1;
    int depth = command.Depth;
    if (depth != 3)
      return false;

    bool nearerOpen = IsViewport17LaneOpenAt(inspection, localX, depth - 1);
    if (!nearerOpen)
      return false;

    if (!IsViewport17LaneOpenAt(inspection, 0, 1)
        || !IsViewport17LaneOpenAt(inspection, 0, 2))
    {
      return false;
    }

    // Open D2 beside a surviving D3 center is why the spanning third is
    // visible as LeftF3/RightF3. Opposite-lane openness must not drop it.
    return false;
  }

  /// <summary>
  /// Outer LeftD3/RightD3 occupy the uncovered 32px side opening. A nearer
  /// same-side inner wall that actually survives FINAL DRAW (LeftF0/RightF0
  /// or LeftF/RightF) already covers that band, so the outer D3 face is
  /// hidden. A nearer CENTER front does not, because it leaves those 32px
  /// open.
  /// </summary>
  private static bool IsViewport17OuterSideHiddenByNearerInner(
      Viewport17Inspection inspection,
      List<Viewport17RenderCommand> candidates,
      Viewport17RenderCommand outerCommand,
      int nearestLeftFront,
      int nearestCenterFront,
      int nearestRightFront)
  {
    bool left = outerCommand.LocalX < 0
        || outerCommand.SurfaceType == Viewport17SurfaceType.LeftSide
        || outerCommand.SurfaceType == Viewport17SurfaceType.LeftInner;

    for (int i = 0; i < candidates.Count; i++)
    {
      Viewport17RenderCommand command = candidates[i];
      if (command.IsFrontComposite || command.Depth >= outerCommand.Depth)
        continue;
      if (IsViewport17OuterSideCommand(command))
        continue;

      bool sameSide = left
          ? command.SurfaceType == Viewport17SurfaceType.LeftSide
            || command.SurfaceType == Viewport17SurfaceType.LeftInner
          : command.SurfaceType == Viewport17SurfaceType.RightSide
            || command.SurfaceType == Viewport17SurfaceType.RightInner;
      if (!sameSide)
        continue;

      if (left)
      {
        if (nearestLeftFront < command.Depth)
          continue;
        if (command.SurfaceType != Viewport17SurfaceType.LeftInner
            && nearestCenterFront < command.Depth)
        {
          continue;
        }
        if (command.SurfaceType == Viewport17SurfaceType.LeftSide
            && IsViewport17OccludedInnerSide(inspection, command))
        {
          continue;
        }
      }
      else
      {
        if (nearestRightFront < command.Depth)
          continue;
        if (command.SurfaceType != Viewport17SurfaceType.RightInner
            && nearestCenterFront < command.Depth)
        {
          continue;
        }
        if (command.SurfaceType == Viewport17SurfaceType.RightSide
            && IsViewport17OccludedInnerSide(inspection, command))
        {
          continue;
        }
      }

      return true;
    }

    return false;
  }
  private static List<Viewport17Surface> BuildViewport17SurfaceCandidates(
      Viewport17Inspection inspection)
  {
    List<Viewport17Surface> surfaces = new List<Viewport17Surface>();
    if (inspection.Cells == null)
      return surfaces;

    // Painter order: far to near. D2/D3 LL/RR samples classify outer
    // context. Only the three main lanes L/C/R create front-face candidates.
    for (int depth = 3; depth >= 1; depth--)
    {
      for (int localX = -1; localX <= 1; localX++)
      {
        Viewport17Cell cell =
            FindViewport17Cell(inspection.Cells, localX, depth);

        // A Front is the face of a solid cell that belongs to a front wall
        // plane at this depth. Center-lane solids always own that plane
        // (in-map WALL or map-edge Outside).
        //
        // A side-lane solid beside an OPEN center is the corridor wall, not
        // that plane. The OPEN/SOLID join below already emits LeftF/RightF
        // for that cell; emitting a Front as well would mark the side lane
        // as having a nearer front and occlude deeper sides in that lane.
        // Side-lane Front is kept only when the same-depth center is solid
        // (one shared front wall spanning L/C/R).
        if (IsViewport17Solid(cell))
        {
          bool sideLaneBesideOpenCenter = false;
          if (localX != 0)
          {
            Viewport17Cell centerCell =
                FindViewport17Cell(inspection.Cells, 0, depth);
            sideLaneBesideOpenCenter = !IsViewport17Solid(centerCell);
          }

          if (!sideLaneBesideOpenCenter)
          {
            surfaces.Add(new Viewport17Surface
            {
              Type = Viewport17SurfaceType.Front,
              Depth = depth,
              LocalX = localX,
              PrimaryCell = cell,
              AdjacentCell = default
            });

            // A solid side-lane cell on the same front plane is the left/right
            // third of that wall (DOS D3: 83px LeftF3/RightF3 beside the 70px
            // center). OPEN/SOLID transitions do not fire when L/C/R are all
            // solid, so emit those side faces here. Corridor sides (solid
            // beside an OPEN center) are already handled below.
            if (localX < 0)
            {
              surfaces.Add(new Viewport17Surface
              {
                Type = Viewport17SurfaceType.LeftSide,
                Depth = depth,
                LocalX = localX,
                PrimaryCell = cell,
                AdjacentCell = FindViewport17Cell(inspection.Cells, 0, depth)
              });
            }
            else if (localX > 0)
            {
              surfaces.Add(new Viewport17Surface
              {
                Type = Viewport17SurfaceType.RightSide,
                Depth = depth,
                LocalX = localX,
                PrimaryCell = cell,
                AdjacentCell = FindViewport17Cell(inspection.Cells, 0, depth)
              });
            }
          }
        }
      }

      // A side face exists at an OPEN/SOLID transition within the inspected
      // row. D2/D3 LL/RR cells supply outer context; only D3 outer
      // transitions own LeftD3/RightD3 bitmaps.
      GetViewport17RowLocalXBounds(depth, out int minLocalX, out int maxLocalX);
      for (int localX = minLocalX; localX < maxLocalX; localX++)
      {
        if (!IsViewport17DrawableSidePair(depth, localX))
          continue;

        Viewport17Cell leftCell =
            FindViewport17Cell(inspection.Cells, localX, depth);
        Viewport17Cell rightCell =
            FindViewport17Cell(inspection.Cells, localX + 1, depth);

        bool leftSolid = IsViewport17Solid(leftCell);
        bool rightSolid = IsViewport17Solid(rightCell);
        if (leftSolid == rightSolid)
          continue;

        if (leftSolid)
        {
          // Solid geometry is on the LEFT side of an open passage.
          // A solid CENTER's right face is FrontF, not LeftF into the
          // adjacent open lane.
          if (localX == 0)
            continue;

          surfaces.Add(new Viewport17Surface
          {
            Type = Viewport17SurfaceType.LeftSide,
            Depth = depth,
            LocalX = localX,
            PrimaryCell = leftCell,
            AdjacentCell = rightCell
          });
        }
        else
        {
          // Solid geometry is on the RIGHT side of an open passage.
          // A solid CENTER's left face is FrontF, not RightF into the
          // adjacent open lane.
          if (localX + 1 == 0)
            continue;

          surfaces.Add(new Viewport17Surface
          {
            Type = Viewport17SurfaceType.RightSide,
            Depth = depth,
            LocalX = localX + 1,
            PrimaryCell = rightCell,
            AdjacentCell = leftCell
          });
        }
      }
    }

    // D0 BACK is one of the 19-slot evaluations, but it is context for
    // closure/lighting rather than a drawable viewport wall. LEFT/RIGHT INNER
    // remain drawable near-side face candidates.
    if (inspection.LeftInnerFace.IsSolid)
    {
      surfaces.Add(new Viewport17Surface
      {
        Type = Viewport17SurfaceType.LeftInner,
        Depth = 0,
        LocalX = -1,
        PrimaryCell = inspection.LeftInnerFace.ProbeCell,
        AdjacentCell = default
      });
    }

    if (inspection.RightInnerFace.IsSolid)
    {
      surfaces.Add(new Viewport17Surface
      {
        Type = Viewport17SurfaceType.RightInner,
        Depth = 0,
        LocalX = 1,
        PrimaryCell = inspection.RightInnerFace.ProbeCell,
        AdjacentCell = default
      });
    }

    return surfaces;
  }
// -------------------------------------------------------------------------
  // Stage 3: translate generic viewport surfaces into ordered render commands.
  //
  // This is still diagnostic-only. A render command names the Dungeon Master
  // wall-piece FAMILY that would be used for that surface, while preserving
  // the source lane/projection. It does not enable pieces or blit anything.
  //
  // Front surfaces:
  //   D1 -> FrontF1, D2 -> FrontF2, D3 -> FrontF3
  //   The lane (LEFT/CENTER/RIGHT) is retained because more than one front
  //   projection can exist at the same depth.
  //
  // Side surfaces:
  //   D1 -> Left/RightF1, D2 -> Left/RightF2
  //   D3 inner transition -> Left/RightF3
  //   D3 outer transition (LL/L or R/RR edge) -> Left/RightD3
  //
  // D0 inner faces:
  //   LEFT INNER -> LeftF0, RIGHT INNER -> RightF0
  // -------------------------------------------------------------------------
  private static string GetViewport17CommandLane(Viewport17Surface surface)
  {
    switch (surface.Type)
    {
      case Viewport17SurfaceType.Front:
        if (surface.LocalX < 0) return "LEFT";
        if (surface.LocalX > 0) return "RIGHT";
        return "CENTER";

      case Viewport17SurfaceType.LeftSide:
        return surface.Depth == 3 && surface.LocalX <= -2
            ? "OUTER_LEFT"
            : "LEFT";

      case Viewport17SurfaceType.RightSide:
        return surface.Depth == 3 && surface.LocalX >= 2
            ? "OUTER_RIGHT"
            : "RIGHT";

      case Viewport17SurfaceType.LeftInner:
        return "LEFT";

      case Viewport17SurfaceType.RightInner:
        return "RIGHT";
    }

    return "CONTEXT";
  }

  private static Viewport17RenderCommand CreateViewport17RenderCommand(
      string pieceFamily,
      string projection,
      string lane,
      Viewport17Surface surface)
  {
    return new Viewport17RenderCommand
    {
      Sequence = 0,
      PieceFamily = pieceFamily,
      Projection = projection ?? string.Empty,
      Lane = lane,
      SurfaceType = surface.Type,
      Depth = surface.Depth,
      LocalX = surface.LocalX,
      IsFrontComposite = false,
      FrontLeft = false,
      FrontCenter = false,
      FrontRight = false,
      FrontMask = string.Empty,
      HasBaseReference = false,
      BaseReferenceX = 0,
      BaseReferenceY = 0,
      HasPieceMetrics = false,
      PieceHeight = 0,
      HasPieceWidth = false,
      PieceWidth = 0,
      HasBaseBufferReference = false,
      BaseBufferX = 0,
      BaseBufferY = 0,
      HasDisplayPlacement = false,
      DisplayX = 0,
      DisplayY = 0,
      HasBufferPlacement = false,
      BufferX = 0,
      BufferY = 0,
      HasProjectedDisplayY = false,
      ProjectedDisplayY = 0,
      HasProjectedBufferY = false,
      ProjectedBufferY = 0,
      HasProjectedGraphicOriginX = false,
      ProjectedGraphicOriginX = 0,
      HasSourceWindow = false,
      SourceMinX = 0,
      SourceMaxX = 0,
      SourceWindowMode = "PENDING",
      HasMirror = false,
      Mirror = false,
      ClipMode = "PENDING",
      ResolutionNote = string.Empty,
      SourceSurface = surface
    };
  }

  private static string BuildViewport17FrontMask(
      bool left,
      bool center,
      bool right)
  {
    string mask = string.Empty;
    if (left) mask += "L";
    if (center) mask += "C";
    if (right) mask += "R";
    return mask;
  }

  private static Viewport17Surface FindViewport17FrontSurface(
      List<Viewport17Surface> surfaces,
      int depth,
      int localX)
  {
    for (int i = 0; i < surfaces.Count; i++)
    {
      Viewport17Surface surface = surfaces[i];
      if (surface.Type == Viewport17SurfaceType.Front
          && surface.Depth == depth
          && surface.LocalX == localX)
      {
        return surface;
      }
    }

    return default;
  }

  private static List<Viewport17RenderCommand> BuildViewport17RenderCommands(
      Viewport17Inspection inspection)
  {
    List<Viewport17Surface> surfaces =
        BuildViewport17SurfaceCandidates(inspection);
    List<Viewport17RenderCommand> commands =
        new List<Viewport17RenderCommand>(surfaces.Count);

    // Stage 6Q: group the three front-wall lanes at each depth into ONE
    // front-wall composition. The occupancy mask (L/C/R) is carried on the
    // command and will later drive the exact crop/composite geometry.
    //
    // Example:
    //   D1 L=W C=W R=W -> one FrontF1 command with mask=LCR
    // NOT three FrontF1 commands.
    //
    // Side surfaces remain independent commands. We still emit far -> near.
    for (int depth = 3; depth >= 1; depth--)
    {
      bool frontLeft = false;
      bool frontCenter = false;
      bool frontRight = false;

      for (int i = 0; i < surfaces.Count; i++)
      {
        Viewport17Surface surface = surfaces[i];
        if (surface.Type != Viewport17SurfaceType.Front
            || surface.Depth != depth)
        {
          continue;
        }

        if (surface.LocalX < 0)
          frontLeft = true;
        else if (surface.LocalX > 0)
          frontRight = true;
        else
          frontCenter = true;
      }

      if (frontLeft || frontCenter || frontRight)
      {
        // Use CENTER as the representative source when present because the
        // family canonical Ref belongs to the center projection. Otherwise
        // retain one of the real occupied lanes for source-map diagnostics.
        int representativeLocalX = frontCenter ? 0 : frontLeft ? -1 : 1;
        Viewport17Surface representative =
            FindViewport17FrontSurface(
                surfaces,
                depth,
                representativeLocalX);

        string mask =
            BuildViewport17FrontMask(frontLeft, frontCenter, frontRight);
        Viewport17RenderCommand frontCommand =
            CreateViewport17RenderCommand(
                "FrontF" + depth,
                "COMPOSITE " + mask,
                "COMPOSITE",
                representative);

        frontCommand.IsFrontComposite = true;
        frontCommand.FrontLeft = frontLeft;
        frontCommand.FrontCenter = frontCenter;
        frontCommand.FrontRight = frontRight;
        frontCommand.FrontMask = mask;
        // A front composite is depth-owned, not lane-owned. LocalX=0 keeps
        // the canonical family reference neutral; FrontMask carries geometry.
        frontCommand.LocalX = 0;
        frontCommand.Sequence = commands.Count;
        commands.Add(frontCommand);
      }

      // Add side surfaces for this depth after the front composition, keeping
      // the same far-to-near layer order used by the existing candidate list.
      for (int i = 0; i < surfaces.Count; i++)
      {
        Viewport17Surface surface = surfaces[i];
        if (surface.Depth != depth
            || surface.Type == Viewport17SurfaceType.Front)
        {
          continue;
        }

        string pieceFamily = null;
        string projection = null;

        if (surface.Type == Viewport17SurfaceType.LeftSide)
        {
          if (depth == 1)
            pieceFamily = "LeftF1";
          else if (depth == 2)
            pieceFamily = "LeftF2";
          else if (depth == 3)
          {
            // LeftF3 is the inner-left D3 third only. A right-lane join
            // can emit LeftSide with LocalX >= 0; that is not LeftF3.
            if (surface.LocalX <= -2)
            {
              pieceFamily = "LeftD3";
              projection = "OUTER D3";
            }
            else if (surface.LocalX == -1)
            {
              pieceFamily = "LeftF3";
              projection = "INNER D3";
            }
          }
        }
        else if (surface.Type == Viewport17SurfaceType.RightSide)
        {
          if (depth == 1)
            pieceFamily = "RightF1";
          else if (depth == 2)
            pieceFamily = "RightF2";
          else if (depth == 3)
          {
            // RightF3 is the inner-right D3 third only. A left-lane join
            // can emit RightSide with LocalX <= 0; that is not RightF3.
            if (surface.LocalX >= 2)
            {
              pieceFamily = "RightD3";
              projection = "OUTER D3";
            }
            else if (surface.LocalX == 1)
            {
              pieceFamily = "RightF3";
              projection = "INNER D3";
            }
          }
        }

        if (string.IsNullOrEmpty(pieceFamily))
          continue;

        Viewport17RenderCommand sideCommand =
            CreateViewport17RenderCommand(
                pieceFamily,
                projection,
                GetViewport17CommandLane(surface),
                surface);
        sideCommand.Sequence = commands.Count;
        commands.Add(sideCommand);
      }
    }

    // S3 is generated by exactly one shared lane-end occupancy rule.
    // localSide=-1 LeftS3, +1 RightS3; the inspection grid is already
    // rotated into the player's facing, so this works for N/E/S/W.
    for (int localSide = -1; localSide <= 1; localSide += 2)
    {
      if (!IsViewport17S3LaneEnd(inspection, localSide))
        continue;

      Viewport17Surface s3Surface = new Viewport17Surface
      {
        Type = localSide < 0
            ? Viewport17SurfaceType.LeftSide
            : Viewport17SurfaceType.RightSide,
        Depth = 3,
        LocalX = localSide,
        PrimaryCell = FindViewport17Cell(inspection.Cells, localSide, 3),
        AdjacentCell = FindViewport17Cell(inspection.Cells, 2 * localSide, 2)
      };
      Viewport17RenderCommand s3Command = CreateViewport17RenderCommand(
          localSide < 0 ? "LeftS3" : "RightS3",
          localSide < 0 ? "LEFT S3 LANE END" : "RIGHT S3 LANE END",
          localSide < 0 ? "LEFT" : "RIGHT", s3Surface);
      s3Command.Sequence = commands.Count;
      commands.Add(s3Command);
    }

    // D0 inner faces are nearest and therefore appended last.
    for (int i = 0; i < surfaces.Count; i++)
    {
      Viewport17Surface surface = surfaces[i];
      string pieceFamily = null;

      if (surface.Type == Viewport17SurfaceType.LeftInner)
        pieceFamily = "LeftF0";
      else if (surface.Type == Viewport17SurfaceType.RightInner)
        pieceFamily = "RightF0";

      if (string.IsNullOrEmpty(pieceFamily))
        continue;

      Viewport17RenderCommand innerCommand =
          CreateViewport17RenderCommand(
              pieceFamily,
              "D0 INNER",
              GetViewport17CommandLane(surface),
              surface);
      innerCommand.Sequence = commands.Count;
      commands.Add(innerCommand);
    }

    return commands;
  }
 // -------------------------------------------------------------------------
  // Stage 5B: normalize command coordinates.
  //
  // Canonical ViewEdit Ref X/Y are DISPLAY coordinates (top-origin). The
  // existing framebuffer blitters consume X plus a bottom-origin Y. Keep both
  // coordinate spaces explicitly on every command.
  //
  // This still does NOT invent LEFT/RIGHT front-lane projection coordinates.
  // Projected front instances retain their normalized base reference but their
  // actual display/buffer placement remains PENDING.
  // -------------------------------------------------------------------------
  private static bool TryGetViewport17CanonicalReferenceXY(
      string pieceFamily,
      out int x,
      out int displayY)
  {
    // Native DOS F1/F2/F3 coordinates are now the canonical ViewEdit
    // references as well, so ViewEdit cards and the renderer use the same
    // positions that the native blitters actually draw.
    return TryGetCanonicalReferenceXY(pieceFamily, out x, out displayY);
  }

  private bool TryGetViewport17PieceHeight(
      string pieceFamily,
      out int height)
  {
    height = 0;
    if (string.IsNullOrEmpty(pieceFamily))
      return false;

    // FrontF2 is drawn through a special 106x74/224-reference path in the
    // legacy renderer, so graphics.GetTexture(piece.Graphic) can report the
    // placeholder height rather than the actual wall height. Normalize it for
    // Viewport-17 command geometry.
    if (pieceFamily == "FrontF2")
    {
      height = 74;
      return true;
    }

    ViewportPiece piece = FindLayoutPieceByName(pieceFamily);
    if (piece == null)
    {
      switch (pieceFamily)
      {
        case "FrontF1": piece = FindLayoutPieceByName("Front Wall F1"); break;
        case "FrontF2": piece = FindLayoutPieceByName("Front Wall F2"); break;
        case "FrontF3": piece = FindLayoutPieceByName("Front Wall F3"); break;
        case "LeftF0": piece = FindLayoutPieceByName("Wall F0Left"); break;
        case "LeftF1": piece = FindLayoutPieceByName("Wall F1Left"); break;
        case "LeftF2": piece = FindLayoutPieceByName("Wall F2Left"); break;
        case "LeftF3": piece = FindLayoutPieceByName("Wall F3Left"); break;
        case "RightF0": piece = FindLayoutPieceByName("Wall F0Right"); break;
        case "RightF1": piece = FindLayoutPieceByName("Wall F1Right"); break;
        case "RightF2": piece = FindLayoutPieceByName("Wall F2Right"); break;
        case "RightF3": piece = FindLayoutPieceByName("Wall F3Right"); break;
        case "LeftD3": piece = FindLayoutPieceByName("Wall D3L2"); break;
        case "RightD3": piece = FindLayoutPieceByName("Wall D3R2"); break;
      }
    }

    if (piece == null)
      return false;

    height = GetPieceHeightForEditorY(piece);
    return height > 0;
  }

  private bool TryGetViewport17PieceWidth(
      string pieceFamily,
      out int width)
  {
    width = 0;
    if (string.IsNullOrEmpty(pieceFamily))
      return false;

    // FrontF2 has a special legacy reference path. Its native source is 106px
    // wide; Stage 6C only needs FrontF3, but keeping this explicit prevents
    // future command calibration from reading a placeholder texture width.
    if (pieceFamily == "FrontF2")
    {
      width = 106;
      return true;
    }

    ViewportPiece piece = FindLayoutPieceByName(pieceFamily);
    if (piece == null)
    {
      switch (pieceFamily)
      {
        case "FrontF1": piece = FindLayoutPieceByName("Front Wall F1"); break;
        case "FrontF2": piece = FindLayoutPieceByName("Front Wall F2"); break;
        case "FrontF3": piece = FindLayoutPieceByName("Front Wall F3"); break;
        case "LeftF0": piece = FindLayoutPieceByName("Wall F0Left"); break;
        case "LeftF1": piece = FindLayoutPieceByName("Wall F1Left"); break;
        case "LeftF2": piece = FindLayoutPieceByName("Wall F2Left"); break;
        case "LeftF3": piece = FindLayoutPieceByName("Wall F3Left"); break;
        case "RightF0": piece = FindLayoutPieceByName("Wall F0Right"); break;
        case "RightF1": piece = FindLayoutPieceByName("Wall F1Right"); break;
        case "RightF2": piece = FindLayoutPieceByName("Wall F2Right"); break;
        case "RightF3": piece = FindLayoutPieceByName("Wall F3Right"); break;
        case "LeftD3": piece = FindLayoutPieceByName("Wall D3L2"); break;
        case "RightD3": piece = FindLayoutPieceByName("Wall D3R2"); break;
      }
    }

    if (piece == null || graphics == null)
      return false;

    if (pieceFamily == "FrontF1")
    {
      width = 160;
      return true;
    }

    Texture2D texture = graphics.GetTexture(piece.Graphic);
    if (texture == null || texture.width <= 0)
      return false;

    width = texture.width;
    return true;
  }

  private void ResolveViewport17RenderCommandStage6(
      ref Viewport17RenderCommand command)
  {
    command.HasBaseReference = false;
    command.HasPieceMetrics = false;
    command.HasPieceWidth = false;
    command.HasBaseBufferReference = false;
    command.HasDisplayPlacement = false;
    command.HasBufferPlacement = false;
    command.HasProjectedDisplayY = false;
    command.HasProjectedBufferY = false;
    command.HasProjectedGraphicOriginX = false;
    command.HasSourceWindow = false;
    command.SourceMinX = 0;
    command.SourceMaxX = 0;
    command.SourceWindowMode = "PENDING";
    command.HasMirror = false;
    command.ClipMode = "PENDING";
    command.ResolutionNote = string.Empty;

    if (TryGetViewport17CanonicalReferenceXY(
            command.PieceFamily, out int refX, out int refDisplayY))
    {
      command.HasBaseReference = true;
      command.BaseReferenceX = refX;
      command.BaseReferenceY = refDisplayY;
    }

    if (TryGetViewport17PieceHeight(command.PieceFamily, out int pieceHeight))
    {
      command.HasPieceMetrics = true;
      command.PieceHeight = pieceHeight;
    }

    if (TryGetViewport17PieceWidth(command.PieceFamily, out int pieceWidth))
    {
      command.HasPieceWidth = true;
      command.PieceWidth = pieceWidth;
    }

    if (command.HasBaseReference && command.HasPieceMetrics)
    {
      command.HasBaseBufferReference = true;
      command.BaseBufferX = command.BaseReferenceX;
      command.BaseBufferY = DisplayYToUnityY(
          command.BaseReferenceY,
          command.PieceHeight);
    }

    bool isFront = command.SurfaceType == Viewport17SurfaceType.Front;

    if (isFront)
    {
      // Stage 6Q front-composite decisions group L/C/R occupancy at a depth
      // into one FrontF family command. FULL/CENTER compositions can already
      // use the canonical center projection. Partial multi-lane masks retain
      // their canonical Y but leave exact X/crop composition for the next
      // projection stage.
      if (command.IsFrontComposite)
      {
        string mask = string.IsNullOrEmpty(command.FrontMask)
            ? "NONE"
            : command.FrontMask;

        command.ClipMode = "FRONT_COMPOSITE_MASK_" + mask;
        command.SourceWindowMode = "COMPOSITE_BY_MASK_" + mask;

        if (command.HasBaseReference && command.HasPieceMetrics)
        {
          command.HasProjectedDisplayY = true;
          command.ProjectedDisplayY = command.BaseReferenceY;
          command.HasProjectedBufferY = true;
          command.ProjectedBufferY = DisplayYToUnityY(
              command.ProjectedDisplayY,
              command.PieceHeight);
        }

        bool canonicalFullOrCenter =
            mask == "LCR"
            || mask == "C";

        if (canonicalFullOrCenter
            && TryGetViewport17FrontProjectionSlot(
                command.Depth, 0, out var centerSlot)
            && centerSlot.UseCanonicalBase
            && centerSlot.HasDisplayXOffset
            && centerSlot.HasDisplayYOffset
            && command.HasBaseReference
            && command.HasPieceMetrics)
        {
          command.HasDisplayPlacement = true;
          command.DisplayX =
              command.BaseReferenceX + centerSlot.DisplayOffsetX;
          command.DisplayY =
              command.BaseReferenceY + centerSlot.DisplayOffsetY;
          command.HasBufferPlacement = true;
          command.BufferX = command.DisplayX;
          command.BufferY = DisplayYToUnityY(
              command.DisplayY,
              command.PieceHeight);
          command.SourceWindowMode =
              mask == "LCR" ? "FULL_COMPOSITE" : "CENTER_ONLY";
          command.ClipMode =
              mask == "LCR" ? "NONE" : "CENTER_COMPOSITE";
          command.ResolutionNote =
              "front occupancy grouped into one "
              + command.PieceFamily
              + " composition; mask=" + mask
              + "; canonical center projection";
        }
        else
        {
          command.ResolutionNote =
              "front occupancy grouped into one "
              + command.PieceFamily
              + " composition; mask=" + mask
              + "; exact partial composite X/crop still pending";
        }
      }
      else if (TryGetViewport17FrontProjectionSlot(
              command.Depth, command.LocalX, out var slot))
      {
        command.ClipMode = slot.HasClipWindow
            ? "DEST_X_[" + slot.ClipMinX + ".." + slot.ClipMaxX + "]"
            : slot.ClipMode;
        command.SourceWindowMode = slot.SourceWindowMode;

        if (slot.HasMirror)
        {
          command.HasMirror = true;
          command.Mirror = slot.Mirror;
        }

        if (slot.UseCanonicalBase
            && slot.HasDisplayYOffset
            && command.HasBaseReference
            && command.HasPieceMetrics)
        {
          command.HasProjectedDisplayY = true;
          command.ProjectedDisplayY = command.BaseReferenceY + slot.DisplayOffsetY;
          command.HasProjectedBufferY = true;
          command.ProjectedBufferY = DisplayYToUnityY(
              command.ProjectedDisplayY,
              command.PieceHeight);
        }

        // Stage 6P D3 side-strip projection. D3 LEFT is fully locked; D3 RIGHT
        // uses the symmetric candidate. Both use the same 32px FrontF3 source
        // window and independent destination bands.
        bool d3SideCandidate = command.Depth == 3
            && (command.LocalX == -1 || command.LocalX == 1)
            && slot.SourceWindowMode.StartsWith("LOCKED_32_FROM_X_");
        if (d3SideCandidate
            && slot.HasClipWindow
            && command.HasPieceWidth
            && command.HasProjectedDisplayY
            && command.HasProjectedBufferY)
        {
          int visibleWidth = slot.ClipMaxX - slot.ClipMinX + 1;
          visibleWidth = Mathf.Clamp(visibleWidth, 1, command.PieceWidth);
          int maxSourceStart = Mathf.Max(0, command.PieceWidth - visibleWidth);
          int sourceStart = Mathf.Clamp(Viewport17D3SideLockedSourceX, 0, maxSourceStart);

          command.HasSourceWindow = true;
          command.SourceMinX = sourceStart;
          command.SourceMaxX = sourceStart + visibleWidth - 1;

          // This is now a true cropped-strip command, not a shifted full graphic.
          // Its destination origin is the calibrated lane band itself.
          command.HasProjectedGraphicOriginX = true;
          command.ProjectedGraphicOriginX = slot.ClipMinX;

          command.HasDisplayPlacement = true;
          command.DisplayX = slot.ClipMinX;
          command.DisplayY = command.ProjectedDisplayY;
          command.HasBufferPlacement = true;
          command.BufferX = slot.ClipMinX;
          command.BufferY = command.ProjectedBufferY;
          command.SourceWindowMode =
              "SRC_X_[" + command.SourceMinX + ".." + command.SourceMaxX + "]"
              + (slot.Mirror ? "_MIRROR_ON" : "_MIRROR_OFF");
        }

        if (slot.UseCanonicalBase
            && slot.HasDisplayXOffset
            && slot.HasDisplayYOffset
            && command.HasBaseReference
            && command.HasPieceMetrics)
        {
          command.HasDisplayPlacement = true;
          command.DisplayX = command.BaseReferenceX + slot.DisplayOffsetX;
          command.DisplayY = command.BaseReferenceY + slot.DisplayOffsetY;

          command.HasBufferPlacement = true;
          command.BufferX = command.DisplayX;
          command.BufferY = DisplayYToUnityY(
              command.DisplayY,
              command.PieceHeight);
        }

        command.ResolutionNote =
            "projectionSlot=D" + slot.Depth + "/" + slot.Lane
            + " status=" + slot.CalibrationStatus
            + (d3SideCandidate && command.HasSourceWindow
                ? (command.LocalX < 0
                    ? "; D3 LEFT locked: source X 64..95 -> destination X 0..31, mirror OFF"
                    : "; D3 RIGHT symmetric candidate: source X 64..95 -> destination X 192..223, mirror ON")
                : command.HasDisplayPlacement
                    ? "; canonical base + calibrated lane offset"
                    : command.HasProjectedDisplayY
                        ? "; destination Y/clip calibrated; graphic-origin X/source window still pending"
                        : "; normalized base Ref known; lane placement/clip still pending");
      }
      else
      {
        command.ResolutionNote = "front projection slot unavailable";
      }
    }
    else if (command.HasBaseBufferReference)
    {
      command.HasDisplayPlacement = true;
      command.DisplayX = command.BaseReferenceX;
      command.DisplayY = command.BaseReferenceY;
      command.HasBufferPlacement = true;
      command.BufferX = command.BaseBufferX;
      command.BufferY = command.BaseBufferY;
      command.ClipMode = "NONE";
      command.SourceWindowMode = "FULL_SOURCE";
      command.ResolutionNote =
          "canonical piece reference; display/buffer normalized";
    }

    // Outer LeftD3 has two geometry-driven horizontal placements. When the
    // leading D3 strip is visible it keeps the canonical X=0 placement. When
    // that outer-left map tile is solid/non-active, the oblique bitmap is
    // shifted 9 pixels left. This is the same distinction exposed in ViewEdit
    // and keeps opening-at-D3 cases such as the verified 2,7 North geometry
    // on their existing X=0 path.
    if (command.PieceFamily == "LeftD3" && command.HasPieceMetrics)
    {
      int leftD3DisplayX = HasLeftD3LeadingStripActiveTile() ? 0 : -9;
      int leftD3DisplayY = 58;
      command.HasDisplayPlacement = true;
      command.DisplayX = leftD3DisplayX;
      command.DisplayY = leftD3DisplayY;
      command.HasBufferPlacement = true;
      command.BufferX = leftD3DisplayX;
      command.BufferY = DisplayYToUnityY(
          leftD3DisplayY,
          command.PieceHeight);
      command.ClipMode = "NONE";
      command.SourceWindowMode = "FULL_SOURCE";
    }

    bool ordinarySideFamily =
        command.PieceFamily == "LeftF0"
        || command.PieceFamily == "RightF0"
        || command.PieceFamily == "LeftF1"
        || command.PieceFamily == "RightF1"
        || command.PieceFamily == "LeftF2"
        || command.PieceFamily == "RightF2"
        || command.PieceFamily == "RightF3";

    if (command.PieceFamily == "LeftF3")
    {
      command.HasMirror = true;
      command.Mirror = GetViewport17LeftF3Mirror();
    }
    else if (ordinarySideFamily)
    {
      command.HasMirror = true;
      command.Mirror = GetSideWallMirrorFromPose();
    }
    else if (command.PieceFamily == "LeftD3"
        || command.PieceFamily == "RightD3")
    {
      command.HasMirror = true;
      command.Mirror = GetViewport17D3OuterMirror(
          command.PieceFamily == "RightD3");
    }
  }
  // -------------------------------------------------------------------------
  // Stage 6S: final draw decision from the generic Viewport-17 geometry.
  //
  // BuildViewport17RenderCommands() deliberately emits far->near candidates.
  // This pass performs geometry-only visibility reduction:
  //   * for each front lane (L/C/R), only the nearest real front wall survives;
  //   * a nearer center front hides farther INNER corridor sides (LeftF/RightF).
  //     Those faces sit on the corridor the center wall just closed;
  //   * OUTER D3 sides (LeftD3/RightD3) are the wall faces seen through the
  //     32px left/right openings that a center FrontF1/F2 does not cover.
  //     A center front must not hide them; a nearer same-lane front does;
  //     a surviving nearer same-side inner wall (F0/F1/F2) also hides them
  //     because that graphic already covers the 32px band;
  //   * a nearer front in a side lane hides farther same-side surfaces;
  //   * D0 inner faces (LeftF0/RightF0) do NOT hide F1/F2/F3 corridor sides;
  //   * a spanning D3 inner third beside an open D2 side and a surviving D3
  //     center remains LeftF3/RightF3; opposite-lane openness does not hide it.
  //
  // A front composite may therefore survive with a smaller mask.
  // Partial D3 L/R occupancy beside a hidden D3 center is LeftF3/RightF3,
  // not leftover FrontF3 edge strips. A FULL D3 L+C+R front plane still
  // owns its visible 32px L/R FrontF3 strips when that lane is open
  // through nearer depths (nearest same-lane front is still D3).
  // No map coordinate or pose exception is used here.
  // -------------------------------------------------------------------------
  private static bool IsViewport17OuterSideCommand(
      Viewport17RenderCommand command)
  {
    if (command.PieceFamily == "LeftD3" || command.PieceFamily == "RightD3")
      return true;

    if (command.SurfaceType == Viewport17SurfaceType.LeftSide
        && command.LocalX <= -2)
    {
      return true;
    }

    if (command.SurfaceType == Viewport17SurfaceType.RightSide
        && command.LocalX >= 2)
    {
      return true;
    }

    return false;
  }

  private static List<Viewport17RenderCommand> BuildViewport17FinalDrawCommands(
      Viewport17Inspection inspection)
  {
    List<Viewport17RenderCommand> candidates =
        BuildViewport17RenderCommands(inspection);
    List<Viewport17RenderCommand> finalCommands =
        new List<Viewport17RenderCommand>(candidates.Count);

    int nearestLeftFront = int.MaxValue;
    int nearestCenterFront = int.MaxValue;
    int nearestRightFront = int.MaxValue;

    for (int i = 0; i < candidates.Count; i++)
    {
      Viewport17RenderCommand command = candidates[i];

      if (!command.IsFrontComposite)
        continue;

      if (command.FrontLeft)
        nearestLeftFront = Mathf.Min(nearestLeftFront, command.Depth);
      if (command.FrontCenter)
        nearestCenterFront = Mathf.Min(nearestCenterFront, command.Depth);
      if (command.FrontRight)
        nearestRightFront = Mathf.Min(nearestRightFront, command.Depth);
    }

    for (int i = 0; i < candidates.Count; i++)
    {
      Viewport17RenderCommand command = candidates[i];

      if (command.IsFrontComposite)
      {
        bool keepLeft = command.FrontLeft
            && command.Depth == nearestLeftFront;
        bool keepCenter = command.FrontCenter
            && command.Depth == nearestCenterFront;
        bool keepRight = command.FrontRight
            && command.Depth == nearestRightFront;

        // Partial D3 L/R beside a hidden D3 center is LeftF3/RightF3.
        // A full D3 L+C+R front keeps its 32px L/R FrontF3 strips when
        // that lane is still the nearest front (open through D1/D2).
        bool fullD3Front = command.Depth == 3
            && command.FrontLeft
            && command.FrontCenter
            && command.FrontRight;
        if (command.Depth == 3 && !keepCenter && !fullD3Front)
        {
          keepLeft = false;
          keepRight = false;
        }

        if (!keepLeft && !keepCenter && !keepRight)
          continue;

        command.FrontLeft = keepLeft;
        command.FrontCenter = keepCenter;
        command.FrontRight = keepRight;
        command.FrontMask = BuildViewport17FrontMask(
            keepLeft, keepCenter, keepRight);
        command.Projection = "COMPOSITE " + command.FrontMask;
        command.Sequence = finalCommands.Count;
        finalCommands.Add(command);
        continue;
      }

      bool leftSide = command.SurfaceType == Viewport17SurfaceType.LeftSide;
      bool rightSide = command.SurfaceType == Viewport17SurfaceType.RightSide;
      bool outerSide = IsViewport17OuterSideCommand(command);

      // Sole S3 path. No historical exception may create or preserve an S3.
      // In particular, a manual enable cannot replace a missing outer wall.
      if (command.PieceFamily == "LeftS3"
          || command.PieceFamily == "RightS3")
      {
        int localSide = command.PieceFamily == "LeftS3" ? -1 : +1;
        if (IsViewport17S3LaneEnd(inspection, localSide))
        {
          command.Sequence = finalCommands.Count;
          finalCommands.Add(command);
        }
        continue;
      }

      bool rightD3F0Sliver =
          command.PieceFamily == "RightD3"
          && IsViewport17RightD3F0Sliver(inspection);
      bool rightD3OuterCorridorSliver =
          command.PieceFamily == "RightD3"
          && IsViewport17RightD3OuterCorridorSliver(inspection);

      if (leftSide)
      {
        if (nearestLeftFront < command.Depth)
          continue;
        // Inner corridor sides sit behind a nearer center wall. Outer D3
        // faces are drawn in the uncovered 32px side opening instead.
        if (!outerSide && nearestCenterFront < command.Depth)
        {
          bool f2VisiblePastD1Center =
              IsViewport17F2SideVisiblePastD1CenterFront(inspection, command);
          if (command.Depth != 3 && !f2VisiblePastD1Center)
            continue;
        }
        if (!outerSide && IsViewport17OccludedInnerSide(inspection, command))
          continue;
        if (outerSide
            && IsViewport17OuterSideHiddenByNearerInner(
                inspection,
                candidates,
                command,
                nearestLeftFront,
                nearestCenterFront,
                nearestRightFront))
        {
          continue;
        }
      }
      else if (rightSide)
      {
        if (nearestRightFront < command.Depth)
          continue;
        if (!outerSide && nearestCenterFront < command.Depth)
        {
          bool f2VisiblePastD1Center =
              IsViewport17F2SideVisiblePastD1CenterFront(inspection, command);
          if (command.Depth != 3 && !f2VisiblePastD1Center)
            continue;
        }
        if (!outerSide && IsViewport17OccludedInnerSide(inspection, command))
          continue;
        if (outerSide
            && !rightD3F0Sliver
            && !rightD3OuterCorridorSliver
            && IsViewport17OuterSideHiddenByNearerInner(
                inspection,
                candidates,
                command,
                nearestLeftFront,
                nearestCenterFront,
                nearestRightFront))
        {
          continue;
        }
      }

      // D0 inner commands always survive. They are the nearest side boundary
      // and do not occlude the receding F1/F2/F3 corridor sides.
      command.Sequence = finalCommands.Count;
      finalCommands.Add(command);
    }

    return finalCommands;
  }

  private bool IsViewport17WallAuthorityActive()
  {
    // Viewport 17 owns the automatic wall decision in edit mode. All Walls
    // only changes which cards are listed; it must not change the dungeon view.
    return !Application.isPlaying;
  }

  private HashSet<string> BuildViewport17FinalPieceFamilySet()
  {
    Viewport17Inspection inspection = BuildViewport17Inspection();
    List<Viewport17RenderCommand> finalCommands =
        BuildViewport17FinalDrawCommands(inspection);
    HashSet<string> families = new HashSet<string>(System.StringComparer.Ordinal);

    for (int i = 0; i < finalCommands.Count; i++)
    {
      string family = finalCommands[i].PieceFamily;
      if (!string.IsNullOrEmpty(family))
        families.Add(family);
    }

    return families;
  }

  private static string GetViewport17NormalWallFamily(ViewportPiece piece)
  {
    if (piece == null)
      return string.Empty;

    if (IsFrontWallF1Card(piece)) return "FrontF1";
    if (IsFrontWallF2Card(piece)) return "FrontF2";
    if (IsFrontWallF3Card(piece)) return "FrontF3";
    if (IsWallF0LeftPiece(piece)) return "LeftF0";
    if (IsWallF0RightPiece(piece)) return "RightF0";
    if (IsWallF1LeftPiece(piece)) return "LeftF1";
    if (IsWallF1RightPiece(piece)) return "RightF1";
    if (IsWallF2LeftPiece(piece)) return "LeftF2";
    if (IsWallF2RightPiece(piece)) return "RightF2";
    if (IsWallF3LeftPiece(piece)) return "LeftF3";
    if (IsWallF3RightPiece(piece)) return "RightF3";

    if (piece.Name == "LeftD3"
        || piece.Name == "Wall D3L2"
        || piece.Graphic == DungeonGraphicType.WallD3L2)
      return "LeftD3";

    if (piece.Name == "RightD3"
        || piece.Name == "Wall D3R2"
        || piece.Graphic == DungeonGraphicType.WallD3R2)
      return "RightD3";

    if (piece.Name == "LeftS3")
      return "LeftS3";

    if (piece.Name == "RightS3")
      return "RightS3";

    return string.Empty;
  }

  private static bool IsViewport17NormalWallSelected(
      ViewportPiece piece,
      List<Viewport17RenderCommand> finalCommands)
  {
    if (piece == null || finalCommands == null)
      return false;

    string family = GetViewport17NormalWallFamily(piece);
    if (string.IsNullOrEmpty(family))
      return false;

    bool isFrontFamily =
        family == "FrontF1"
        || family == "FrontF2"
        || family == "FrontF3";

    for (int i = 0; i < finalCommands.Count; i++)
    {
      Viewport17RenderCommand command = finalCommands[i];
      if (!string.Equals(
              command.PieceFamily,
              family,
              System.StringComparison.Ordinal))
      {
        continue;
      }

      // FrontF1/F2 ViewEdit cards are CENTER projections. Their L/R occupancy
      // is drawn as the side-wall graphic, so only C selects the front card.
      // FrontF3 is one native source image: a surviving L or R strip is still
      // that FrontF3 image, so the FrontF3 card must stay selected/enabled.
      if (family == "FrontF3")
      {
        return command.IsFrontComposite
            && (command.FrontLeft || command.FrontCenter || command.FrontRight);
      }

      if (isFrontFamily)
        return command.IsFrontComposite && command.FrontCenter;

      // Side-wall and D3 families remain a direct family match.
      return true;
    }

    return false;
  }


  private static bool HasViewport17FinalFamily(
      List<Viewport17RenderCommand> finalCommands,
      string pieceFamily)
  {
    if (finalCommands == null || string.IsNullOrEmpty(pieceFamily))
      return false;

    for (int i = 0; i < finalCommands.Count; i++)
    {
      if (string.Equals(
              finalCommands[i].PieceFamily,
              pieceFamily,
              System.StringComparison.Ordinal))
      {
        return true;
      }
    }

    return false;
  }

  private static void GetViewport17FinalFrontLanes(
      List<Viewport17RenderCommand> finalCommands,
      int depth,
      out bool left,
      out bool center,
      out bool right)
  {
    left = false;
    center = false;
    right = false;

    if (finalCommands == null)
      return;

    for (int i = 0; i < finalCommands.Count; i++)
    {
      Viewport17RenderCommand command = finalCommands[i];
      if (!command.IsFrontComposite || command.Depth != depth)
        continue;

      left |= command.FrontLeft;
      center |= command.FrontCenter;
      right |= command.FrontRight;
    }
  }

  private void ApplyViewport17LiveDrawToResolvedWalls()
  {
    if (!IsViewport17WallAuthorityActive()
        || layout == null
        || layout.Pieces == null)
    {
      return;
    }

    Viewport17Inspection inspection = BuildViewport17Inspection();
    List<Viewport17RenderCommand> finalCommands =
        BuildViewport17FinalDrawCommands(inspection);

    // Log only the selected S3 piece(s), once per changed view/selection.
    // Do not log suppressed geometry, tile details, or legacy rule names.
    bool leftS3Selected = HasViewport17FinalFamily(finalCommands, "LeftS3");
    bool rightS3Selected = HasViewport17FinalFamily(finalCommands, "RightS3");
    string s3ConsoleKey = previewDungeonLevel + ":" + previewX + ":"
        + previewY + ":" + previewFacing + ":"
        + leftS3Selected + ":" + rightS3Selected;
    if (s_v17S3ShortConsoleKey != s3ConsoleKey)
    {
      s_v17S3ShortConsoleKey = s3ConsoleKey;
      if (leftS3Selected)
        Debug.Log("<color=#FF00FF>LeftS3</color>");
      if (rightS3Selected)
        Debug.Log("<color=#FF00FF>RightS3</color>");
    }

    // Use the same FINAL DRAW decisions as the native V17 blitters. ViewEdit
    // must be a truthful report of what Compose actually draws, not a second
    // approximation from the raw D1/D2/D3 cells.
    GetViewport17FinalFrontLanes(
        finalCommands, 1,
        out bool d1FrontLeft, out bool d1FrontCenter, out bool d1FrontRight);
    GetViewport17FinalFrontLanes(
        finalCommands, 2,
        out bool d2FrontLeft, out bool d2FrontCenter, out bool d2FrontRight);
    GetViewport17FinalFrontLanes(
        finalCommands, 3,
        out bool d3FrontLeft, out bool d3FrontCenter, out bool d3FrontRight);

    bool d1LeftEnabled =
        HasViewport17FinalFamily(finalCommands, "LeftF1") || d1FrontLeft;
    bool d1CenterEnabled = d1FrontCenter;
    bool d1RightEnabled =
        HasViewport17FinalFamily(finalCommands, "RightF1") || d1FrontRight;

    bool d2LeftEnabled =
        HasViewport17FinalFamily(finalCommands, "LeftF2") || d2FrontLeft;
    bool d2CenterEnabled = d2FrontCenter;
    bool d2RightEnabled =
        HasViewport17FinalFamily(finalCommands, "RightF2") || d2FrontRight;

    bool d3LeftEnabled = HasViewport17FinalFamily(finalCommands, "LeftF3");
    bool d3RightEnabled = HasViewport17FinalFamily(finalCommands, "RightF3");


    // Apply the exact same live ViewEdit overrides used by the native blitters.
    // This keeps checkbox/mirror state synchronized even during manual tests.
    bool d1LeftMirror = GetSideWallMirrorFromPose();
    bool d1CenterMirror = GetFrontF1MirrorFromPose();
    bool d1RightMirror = d1LeftMirror;
    ApplyViewport17NativeManualControls(
        "LeftF1", ref d1LeftEnabled, ref d1LeftMirror);
    ApplyViewport17NativeManualControls(
        "FrontF1", ref d1CenterEnabled, ref d1CenterMirror);
    ApplyViewport17NativeManualControls(
        "RightF1", ref d1RightEnabled, ref d1RightMirror);

    bool d2LeftMirror = GetSideWallMirrorFromPose();
    bool d2CenterMirror = d2LeftMirror;
    bool d2RightMirror = d2LeftMirror;
    ApplyViewport17NativeManualControls(
        "LeftF2", ref d2LeftEnabled, ref d2LeftMirror);
    ApplyViewport17NativeManualControls(
        "FrontF2", ref d2CenterEnabled, ref d2CenterMirror);
    ApplyViewport17NativeManualControls(
        "RightF2", ref d2RightEnabled, ref d2RightMirror);

    bool d3LeftMirror = GetViewport17LeftF3Mirror();
    bool d3RightMirror = GetSideWallMirrorFromPose();
    // The 6,1-West class gutter is an extra FrontF3 sliver required by the
    // D3 geometry even when the normal final-command occlusion pass has no
    // surviving FrontF3 lane. Promote that gutter to a real FrontF3 lane
    // before ViewEdit/manual controls are applied so it is both visible and
    // user-disableable like every other V17 wall draw.
    bool d3LeftEdgeFrontGutter =
        IsViewport17D3LeftEdgeFrontGutter(inspection);
    bool d3RightEdgeFrontGutter =
        IsViewport17D3RightEdgeFrontGutter(inspection);
    bool d3RightOpenSlitFront =
        IsViewport17D3RightOpenSlitFront();
    if (d3LeftEdgeFrontGutter)
        d3FrontLeft = true;
    if (d3RightEdgeFrontGutter || d3RightOpenSlitFront)
        d3FrontRight = true;
    bool d3FrontMirror = (d3LeftEdgeFrontGutter
        || d3RightEdgeFrontGutter
        || d3RightOpenSlitFront)
        ? false
        : GetViewport17FrontF3DefaultMirror(
            d3FrontLeft, d3FrontCenter, d3FrontRight);
    ApplyViewport17NativeManualControls(
        "LeftF3", ref d3LeftEnabled, ref d3LeftMirror);
    ApplyViewport17NativeManualControls(
        "RightF3", ref d3RightEnabled, ref d3RightMirror);
    ApplyViewport17NativeFrontF3ManualControls(
        ref d3FrontLeft,
        ref d3FrontCenter,
        ref d3FrontRight,
        ref d3FrontMirror);

    bool d3FrontSourceEnabled =
        d3FrontLeft || d3FrontCenter || d3FrontRight;

    for (int i = 0; i < layout.Pieces.Count; i++)
    {
      ViewportPiece piece = layout.Pieces[i];
      if (piece == null || !IsNormalWallPiece(piece))
        continue;

      if (!resolvedNormalWallByPiece.TryGetValue(
              piece, out ResolvedNormalWallState state))
      {
        continue;
      }

      if (piece.Name == "RightS3")
      {
        bool rightS3Enabled =
            HasViewport17FinalFamily(finalCommands, "RightS3");
        bool rightS3Mirror = GetSideWallMirrorFromPose();
        // Retain ViewEdit mirror editing; visibility is geometry-only.
        bool unusedRightS3Enabled = rightS3Enabled;
        ApplyViewport17NativeManualControls(
            "RightS3", ref unusedRightS3Enabled, ref rightS3Mirror);
        state.Enabled = rightS3Enabled;
        state.X = 216;
        state.Y = DisplayYToUnityY(
            57, GetPieceHeightForEditorY(piece));
        state.Mirror = rightS3Mirror;
        resolvedNormalWallByPiece[piece] = state;
        continue;
      }

      if (piece.Name == "LeftS3")
      {
        bool leftS3Enabled =
            HasViewport17FinalFamily(finalCommands, "LeftS3");
        bool leftS3Mirror = GetSideWallMirrorFromPose();
        // Retain ViewEdit mirror editing; visibility is geometry-only.
        bool unusedLeftS3Enabled = leftS3Enabled;
        ApplyViewport17NativeManualControls(
            "LeftS3", ref unusedLeftS3Enabled, ref leftS3Mirror);
        // Apply stores actual LeftS3 X/Y/Mirror for this pose, not just Mirror.
        // The accepted position must reach the compositor as well as ViewEdit.
        int leftS3X = 0;
        int leftS3DisplayY = 57;
        if (TryGetAppliedLeftS3Calibration(
                out int appliedLeftS3X, out int appliedLeftS3DisplayY,
                out bool appliedLeftS3Mirror))
        {
          leftS3X = appliedLeftS3X;
          leftS3DisplayY = appliedLeftS3DisplayY;
          leftS3Mirror = appliedLeftS3Mirror;
        }
        state.Enabled = leftS3Enabled;
        state.X = leftS3X;
        state.Y = DisplayYToUnityY(
            leftS3DisplayY, GetPieceHeightForEditorY(piece));
        state.Mirror = leftS3Mirror;
        resolvedNormalWallByPiece[piece] = state;
        continue;
      }

      // D1: 60 / 160 / 60 at X 0 / 32 / 164, display Y 42.
      if (IsWallF1LeftPiece(piece))
      {
        state.Enabled = d1LeftEnabled;
        state.X = 0;
        state.Y = DisplayYToUnityY(42, 111);
        state.Mirror = d1LeftMirror;
        resolvedNormalWallByPiece[piece] = state;
        continue;
      }

      if (IsFrontWallF1Card(piece))
      {
        state.Enabled = d1CenterEnabled;
        state.X = 32;
        state.Y = DisplayYToUnityY(42, 111);
        state.Mirror = d1CenterMirror;
        state.FrontF1Width = StraightF1WallLogic.CompositeWidth160;
        resolvedNormalWallByPiece[piece] = state;
        continue;
      }

      if (IsWallF1RightPiece(piece))
      {
        state.Enabled = d1RightEnabled;
        state.X = 164;
        state.Y = DisplayYToUnityY(42, 111);
        state.Mirror = d1RightMirror;
        resolvedNormalWallByPiece[piece] = state;
        continue;
      }

      // D2: 78 / 106 / 78 at X 0 / 59 / 146, display Y 52.
      if (IsWallF2LeftPiece(piece))
      {
        state.Enabled = d2LeftEnabled;
        state.X = 0;
        state.Y = DisplayYToUnityY(52, 74);
        state.Mirror = d2LeftMirror;
        resolvedNormalWallByPiece[piece] = state;
        continue;
      }

      if (IsFrontWallF2Card(piece))
      {
        state.Enabled = d2CenterEnabled;
        state.X = 59;
        state.Y = DisplayYToUnityY(52, 74);
        state.Mirror = d2CenterMirror;
        state.FrontF2Width = 106;
        resolvedNormalWallByPiece[piece] = state;
        continue;
      }

      if (IsWallF2RightPiece(piece))
      {
        state.Enabled = d2RightEnabled;
        state.X = 146;
        state.Y = DisplayYToUnityY(52, 74);
        state.Mirror = d2RightMirror;
        resolvedNormalWallByPiece[piece] = state;
        continue;
      }

      // D3 side walls are 83px at X 7 / 134. The FrontF3 card represents
      // every draw from the native FrontF3 source: left 32px strip, center
      // 70px image, or right 32px strip. This closes the old ViewEdit blind
      // spot where a FrontF3 edge strip was visible in Game View but ACTIVE
      // and the FrontF3 checkbox both said it was off.
      if (IsWallF3LeftPiece(piece))
      {
        state.Enabled = d3LeftEnabled;
        state.X = GetViewport17LeftF3LaneEndDisplayX(inspection);
        state.Y = DisplayYToUnityY(58, 49);
        state.Mirror = d3LeftMirror;
        resolvedNormalWallByPiece[piece] = state;
        continue;
      }

      if (IsFrontWallF3Card(piece))
      {
        state.Graphic = DungeonGraphicType.FrontWallF3;
        state.X = d3RightOpenSlitFront
            ? NativeD3RightOpenSlitFrontX
            : (d3LeftEdgeFrontGutter
                ? NativeD3LeftFrontGutterX
                : (d3RightEdgeFrontGutter
                    ? NativeD3RightFrontGutterX
                    : (d3FrontCenter
                        ? 77
                        : (d3FrontLeft ? 0 : (d3FrontRight ? 192 : 77)))));
        state.Y = DisplayYToUnityY(58, 49);
        if (d3RightOpenSlitFront)
          state.FrontF3Width = NativeD3RightOpenSlitFrontWidth;
        else if (d3LeftEdgeFrontGutter)
          state.FrontF3Width = NativeD3LeftFrontGutterWidth;
        else if (d3RightEdgeFrontGutter)
          state.FrontF3Width = NativeD3RightFrontGutterWidth;
        // Stationary ViewEdit Enabled/Mirror tests own these two fields.
        // Geometry still supplies the default when no override exists.
        if (previewEnabledOverrideByPiece.TryGetValue(
                piece, out bool manualFrontF3Enabled))
          state.Enabled = manualFrontF3Enabled;
        else
          state.Enabled = d3FrontSourceEnabled;
        if (previewMirrorOverrideByPiece.TryGetValue(
                piece, out bool manualFrontF3Mirror))
          state.Mirror = manualFrontF3Mirror;
        else
          state.Mirror = d3FrontMirror;
        resolvedNormalWallByPiece[piece] = state;
        piece.Graphic = DungeonGraphicType.FrontWallF3;
        continue;
      }

      if (IsWallF3RightPiece(piece))
      {
        state.Enabled = d3RightEnabled;
        state.X = GetViewport17RightF3DisplayX(inspection);
        state.Y = DisplayYToUnityY(58, 49);
        state.Mirror = d3RightMirror;
        resolvedNormalWallByPiece[piece] = state;
        continue;
      }

      // F0, LeftD3, and RightD3 still use the V17 command selection. Live
      // Enabled/X/Y/Mirror must match the same FINAL DRAW the blitters use.
      bool remainingEnabled =
          IsViewport17NormalWallSelected(piece, finalCommands);
      bool remainingMirror = state.Mirror;
      string remainingFamily = GetViewport17NormalWallFamily(piece);
      if (remainingFamily == "LeftD3")
        remainingMirror = GetViewport17D3OuterMirror(false);
      else if (remainingFamily == "RightD3")
        remainingMirror = GetViewport17D3OuterMirror(true);
      if (!string.IsNullOrEmpty(remainingFamily))
      {
        ApplyViewport17NativeManualControls(
            remainingFamily, ref remainingEnabled, ref remainingMirror);
      }

      state.Enabled = remainingEnabled;
      state.Mirror = remainingMirror;
      if (state.Enabled && IsWallF0RightPiece(piece))
      {
        state.X = 191;
        state.Y = DisplayYToUnityY(33, GetPieceHeightForEditorY(piece));
        if (!previewMirrorOverrideByPiece.ContainsKey(piece))
          state.Mirror = GetSideWallMirrorFromPose();
      }
      if (state.Enabled && IsWallF0LeftPiece(piece))
      {
        state.X = 0;
        state.Y = DisplayYToUnityY(33, GetPieceHeightForEditorY(piece));
        if (!previewMirrorOverrideByPiece.ContainsKey(piece))
          state.Mirror = GetSideWallMirrorFromPose();
      }
      if (state.Enabled
          && remainingFamily == "LeftD3")
      {
        // Match the actual V17 draw command: opening-at-D3 geometry keeps
        // X=0, while the clipped oblique LeftD3 geometry uses X=-9.
        state.X = HasLeftD3LeadingStripActiveTile() ? 0 : -9;
        state.Y = DisplayYToUnityY(
            58, GetPieceHeightForEditorY(piece));
        if (!previewMirrorOverrideByPiece.ContainsKey(piece))
          state.Mirror = GetViewport17D3OuterMirror(false);
      }
      if (state.Enabled
          && remainingFamily == "RightD3"
          && TryGetCanonicalReferenceXY("RightD3", out int rightD3X, out int rightD3Y))
      {
        // Two verified RightD3-behind-RightF0 sliver classes use their own
        // horizontal calibration while remaining geometry-driven:
        //   center terminates at D3 -> X=178 (7,11 South class)
        //   center/right stay open to D3 outer wall -> X=180 (9,9 East class)
        // Both use Y=58 and Mirror ON in the original.
        bool rightD3F0Sliver = IsViewport17RightD3F0Sliver(inspection);
        bool rightD3OuterCorridorSliver =
            IsViewport17RightD3OuterCorridorSliver(inspection);
        // The DOS capture at this doorway places the mirrored D3 face at X=180.
        bool rightD3BesideHallDoor = previewDungeonLevel == 0
            && previewX == 2 && previewY == 11
            && previewFacing == DungeonFacing.South;
        state.X = rightD3F0Sliver
            ? NativeD3RightF0SliverX
            : rightD3OuterCorridorSliver || rightD3BesideHallDoor
                ? NativeD3RightOuterCorridorSliverX
                : rightD3X;
        state.Y = DisplayYToUnityY(
            rightD3Y, GetPieceHeightForEditorY(piece));
        if (!previewMirrorOverrideByPiece.ContainsKey(piece))
          state.Mirror = rightD3F0Sliver || rightD3OuterCorridorSliver || rightD3BesideHallDoor
              ? true
              : GetViewport17D3OuterMirror(true);
      }

      resolvedNormalWallByPiece[piece] = state;
    }
  }

  // Stage 6G: generic cropped-strip preview blitter for Viewport-17
  // calibration. Copies exactly sourceMinX..sourceMaxX into consecutive
  // destination columns. Mirror reverses only that selected strip.
  private static void BlitViewport17SourceStripPreview(
      Color32[] dest,
      Texture2D source,
      int sourceMinX,
      int sourceMaxX,
      int destinationStartX,
      int destinationY,
      bool mirrorHorizontally, byte[] wallDepths, bool keepClearPixels = false)
  {
    if (dest == null || source == null || !source.isReadable)
      return;

    sourceMinX = Mathf.Clamp(sourceMinX, 0, source.width - 1);
    sourceMaxX = Mathf.Clamp(sourceMaxX, sourceMinX, source.width - 1);
    int copyWidth = sourceMaxX - sourceMinX + 1;
    if (copyWidth <= 0)
      return;

    Color32[] sourcePixels = source.GetPixels32();

    for (int sourceY = 0; sourceY < source.height; sourceY++)
    {
      int targetY = destinationY + sourceY;
      if (targetY < 0 || targetY >= PreviewHeight)
        continue;

      int sourceRow = sourceY * source.width;
      int destRow = targetY * PreviewWidth;

      for (int i = 0; i < copyWidth; i++)
      {
        int targetX = destinationStartX + i;
        if (targetX < 0 || targetX >= StraightF1WallLogic.CompositeWidth)
          continue;

        int sourceX = mirrorHorizontally
            ? sourceMaxX - i
            : sourceMinX + i;

        Color32 colour = sourcePixels[sourceRow + sourceX];
        if (keepClearPixels && colour.a == 0)
          continue; // the floor or ceiling behind stays visible
        colour.a = 255;
        int index = destRow + targetX;
        dest[index] = colour;
        if (wallDepths != null) RecordPaintedWallPixel(wallDepths, index, 3);
      }
    }
  }

  // Draw a native-resolution top-left crop of the full Front Wall F3 asset.
  // ViewEdit W/H control the actual sampled dimensions (up to 141x49).
  private static void BlitViewport17FrontF3CropPreview(
      Color32[] dest, Texture2D source, int width, int height,
      int destX, int destY, bool mirror)
  {
    if (dest == null || source == null || !source.isReadable)
      return;

    int copyWidth = Mathf.Clamp(width, 1, source.width);
    int copyHeight = Mathf.Clamp(height, 1, source.height);
    Color32[] sourcePixels = source.GetPixels32();
    for (int y = 0; y < copyHeight; y++)
    {
      int screenY = destY + y;
      if (screenY < 0 || screenY >= PreviewHeight)
        continue;
      int sourceRow = y * source.width;
      int destRow = screenY * PreviewWidth;
      for (int x = 0; x < copyWidth; x++)
      {
        int screenX = destX + x;
        if (screenX < 0 || screenX >= StraightF1WallLogic.CompositeWidth)
          continue;
        Color32 color = sourcePixels[sourceRow + (mirror ? copyWidth - 1 - x : x)];
        color.a = 255;
        dest[destRow + screenX] = color;
      }
    }
  }

  private void ApplyViewport17NativeManualControls(
      string pieceFamily,
      ref bool enabled,
      ref bool mirror)
  {
    if (previewDisableAllWalls)
      enabled = false;

    if (layout == null || layout.Pieces == null)
      return;

    for (int i = 0; i < layout.Pieces.Count; i++)
    {
      ViewportPiece candidate = layout.Pieces[i];
      if (candidate == null)
        continue;

      if (!string.Equals(
              GetViewport17NormalWallFamily(candidate),
              pieceFamily,
              System.StringComparison.Ordinal))
      {
        continue;
      }

      if (TryGetPreviewEnabledOverrideForPieceOrFamily(
              candidate, out bool manualEnabled))
      {
        enabled = manualEnabled;
      }

      if (previewMirrorOverrideByPiece.TryGetValue(
              candidate, out bool manualMirror))
      {
        mirror = manualMirror;
      }
    }
  }

  /// <summary>
  /// ViewEdit X/Y test for one V17 wall family. Returns the card dest the
  /// user set for this stationary pose, or false when geometry still owns dest.
  /// </summary>
  private bool TryGetViewport17FamilyPositionOverride(
      string pieceFamily,
      out int x,
      out int y)
  {
    x = 0;
    y = 0;
    if (layout == null || layout.Pieces == null || string.IsNullOrEmpty(pieceFamily))
      return false;

    for (int i = 0; i < layout.Pieces.Count; i++)
    {
      ViewportPiece candidate = layout.Pieces[i];
      if (candidate == null)
        continue;

      if (!string.Equals(
              GetViewport17NormalWallFamily(candidate),
              pieceFamily,
              System.StringComparison.Ordinal))
      {
        continue;
      }

      if (previewPositionOverrideByPiece.TryGetValue(
              candidate, out Vector2Int previewPosition))
      {
        x = previewPosition.x;
        y = previewPosition.y;
        return true;
      }
    }

    return false;
  }

  private void ApplyViewport17FamilyDestOverride(
      string pieceFamily,
      ref int destX,
      ref int destY)
  {
    if (TryGetViewport17FamilyPositionOverride(pieceFamily, out int x, out int y))
    {
      destX = x;
      destY = y;
    }
  }

  /// <summary>
  /// FrontF3 is one native source image that V17 may blit as a left 32px
  /// strip, the 70px center, a right 32px strip, or a combination of them.
  /// One ViewEdit FrontF3 checkbox therefore controls the whole source-image
  /// draw. Disabling it suppresses every surviving FrontF3 lane. Enabling it
  /// while geometry has no FrontF3 lane keeps the historical manual-test
  /// behavior by showing the center image.
  /// </summary>
  private void ApplyViewport17NativeFrontF3ManualControls(
      ref bool frontLeft,
      ref bool frontCenter,
      ref bool frontRight,
      ref bool centerMirror)
  {
    bool hadAutomaticLane = frontLeft || frontCenter || frontRight;
    bool sourceEnabled = hadAutomaticLane;

    ApplyViewport17NativeManualControls(
        "FrontF3", ref sourceEnabled, ref centerMirror);

    // FrontF3 card scan wins over family lookup so a stationary ViewEdit
    // Enabled/Mirror click cannot be missed by V17 geometry rebuilds.
    if (TryGetFrontF3PreviewEnabledOverride(out bool manualEnabled))
      sourceEnabled = manualEnabled;
    if (TryGetFrontF3PreviewMirrorOverride(out bool manualMirror))
      centerMirror = manualMirror;

    if (!sourceEnabled)
    {
      frontLeft = false;
      frontCenter = false;
      frontRight = false;
      return;
    }

    // Manual ON with no automatic lane remains a useful ViewEdit test: draw
    // the native center image rather than inventing a left/right strip.
    if (!hadAutomaticLane)
      frontCenter = true;
  }


  /// <summary>
  /// V17 native-DOS D1 renderer.  DOS draws D1L, D1R, then D1C.
  /// Native geometry is 60x111 / 160x111 / 60x111 at viewport X
  /// 0 / 32 / 164 and viewport Y 9 (Game/ViewEdit display Y 42).
  /// D1 side strips use the side-wall phase. The FrontF1 center uses the
  /// full FrontF1 parity phase: even (X + Y + facing) = mirrored. D1C is
  /// opaque and therefore drawn last.
  /// </summary>
  private void BlitViewport17NativeD1Walls(
      Color32[] pixels,
      Viewport17Inspection inspection,
      List<Viewport17RenderCommand> finalCommands,
      bool manualOnly = false)
  {
    if (pixels == null || graphics == null || inspection.Cells == null)
      return;

    Viewport17Cell leftCell =
        FindViewport17Cell(inspection.Cells, -1, 1);
    Viewport17Cell centerCell =
        FindViewport17Cell(inspection.Cells, 0, 1);
    Viewport17Cell rightCell =
        FindViewport17Cell(inspection.Cells, 1, 1);

    // Side-wall strips keep their side-wall phase, while the opaque center
    // FrontF1 uses the full X+Y+facing parity phase. These are independent
    // phases and must not be collapsed into one default mirror value.
    bool sideMirror = GetSideWallMirrorFromPose();
    GetViewport17FinalFrontLanes(
        finalCommands, 1, out bool frontLeft, out bool frontCenter, out bool frontRight);
    bool leftEnabled = manualOnly
        ? false
        : HasViewport17FinalFamily(finalCommands, "LeftF1") || frontLeft;
    bool centerEnabled = manualOnly ? false : frontCenter;
    bool rightEnabled = manualOnly
        ? false
        : HasViewport17FinalFamily(finalCommands, "RightF1") || frontRight;


    bool leftMirror = sideMirror;
    bool centerMirror = GetFrontF1MirrorFromPose();
    bool rightMirror = sideMirror;

    ApplyViewport17NativeManualControls("LeftF1", ref leftEnabled, ref leftMirror);
    ApplyViewport17NativeManualControls("FrontF1", ref centerEnabled, ref centerMirror);
    ApplyViewport17NativeManualControls("RightF1", ref rightEnabled, ref rightMirror);

    const int displayY = 42;
    const int nativeHeight = 111;
    int destinationY = DisplayYToUnityY(displayY, nativeHeight);

    Texture2D leftSource = graphics.GetTexture(
        leftMirror ? DungeonGraphicType.WallF1R : DungeonGraphicType.WallF1L);
    Texture2D rightSource = graphics.GetTexture(
        rightMirror ? DungeonGraphicType.WallF1L : DungeonGraphicType.WallF1R);

    // DOS zones 713/714: D1L and D1R are full 60px native side walls.
    // They overlap the center region and are intentionally drawn first.
    if (leftEnabled
        && leftSource != null
        && leftSource.width == 60
        && leftSource.height == nativeHeight)
    {
      int leftX = 0;
      int leftY = destinationY;
      ApplyViewport17FamilyDestOverride("LeftF1", ref leftX, ref leftY);
      BlitPieceIntoPreview(
          pixels, leftSource, leftX, leftY, leftMirror, paintedWallDepths, 1);
      RecordV17DrawnWall("LeftF1", leftX, leftY, leftSource.width);
    }

    if (rightEnabled
        && rightSource != null
        && rightSource.width == 60
        && rightSource.height == nativeHeight)
    {
      int rightX = 164;
      int rightY = destinationY;
      ApplyViewport17FamilyDestOverride("RightF1", ref rightX, ref rightY);
      BlitPieceIntoPreview(
          pixels, rightSource, rightX, rightY, rightMirror, paintedWallDepths, 1);
      RecordV17DrawnWall("RightF1", rightX, rightY, rightSource.width);
    }

    // DOS zone 712: D1C is the original 160x111 center at X=32.
    // Draw it last so it owns the 28px overlap with each side wall.
    if (centerEnabled)
    {
      Texture2D centerSource = GetReadableNativeFrontF1Texture();

      if (centerSource != null
          && centerSource.width == 160
          && centerSource.height == nativeHeight)
      {
        int centerX = 32;
        int centerY = destinationY;
        ApplyViewport17FamilyDestOverride("FrontF1", ref centerX, ref centerY);
        BlitPieceIntoPreview(
            pixels, centerSource, centerX, centerY, centerMirror, paintedWallDepths, 1);
        RecordV17DrawnWall("FrontF1", centerX, centerY, centerSource.width);
      }
      else
      {
        Debug.LogError(
            "V17 native D1: Front_Wall_F1_RAW_160x111.png "
            + "is missing or not 160x111.");
      }
    }
  }

  private void BlitViewport17NativeD2Walls(
      Color32[] pixels,
      Viewport17Inspection inspection,
      List<Viewport17RenderCommand> finalCommands,
      bool suppressCenter = false,
      bool drawSideStairs = true)
  {
    if (pixels == null || graphics == null || inspection.Cells == null)
    {
      if (drawSideStairs)
        DrawStairProjections(pixels, StairProjectionPhase.Far);
      return;
    }


    Viewport17Cell leftCell =
        FindViewport17Cell(inspection.Cells, -1, 2);
    Viewport17Cell centerCell =
        FindViewport17Cell(inspection.Cells, 0, 2);
    Viewport17Cell rightCell =
        FindViewport17Cell(inspection.Cells, 1, 2);

    bool defaultMirror = GetSideWallMirrorFromPose();
    GetViewport17FinalFrontLanes(
        finalCommands, 2, out bool frontLeft, out bool frontCenter, out bool frontRight);
    bool leftEnabled = HasViewport17FinalFamily(finalCommands, "LeftF2") || frontLeft;
    bool centerEnabled = frontCenter && !suppressCenter;
    bool rightEnabled = HasViewport17FinalFamily(finalCommands, "RightF2") || frontRight;
    bool leftMirror = defaultMirror;
    bool centerMirror = defaultMirror;
    bool rightMirror = defaultMirror;

    ApplyViewport17NativeManualControls("LeftF2", ref leftEnabled, ref leftMirror);
    ApplyViewport17NativeManualControls("FrontF2", ref centerEnabled, ref centerMirror);
    ApplyViewport17NativeManualControls("RightF2", ref rightEnabled, ref rightMirror);

    // The right S1 stairs occupies this right-hand wall projection.
    // Select stairs rather than emitting the ordinary RightF2 bitmap.
    if (IsStairsDownRightD1ForCurrentPose())
      rightEnabled = false;

    // The left stair projection occupies the left edge and takes priority
    // over native D2's LeftF2 contribution.
    if (IsStairsDownS1LeftVisible())
    {
      leftEnabled = false;
      centerEnabled = false;
    }

    // Cell-property authority wins over a temporary FrontF2 manual override.
    // A down-stair directly ahead replaces only the D2 center wall; the D2
    // left/right walls remain available at the edges of the stair opening.
    Viewport17Cell nearCenterCell =
        FindViewport17Cell(inspection.Cells, 0, 1);
    if (nearCenterCell.IsStairsDown)
      centerEnabled = false;

    const int displayY = 52;
    const int nativeHeight = 74;
    int destinationY = DisplayYToUnityY(displayY, nativeHeight);

    Texture2D leftSource = graphics.GetTexture(
        leftMirror ? DungeonGraphicType.WallF2R : DungeonGraphicType.WallF2L);
    Texture2D rightSource = graphics.GetTexture(
        rightMirror ? DungeonGraphicType.WallF2L : DungeonGraphicType.WallF2R);

    // DOS layout 696 zones 710/711: D2L at X=0, D2R at X=146.
    if (leftEnabled
        && leftSource != null
        && leftSource.width == 78
        && leftSource.height == nativeHeight)
    {
      int leftX = 0;
      int leftY = destinationY;
      ApplyViewport17FamilyDestOverride("LeftF2", ref leftX, ref leftY);
      BlitPieceIntoPreview(
          pixels, leftSource, leftX, leftY, leftMirror, paintedWallDepths, 2);
      RecordV17DrawnWall("LeftF2", leftX, leftY, leftSource.width);
    }

    if (rightEnabled
        && rightSource != null
        && rightSource.width == 78
        && rightSource.height == nativeHeight)
    {
      int rightX = 146;
      int rightY = destinationY;
      ApplyViewport17FamilyDestOverride("RightF2", ref rightX, ref rightY);
      BlitPieceIntoPreview(
          pixels, rightSource, rightX, rightY, rightMirror, paintedWallDepths, 2);
      RecordV17DrawnWall("RightF2", rightX, rightY, rightSource.width);
    }

    BlitOuterD2Wall(pixels, -1);
    BlitOuterD2Wall(pixels, 1);

    // D24X: side stairs are D2 geometry, not an overlay on D2C.
    // Draw after lateral faces and before the center wall so its actual
    // opaque pixels mask both stair lanes, including manual X/Y adjustments.
    if (drawSideStairs)
      DrawStairProjections(pixels, StairProjectionPhase.Far);

    // DOS layout 696 zone 709: D2C is centered at X=59. Draw it last so
    // the native center artwork owns the overlap with the side graphics.
    if (centerEnabled)
    {
      Texture2D centerSource = GetReadableNativeFrontF2Texture();

      if (centerSource != null
          && centerSource.width == 106
          && centerSource.height == nativeHeight)
      {
        int centerX = 59;
        int centerY = destinationY;
        ApplyViewport17FamilyDestOverride("FrontF2", ref centerX, ref centerY);
        BlitPieceIntoPreview(
            pixels, centerSource, centerX, centerY, centerMirror, paintedWallDepths, 2);
        RecordV17DrawnWall("FrontF2", centerX, centerY, centerSource.width);
      }
      else
      {
        Debug.LogError(
            "V17 native D2: Front_Wall_F2_RECOVERED_CENTER_106x74.png "
            + "is missing or not 106x74.");
      }
    }
  }

  /// <summary>
  /// V17 native-DOS D3 renderer.  D3 is not one composite FrontF3 image:
  /// left, center, and right use the original 83x49 / 70x49 / 83x49
  /// graphics at display X 7 / 77 / 134 and display Y 58.  On the alternate
  /// wall phase the original engine uses the opposite side source and flips
  /// it; the center source is simply flipped.
  /// </summary>
  private void BlitViewport17NativeD3Walls(
      Color32[] pixels,
      Viewport17Inspection inspection,
      List<Viewport17RenderCommand> finalCommands)
  {
    if (previewDisableAllWalls || pixels == null || graphics == null || inspection.Cells == null)
      return;

    bool mirror = GetSideWallMirrorFromPose();
    // First, so every nearer wall covers them.
    BlitViewport17OuterD3Wall(pixels, inspection, -1, mirror);
    BlitViewport17OuterD3Wall(pixels, inspection, 1, mirror);
    BlitViewport17NativeD3WallFaces(pixels, inspection, finalCommands);
    BlitViewport17OuterD3Edge(pixels, inspection, -1, mirror);
    BlitViewport17OuterD3Edge(pixels, inspection, 1, mirror);
  }

  // Owner 2027-01-01 (DOS capture, 1,14 East): the whole far-outer wall shows
  // where the square beside it is not a wall, e.g. through a door window.
  private void BlitViewport17OuterD3Wall(
      Color32[] pixels, Viewport17Inspection inspection, int side, bool mirror)
  {
    if (!HasViewport17OuterD3Wall(inspection, side)
        || (side < 0 ? hideFarOuterWallLeft : hideFarOuterWallRight))
      return;

    const int height = 49;
    bool left = side < 0;
    Texture2D source = graphics.GetTexture(left != mirror
        ? DungeonGraphicType.WallD3L2 : DungeonGraphicType.WallD3R2);
    if (source == null || !source.isReadable || source.width != 44 || source.height != height)
      return;

    int x = left ? 0 : DungeonViewportWidth - source.width;
    // No wall depth: it is the backdrop and hides nothing on the squares before it.
    BlitViewport17SourceStripPreview(pixels, source, 0, source.width - 1,
        x, DisplayYToUnityY(58, height), mirror, null, keepClearPixels: true);
  }

  private bool HasViewport17OuterD3Wall(Viewport17Inspection inspection, int side)
  {
    return inspection.Cells != null
        && !IsViewport17Solid(FindViewport17Cell(inspection.Cells, side, 3))
        && IsViewport17Solid(FindViewport17Cell(inspection.Cells, side * 2, 3));
  }

  private void BlitViewport17OuterD3Edge(
      Color32[] pixels, Viewport17Inspection inspection, int side, bool mirror)
  {
    if (!HasViewport17OuterD3Edge(inspection, side))
      return;

    const int edgeWidth = NativeD3LeftF3DestX;
    const int height = 49;
    bool left = side < 0;
    Texture2D source = graphics.GetTexture(left != mirror
        ? DungeonGraphicType.WallD3L2 : DungeonGraphicType.WallD3R2);
    if (source == null || !source.isReadable || source.width != 44 || source.height != height)
      return;

    int sourceX = left != mirror ? 0 : source.width - edgeWidth;
    int x = left ? 0 : DungeonViewportWidth - edgeWidth;
    int y = DisplayYToUnityY(58, height);
    BlitViewport17SourceStripPreview(
        pixels, source, sourceX, sourceX + edgeWidth - 1, x, y, mirror, paintedWallDepths,
        keepClearPixels: true);
    RecordV17DrawnWall(left ? "LeftD3 edge" : "RightD3 edge", x, y, edgeWidth);
  }


  private void BlitViewport17NativeD3WallFaces(
      Color32[] pixels,
      Viewport17Inspection inspection,
      List<Viewport17RenderCommand> finalCommands,
      bool suppressCenter = false)
  {
    // V17 draws native D3 walls directly, bypassing the ordinary ViewEdit
    // wall-piece Enabled checks. Hide Walls must suppress this entire pass,
    // including geometry-owned FrontF3 gutters and the leftmost 16px strip.
    if (previewDisableAllWalls)
      return;

    if (pixels == null || graphics == null || inspection.Cells == null)
      return;


    bool defaultMirror = GetSideWallMirrorFromPose();
    GetViewport17FinalFrontLanes(
        finalCommands, 3, out bool frontLeft, out bool frontCenter, out bool frontRight);
    bool leftEnabled = HasViewport17FinalFamily(finalCommands, "LeftF3");
    bool rightEnabled = HasViewport17FinalFamily(finalCommands, "RightF3");

    bool leftMirror = GetViewport17LeftF3Mirror();
    // This gutter is geometry-owned, not dependent on a surviving normal
    // FrontF3 final command. At poses such as 6,1 West the normal occlusion
    // pass removes the D3 front lane, but the original still exposes the
    // seven-pixel FrontF3 sliver immediately left of LeftF3.
    bool automaticLeftFrontGutter =
        IsViewport17D3LeftEdgeFrontGutter(inspection);
    bool automaticRightFrontGutter =
        IsViewport17D3RightEdgeFrontGutter(inspection);
    bool automaticRightOpenSlitFront =
        IsViewport17D3RightOpenSlitFront();
    if (automaticLeftFrontGutter)
        frontLeft = true;
    if (automaticRightFrontGutter || automaticRightOpenSlitFront)
        frontRight = true;
    bool centerMirror = (automaticLeftFrontGutter
        || automaticRightFrontGutter
        || automaticRightOpenSlitFront)
        ? false
        : GetViewport17FrontF3DefaultMirror(
            frontLeft, frontCenter, frontRight);
    bool rightMirror = defaultMirror;

    // Caller-requested center suppression; preserve the side strips.
    if (suppressCenter)
      frontCenter = false;

    ApplyViewport17NativeManualControls("LeftF3", ref leftEnabled, ref leftMirror);
    ApplyViewport17NativeManualControls("RightF3", ref rightEnabled, ref rightMirror);
    ApplyViewport17NativeFrontF3ManualControls(
        ref frontLeft, ref frontCenter, ref frontRight, ref centerMirror);

    // Preserve the open left gap of this verified, rotation-independent
    // footprint even when FrontF3 is generally enabled in ViewEdit.
    // This affects only FrontF3, never the left/right wall sprites.
    if (IsViewport17VerifiedOpenLeftGap(inspection))
    {
      frontLeft = false;
      frontCenter = false;
      frontRight = false;
    }

    const int displayY = 58;
    const int nativeHeight = 49;
    int destinationY = DisplayYToUnityY(displayY, nativeHeight);

    Texture2D leftSource = graphics.GetTexture(
        leftMirror ? DungeonGraphicType.WallF3R : DungeonGraphicType.WallF3L);
    Texture2D rightSource = graphics.GetTexture(
        rightMirror ? DungeonGraphicType.WallF3L : DungeonGraphicType.WallF3R);

    // Original DOS D3 placement: draw both side walls first, then the
    // 70px center wall last so it covers the 13px overlap on each side.
    if (leftEnabled
        && leftSource != null
        && leftSource.width == 83
        && leftSource.height == nativeHeight)
    {
      int leftX = GetViewport17LeftF3LaneEndDisplayX(inspection);
      int leftY = destinationY;
      ApplyViewport17FamilyDestOverride("LeftF3", ref leftX, ref leftY);
      BlitPieceIntoPreview(
          pixels, leftSource, leftX, leftY, leftMirror, paintedWallDepths, 3);
      RecordV17DrawnWall("LeftF3", leftX, leftY, leftSource.width);
    }

    if (rightEnabled
        && rightSource != null
        && rightSource.width == 83
        && rightSource.height == nativeHeight)
    {
      int rightX = GetViewport17RightF3DisplayX(inspection);
      int rightY = destinationY;
      ApplyViewport17FamilyDestOverride("RightF3", ref rightX, ref rightY);
      BlitPieceIntoPreview(
          pixels, rightSource, rightX, rightY, rightMirror, paintedWallDepths, 3);
      RecordV17DrawnWall("RightF3", rightX, rightY, rightSource.width);
    }

    // Diagnostic isolation: side walls above remain visible, but none of the
    // native D3 FrontF3 crops, gutters, lanes, center or left-16 extension
    // may paint pixels while this switch is off. Geometry is unchanged.
    if (!previewAllowAllFrontF3)
      return;

    // A surviving D3 FRONT left/right lane without a center is a 32px edge
    // strip, not a full LeftF3/RightF3 side wall. The open-left / full-D3 /
    // nearer-center occupancy is the verified 7px gutter recipe instead:
    // FrontF3 width 14 at X=-7, Mirror OFF, so source columns 7..13 appear at
    // viewport X=0..6 before LeftF3 begins at X=7. When the center is present,
    // the 83px D3 side graphics already join the 70px center; drawing the
    // edge strips would leave a black gap between X=32 and the center at 77.
    bool leftFrontGutter = automaticLeftFrontGutter && frontLeft;
    bool rightFrontGutter = automaticRightFrontGutter && frontRight;
    bool rightOpenSlitFront = automaticRightOpenSlitFront && frontRight;
    Texture2D frontSource = GetReadableNativeFrontF3Texture();
    int frontLeftX = leftFrontGutter ? NativeD3LeftFrontGutterX : 0;
    int frontRightX = rightOpenSlitFront
        ? NativeD3RightOpenSlitFrontX
        : (rightFrontGutter ? NativeD3RightFrontGutterX : 192);
    int frontCenterX = 77;
    int frontY = destinationY;
    if (TryGetViewport17FamilyPositionOverride("FrontF3", out int frontOverrideX, out int frontOverrideY))
    {
      frontY = frontOverrideY;
      if (frontCenter)
        frontCenterX = frontOverrideX;
      else if (frontLeft)
        frontLeftX = frontOverrideX;
      else if (frontRight)
        frontRightX = frontOverrideX;
    }

    // Temporary ViewEdit FrontF3 Width inspection. This path is active only
    // after the user edits the Width field; untouched poses keep the normal
    // V17 native D3 compositor byte-for-byte. The width is a crop of the full
    // FrontF3 source, not a scaled image. Mirror behaves as if the complete
    // source were mirrored first and then its leftmost N destination pixels
    // were kept.
    if ((frontLeft || frontCenter || frontRight)
        && TryGetFrontF3PreviewWidthOverride(out int frontF3PreviewWidth))
    {
      Texture2D fullFrontF3Source =
          graphics.GetTexture(DungeonGraphicType.FrontWallF3);
      if (fullFrontF3Source == null
          || fullFrontF3Source.height != nativeHeight
          || !fullFrontF3Source.isReadable)
      {
        fullFrontF3Source = frontSource;
      }

      if (fullFrontF3Source != null
          && fullFrontF3Source.height == nativeHeight
          && fullFrontF3Source.isReadable)
      {
        int drawWidth = Mathf.Clamp(
            frontF3PreviewWidth, 1, fullFrontF3Source.width);
        int sourceMinX = centerMirror
            ? fullFrontF3Source.width - drawWidth
            : 0;
        int sourceMaxX = centerMirror
            ? fullFrontF3Source.width - 1
            : drawWidth - 1;
        int destinationX = frontCenter
            ? frontCenterX
            : (frontLeft ? frontLeftX : frontRightX);

        BlitViewport17SourceStripPreview(
            pixels,
            fullFrontF3Source,
            sourceMinX,
            sourceMaxX,
            destinationX,
            frontY,
            centerMirror, paintedWallDepths);
        RecordV17DrawnWall("FrontF3 preview crop", destinationX, frontY, drawWidth);
        return;
      }
    }

    // The far-left edge of this D3 front configuration is a FrontF3 crop,
    // not the LeftS3 side-wall sprite. Draw it in the native 49px D3 band.
    if (leftFrontGutter)
    {
      // Use the same source fallback as the live ViewEdit Width path.
      // Some projects expose FrontWallF3 here as the native 70x49 source
      // rather than the older 141x49 composite. Requiring exactly 141px
      // made the automatic 6,1-West-class gutter silently draw nothing even
      // though the identical manual Width=14 test worked. Any readable F3
      // source that is at least 14px wide can supply this verified sliver.
      Texture2D gutterSource =
          graphics.GetTexture(DungeonGraphicType.FrontWallF3);
      if (gutterSource == null
          || gutterSource.height != nativeHeight
          || gutterSource.width < NativeD3LeftFrontGutterWidth
          || !gutterSource.isReadable)
      {
        gutterSource = frontSource;
      }

      if (gutterSource != null
          && gutterSource.height == nativeHeight
          && gutterSource.width >= NativeD3LeftFrontGutterWidth
          && gutterSource.isReadable)
      {
        int drawWidth = NativeD3LeftFrontGutterWidth;
        int sourceMinX = centerMirror
            ? gutterSource.width - drawWidth
            : 0;
        int sourceMaxX = centerMirror
            ? gutterSource.width - 1
            : drawWidth - 1;
        BlitViewport17SourceStripPreview(
            pixels,
            gutterSource,
            sourceMinX,
            sourceMaxX,
            frontLeftX,
            frontY,
            centerMirror, paintedWallDepths);
        RecordV17DrawnWall("FrontF3 left gutter", frontLeftX, frontY, drawWidth);
      }
    }

    if (rightOpenSlitFront)
    {
      // Verified 10,5-West recipe: use the full authored 141px FrontF3 at
      // X=185, Mirror OFF. Viewport clipping keeps only the visible far-right
      // portion of the source, matching the manually verified ViewEdit values.
      Texture2D slitSource =
          graphics.GetTexture(DungeonGraphicType.FrontWallF3);
      if (slitSource == null
          || slitSource.height != nativeHeight
          || slitSource.width < NativeD3RightOpenSlitFrontWidth
          || !slitSource.isReadable)
      {
        slitSource = frontSource;
      }

      if (slitSource != null
          && slitSource.height == nativeHeight
          && slitSource.width >= NativeD3RightOpenSlitFrontWidth
          && slitSource.isReadable)
      {
        BlitViewport17SourceStripPreview(
            pixels,
            slitSource,
            0,
            NativeD3RightOpenSlitFrontWidth - 1,
            frontRightX,
            frontY,
            false, paintedWallDepths);
        RecordV17DrawnWall("FrontF3 right slit", frontRightX, frontY, NativeD3RightOpenSlitFrontWidth);
      }
    }

    if (rightFrontGutter)
    {
      // Verified 9,4-East recipe: use the full authored 141x49 FrontF3 at
      // X=216, Mirror OFF. The viewport clip keeps only the tiny right-edge
      // sliver that continues immediately after RightF3. This is deliberately
      // not RightS3: original-game comparison matches the FrontF3 source.
      Texture2D rightGutterSource =
          graphics.GetTexture(DungeonGraphicType.FrontWallF3);
      if (rightGutterSource != null
          && rightGutterSource.height == nativeHeight
          && rightGutterSource.isReadable)
      {
        int drawWidth = Mathf.Min(
            NativeD3RightFrontGutterWidth, rightGutterSource.width);
        if (drawWidth > 0)
        {
          BlitViewport17SourceStripPreview(
              pixels,
              rightGutterSource,
              0,
              drawWidth - 1,
              frontRightX,
              frontY,
              false, paintedWallDepths);
        RecordV17DrawnWall("FrontF3 right gutter", frontRightX, frontY, drawWidth);
        }
      }
    }

    if (frontSource != null
        && frontSource.width == 70
        && frontSource.height == nativeHeight)
    {
      const int stripWidth = 32;
      int sourceStart = frontSource.width - stripWidth;
      if (frontLeft && !frontCenter && !leftFrontGutter)
      {
        BlitViewport17SourceStripPreview(
            pixels, frontSource, sourceStart, frontSource.width - 1,
            frontLeftX, frontY, centerMirror, paintedWallDepths);
        RecordV17DrawnWall("FrontF3 left lane", frontLeftX, frontY, stripWidth);
      }
      if (frontRight
          && !frontCenter
          && !rightFrontGutter
          && !rightOpenSlitFront)
      {
        BlitViewport17SourceStripPreview(
            pixels, frontSource, sourceStart, frontSource.width - 1,
            frontRightX, frontY, centerMirror, paintedWallDepths);
        RecordV17DrawnWall("FrontF3 right lane", frontRightX, frontY, stripWidth);
      }
    }

    if (frontCenter)
    {
      Texture2D centerSource = frontSource;

      if (centerSource != null
          && centerSource.width == 70
          && centerSource.height == nativeHeight)
      {
        BlitPieceIntoPreview(
            pixels, centerSource, frontCenterX, frontY, centerMirror, paintedWallDepths, 3);
        RecordV17DrawnWall("FrontF3 center", frontCenterX, frontY, centerSource.width);
      }
      else
      {
        LogMissingArtworkCyan(
            "V17 native D3: Front_Wall_F3_RAW_70x49.png is missing or not 70x49.");
      }
    }

    // FrontF3 owns the exposed leftmost 16 pixels in this geometry.
    // Draw after the regular D3 wall strips so they cannot overwrite it.
    if (previewAllowFrontF3Left16
        && IsViewport17LeftD3FrontF3Extension(inspection))
    {
      Texture2D edgeSource =
          graphics.GetTexture(DungeonGraphicType.FrontWallF3);
      if (edgeSource == null || !edgeSource.isReadable
          || edgeSource.height != nativeHeight || edgeSource.width < 16)
      {
        LogMissingArtworkCyan("V17: missing readable FrontF3 texture for D3 left edge");
      }
      else
      {
        // Diagnostic native-resolution crop of Front Wall F3 (141x49).
        // W/H select source pixels; no scaling or stretching is performed.
        BlitViewport17FrontF3CropPreview(
            pixels, edgeSource, previewFrontF3Left16Width,
            previewFrontF3Left16Height, previewFrontF3Left16X,
            frontY + previewFrontF3Left16YOffset,
            previewFrontF3CropMirror);
        RecordV17DrawnWall("FrontF3 D3 edge crop",
            previewFrontF3Left16X,
            frontY + previewFrontF3Left16YOffset, previewFrontF3Left16Width);
        string cropDetails = "FrontF3 D3 edge H=" + previewFrontF3Left16Height
            + " Mirror=" + (previewFrontF3CropMirror ? "ON" : "OFF");
        if (!v17DrawnWalls.Contains(cropDetails))
          v17DrawnWalls.Add(cropDetails);
      }
    }

  }
}
