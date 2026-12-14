using DM.Heroes;
using DM.Rendering;
using DM.UI;
using UnityEngine;
using UnityEngine.InputSystem;

namespace DM.Dungeon
{
  public class DungeonKeyboardInput : MonoBehaviour
  {
    private DungeonMap map;
    private DungeonRenderer dungeonRenderer;
    private HeroRecruitmentPanel heroRecruitmentPanel;
    private GameBootstrap gameBootstrap;

    public DungeonMap Map => map;

    // Ticks (1/6 s) the party waits after a step, from
    // PartyMovementRules.PartyStepDelay. 0 keeps movement instant until the
    // game supplies the party's real delay.
    public int PartyStepDelayTicks { get; set; }
    // When set, the party's own champions and boots decide the delay.
    public DM.Champions.PartyState Party { get; set; }
    private const float TickSeconds = 1f / 6f;
    private float nextStepTime;

    public void Initialize(
        DungeonMap dungeonMap,
        DungeonRenderer renderer,
        HeroRecruitmentPanel recruitmentPanel,
        GameBootstrap bootstrap = null)
    {
      map = dungeonMap;
      dungeonRenderer = renderer;
      heroRecruitmentPanel = recruitmentPanel;
      gameBootstrap = bootstrap;

      DetectChampionInFront();
    }

    public void SetMap(DungeonMap dungeonMap)
    {
      map = dungeonMap;
    }

    private void Update()
    {
      if (map == null || dungeonRenderer == null)
        return;

      Keyboard keyboard = Keyboard.current;
      if (keyboard == null)
        return;

      // TEMPORARY TEST: Space opens the entrance doors.
      if (keyboard.spaceKey.wasPressedThisFrame)
        dungeonRenderer.OpenEntranceDoor();

      if (dungeonRenderer.IsEntranceBlockingInput)
        return;

      if (keyboard.upArrowKey.wasPressedThisFrame)
        TryMoveRelative(0, 1);

      if (keyboard.downArrowKey.wasPressedThisFrame)
        TryMoveRelative(0, -1);

      if (keyboard.leftArrowKey.wasPressedThisFrame)
        TryMoveRelative(-1, 0);

      if (keyboard.rightArrowKey.wasPressedThisFrame)
        TryMoveRelative(1, 0);

      if (keyboard.enterKey.wasPressedThisFrame)
        RecruitChampionInFront();

      if (keyboard.deleteKey.wasPressedThisFrame)
        TurnLeft();

      if (keyboard.pageDownKey.wasPressedThisFrame)
        TurnRight();
    }

    // localX/localY are in facing-local space:
    // +Y = forward
    // -Y = backward
    // +X = strafe right
    // -X = strafe left
    private void TryMoveRelative(int localX, int localY)
    {
      if (localX == 0 && localY == -1 && TryTransitionFromUpStairsInput())
        return;

      map.GetWorldOffset(
          localX,
          localY,
          out int worldDx,
          out int worldDy
      );

      if (Time.time < nextStepTime)
        return;

      bool moved = map.TryMoveBy(worldDx, worldDy);

      if (moved)
      {
        int delayTicks = Party != null
            ? Party.StepDelayTicks() : PartyStepDelayTicks;
        nextStepTime = Time.time + delayTicks * TickSeconds;
        if (gameBootstrap != null
            && gameBootstrap.TryTransitionOnCurrentTile(
                map,
                out DungeonMap transitionedMap))
        {
          map = transitionedMap;
          return;
        }

        dungeonRenderer.RequestRedraw();
        DetectChampionInFront();
      }
    }

    // Activate upward stairs using the same verified global-coordinate
    // transition routine as ordinary movement onto a stair tile.
    private bool TryTransitionFromUpStairsInput()
    {
      if (map == null || !map.TryGetStairsAtPlayer(out bool stairsUp)
          || !stairsUp)
        return false;

      if (gameBootstrap == null)
      {
        Debug.LogError("DungeonKeyboardInput: Missing GameBootstrap for stair transition.");
        return true;
      }
      if (gameBootstrap.TryTransitionOnCurrentTile(map, out DungeonMap destination))
        map = destination;
      // If the transition fails, GameBootstrap logs why. Never reinterpret
      // the requested stair action as an ordinary turn or backward step.
      return true;
    }

    // Enter: the champion shown in the recruitment panel joins the party.
    private void RecruitChampionInFront()
    {
      HeroDefinition hero = heroRecruitmentPanel != null
          ? heroRecruitmentPanel.CurrentHero : null;
      if (hero == null || Party == null)
        return;

      if (!Party.Add(hero))
      {
        Debug.LogWarning($"Cannot recruit {hero.Name}: party is full or already has them.");
        return;
      }

      Debug.Log($"{hero.Name} joined the party ({Party.Members.Count}/{DM.Champions.PartyState.MaximumMembers}).");
      heroRecruitmentPanel.Hide();
    }

    private void TurnLeft()
    {
      if (TryTransitionFromUpStairsInput()) return;
      map.TurnLeft();

      dungeonRenderer.RequestRedraw();
      DetectChampionInFront();
    }

    private void TurnRight()
    {
      if (TryTransitionFromUpStairsInput()) return;
      map.TurnRight();

      dungeonRenderer.RequestRedraw();
      DetectChampionInFront();
    }

    private void DetectChampionInFront()
    {
      if (dungeonRenderer != null
          && dungeonRenderer.IsEntranceBlockingInput)
      {
        if (heroRecruitmentPanel != null)
          heroRecruitmentPanel.Hide();

        return;
      }

      GetHeroPlacementLookup(
          map.PlayerFacing,
          out int heroX,
          out int heroY,
          out HeroWallDirection wallDirection
      );

      HeroDefinition hero = HeroDatabase.GetByPlacement(
          0,
          heroX,
          heroY,
          wallDirection
      );

      if (hero == null)
      {
        if (heroRecruitmentPanel != null)
          heroRecruitmentPanel.Hide();

        return;
      }

      string displayName = string.IsNullOrEmpty(hero.Title)
          ? hero.Name
          : $"{hero.Name} {hero.Title}";

      Debug.Log(
          $"Champion in front: {displayName} " +
          $"using placement ({heroX},{heroY}) " +
          $"on the {wallDirection} wall. " +
          $"Player is at ({map.PlayerX},{map.PlayerY})."
      );

      if (heroRecruitmentPanel != null)
        heroRecruitmentPanel.ShowHero(hero);
    }

    private void GetHeroPlacementLookup(
        DungeonFacing facing,
        out int heroX,
        out int heroY,
        out HeroWallDirection wallDirection)
    {
      heroX = map.PlayerX;
      heroY = map.PlayerY;

      switch (facing)
      {
        case DungeonFacing.North:
          // Verified with DAROOU:
          // Player (6,12), facing North
          // Hero placement (6,13), North
          heroY += 1;
          wallDirection = HeroWallDirection.North;
          break;

        case DungeonFacing.East:
          wallDirection = HeroWallDirection.East;
          break;

        case DungeonFacing.South:
          wallDirection = HeroWallDirection.South;
          break;

        case DungeonFacing.West:
          wallDirection = HeroWallDirection.West;
          break;

        default:
          wallDirection = HeroWallDirection.North;
          break;
      }
    }
  }
}
