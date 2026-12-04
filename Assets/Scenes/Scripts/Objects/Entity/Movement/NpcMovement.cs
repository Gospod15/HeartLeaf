using System.Collections.Generic;
using UnityEngine;

[RequireComponent(typeof(EntityMotor2D), typeof(GridPathfinder2D))]
public class NpcMovement : MonoBehaviour
{
    private enum NpcState
    {
        WanderingIndoors,
        GoingToDoorApproach,
        WalkingThroughDoor,
        WanderingOutdoors,
        ReturningToDoorApproach,
        Fleeing
    }

    [Header("AI Control")]
    public bool noAI = false;

    [Header("Flee on Attack")]
    [SerializeField] private float fleeDuration = 5f;
    [SerializeField] private float fleeDistance = 6f;
    [SerializeField] private float fleeSpeedMultiplier = 1.65f;
    [SerializeField] private float hitKnockbackForce = 4.5f;

    [Header("Visibility & Sorting Order")]
    [SerializeField] private int indoorSortingOrder = 4;
    [SerializeField] private int outdoorSortingOrder = 0;

    [Header("Indoor Zone (Green Gizmos)")]
    public Transform house;
    public float indoorWidth = 8f;
    public float indoorHeight = 6f;
    public float indoorOffsetX = 0f;
    public float indoorOffsetY = 0f;

    [Header("Outdoor Zone (Yellow Gizmos)")]
    public Transform outdoorAnchor;
    public float outdoorWidth = 10f;
    public float outdoorHeight = 8f;
    public float outdoorOffsetX = 0f;
    public float outdoorOffsetY = -6f;

    [Header("Doors")]
    [SerializeField] private float doorInteractDistance = 0.75f;
    [SerializeField] private float doorExitReachDistance = 0.15f;

    [Header("Schedule")]
    [Range(0f, 1f)][SerializeField] private float goOutsideChance = 0.35f;
    [SerializeField] private int minWalksBeforeExit = 2;
    [SerializeField] private int maxWalksBeforeExit = 4;
    [SerializeField] private float maxTimeIndoors = 20f;
    [SerializeField] private float outdoorDuration = 8f;
    [SerializeField] private int minWalksOutdoors = 2;
    [SerializeField] private int maxWalksOutdoors = 4;
    [SerializeField] private float minWaitTime = 1.5f;
    [SerializeField] private float maxWaitTime = 4.0f;

    private EntityMotor2D motor;
    private GridPathfinder2D pathfinder;
    private CharacterEntity combatEntity;
    private SpriteRenderer[] spriteRenderers;

    private List<DoorController> houseDoors = new List<DoorController>();
    private DoorController activeDoor;
    private DoorController lastUsedDoor;

    private NpcState currentState = NpcState.WanderingIndoors;
    private float waitTimer = 0f;
    private bool isWaiting = false;
    private bool isTalking = false;
    private bool crossingToOutside = true;
    private bool isIndoorsLocation = true;

    private Transform fleeThreat;
    private float fleeTimer = 0f;

    private float outdoorTimer = 0f;
    private int walksDoneIndoors = 0;
    private int targetWalksBeforeExit = 3;
    private float timeSpentIndoors = 0f;
    private bool wantsToGoOutside = false;
    private int walksDoneOutdoors = 0;
    private int targetWalksOutdoors = 3;
    private bool lastNoAIState = false;

    private Vector3 IndoorCenter => house != null
        ? new Vector3(house.position.x + indoorOffsetX, house.position.y + indoorOffsetY, house.position.z)
        : transform.position;

    private Vector3 OutdoorCenter
    {
        get
        {
            Transform anchor = outdoorAnchor != null ? outdoorAnchor : house;
            return anchor != null
                ? new Vector3(anchor.position.x + outdoorOffsetX, anchor.position.y + outdoorOffsetY, anchor.position.z)
                : transform.position;
        }
    }

    private void Awake()
    {
        motor = GetComponent<EntityMotor2D>();
        pathfinder = GetComponent<GridPathfinder2D>();
        combatEntity = GetComponent<CharacterEntity>();
        spriteRenderers = GetComponentsInChildren<SpriteRenderer>(true);
    }

    private void OnEnable()
    {
        motor.OnDestinationReached += HandleDestinationReached;
        motor.OnBlockedOrStuck += HandleBlockedOrStuck;

        if (combatEntity != null)
            combatEntity.OnDamaged += HandleDamaged;
    }

    private void OnDisable()
    {
        motor.OnDestinationReached -= HandleDestinationReached;
        motor.OnBlockedOrStuck -= HandleBlockedOrStuck;

        if (combatEntity != null)
            combatEntity.OnDamaged -= HandleDamaged;
    }

    private void Start()
    {
        FindAllDoorsInHouse();
        ResetIndoorCounters();
        UpdateSortingOrder();
        lastNoAIState = noAI;
        StartWaiting(Random.Range(0.5f, minWaitTime));
    }

    public void SetNoAI(bool disabled)
    {
        noAI = disabled;
        ApplyNoAIState();
    }

    public void SetTalkingState(bool talking, Transform listener = null)
    {
        if (currentState == NpcState.Fleeing) return;

        isTalking = talking;
        if (talking)
        {
            motor.Stop();
            if (listener != null)
                motor.SetLookDirection((Vector2)listener.position - (Vector2)transform.position);
        }
        else
        {
            motor.SetLookDirection(Vector2.zero);
        }
    }

    private void HandleDamaged(float damage, GameObject attacker)
    {
        if (combatEntity != null && combatEntity.IsDead) return;

        // ??????????? ??????, ???? NPC ??????? ??? ??? ???????
        if (DialogueManager.Instance != null && DialogueManager.Instance.IsDialogueActive)
        {
            DialogueManager.Instance.EndDialogue();
        }

        isTalking = false;
        isWaiting = false;
        motor.SetLookDirection(Vector2.zero);
        motor.SetSolidCollisionEnabled(true);

        fleeThreat = attacker != null ? attacker.transform : null;
        fleeTimer = fleeDuration;
        currentState = NpcState.Fleeing;

        if (fleeThreat != null)
        {
            Vector2 awayDir = ((Vector2)transform.position - (Vector2)fleeThreat.position).normalized;
            if (awayDir.sqrMagnitude < 0.01f) awayDir = Random.insideUnitCircle.normalized;
            motor.ApplyKnockback(awayDir * hitKnockbackForce);
        }

        PickFleeDestination();
    }

    private void Update()
    {
        if (noAI != lastNoAIState)
            ApplyNoAIState();

        UpdateSortingOrder();

        // ????????? ????????? ??????? (???? NPC ?? ?????)
        if (currentState != NpcState.Fleeing && DialogueManager.Instance != null)
        {
            if (DialogueManager.Instance.IsDialogueActive && !isTalking)
            {
                GameObject player = GameObject.FindGameObjectWithTag("Player");
                if (player != null && Vector2.Distance(transform.position, player.transform.position) < 3.5f)
                    SetTalkingState(true, player.transform);
            }
            else if (!DialogueManager.Instance.IsDialogueActive && isTalking)
            {
                SetTalkingState(false);
            }
        }

        if (noAI || isTalking) return;

        if (currentState == NpcState.Fleeing)
        {
            fleeTimer -= Time.deltaTime;
            if (fleeTimer <= 0f)
            {
                fleeThreat = null;
                currentState = isIndoorsLocation ? NpcState.WanderingIndoors : NpcState.WanderingOutdoors;
                StartWaiting(Random.Range(minWaitTime, maxWaitTime));
            }
            else if (!motor.IsMoving)
            {
                PickFleeDestination();
            }
            return;
        }

        if (currentState == NpcState.GoingToDoorApproach || currentState == NpcState.ReturningToDoorApproach)
            CheckDoorApproachArrival();

        if (currentState == NpcState.WanderingOutdoors)
        {
            outdoorTimer -= Time.deltaTime;
            if (outdoorTimer <= 0f || walksDoneOutdoors >= targetWalksOutdoors)
            {
                isWaiting = false;
                motor.Stop();
                BeginReturnHome();
                return;
            }
        }

        if (currentState == NpcState.WanderingIndoors && houseDoors.Count > 0)
        {
            timeSpentIndoors += Time.deltaTime;
            if (timeSpentIndoors >= maxTimeIndoors || walksDoneIndoors >= targetWalksBeforeExit)
                wantsToGoOutside = true;
        }

        if (isWaiting)
        {
            waitTimer -= Time.deltaTime;
            if (waitTimer <= 0f)
            {
                isWaiting = false;
                DecideNextAction();
            }
        }
    }

    private void PickFleeDestination()
    {
        Vector2 awayDir = fleeThreat != null
            ? ((Vector2)transform.position - (Vector2)fleeThreat.position).normalized
            : Random.insideUnitCircle.normalized;

        if (awayDir.sqrMagnitude < 0.01f) awayDir = Vector2.right;

        // ???? NPC ? ???? — ????? ? ????? ????; ???? ?? ?????? — ?????? ?????? ??? ?????????
        if (isIndoorsLocation && house != null)
        {
            PickZoneDestination(IndoorCenter, indoorWidth, indoorHeight, -awayDir, allowHouseInterior: true, speedMult: fleeSpeedMultiplier);
            return;
        }

        Vector3 startFeet = motor.FeetPosition;
        for (int attempt = 0; attempt < 15; attempt++)
        {
            float angleOffset = Random.Range(-55f, 55f);
            Vector2 dir = Quaternion.Euler(0f, 0f, angleOffset) * awayDir;
            Vector3 candidate = startFeet + (Vector3)(dir * Random.Range(fleeDistance * 0.6f, fleeDistance));

            Vector3Int targetCell = pathfinder.WorldToCell(candidate);
            if (!pathfinder.IsCellWalkable(targetCell, gameObject, allowHouseInterior: false))
                continue;

            List<Vector3> path = pathfinder.FindPath(startFeet, candidate, motor.ColliderOffset, allowHouseInterior: false);
            if (path != null && path.Count > 0)
            {
                motor.SetPath(path, fleeSpeedMultiplier);
                return;
            }
        }
    }

    private void ApplyNoAIState()
    {
        if (noAI)
        {
            motor.SetSolidCollisionEnabled(true);
            motor.Stop();
            isWaiting = false;
        }
        else
        {
            StartWaiting(0.2f);
        }
        lastNoAIState = noAI;
    }

    private void UpdateSortingOrder()
    {
        if (spriteRenderers == null) return;
        int targetOrder = isIndoorsLocation ? indoorSortingOrder : outdoorSortingOrder;

        for (int i = 0; i < spriteRenderers.Length; i++)
        {
            if (spriteRenderers[i] != null && spriteRenderers[i].sortingOrder != targetOrder)
                spriteRenderers[i].sortingOrder = targetOrder;
        }
    }

    public void FindAllDoorsInHouse()
    {
        houseDoors.Clear();
        if (house == null) return;

        DoorController[] foundDoors = house.GetComponentsInChildren<DoorController>(true);
        for (int i = 0; i < foundDoors.Length; i++)
        {
            if (foundDoors[i] != null && foundDoors[i].outsidePoint != null && foundDoors[i].insidePoint != null)
                houseDoors.Add(foundDoors[i]);
        }
    }

    private void CheckDoorApproachArrival()
    {
        if (activeDoor == null) return;

        bool goingOut = currentState == NpcState.GoingToDoorApproach;
        Vector3 approachPos = goingOut ? activeDoor.insidePoint.position : activeDoor.outsidePoint.position;

        if (Vector2.Distance(motor.FeetPosition, approachPos) <= doorInteractDistance)
            BeginWalkingThroughDoor(goingOut);
    }

    private void BeginWalkingThroughDoor(bool goingOutside)
    {
        if (activeDoor == null) return;

        isWaiting = false;
        crossingToOutside = goingOutside;
        currentState = NpcState.WalkingThroughDoor;

        if (!activeDoor.IsOpen)
            activeDoor.SetState(true, playSound: true);

        motor.SetSolidCollisionEnabled(false);

        Vector3 targetPoint = goingOutside ? activeDoor.outsidePoint.position : activeDoor.insidePoint.position;
        motor.MoveDirectTo(targetPoint - (Vector3)motor.ColliderOffset, doorExitReachDistance);
    }

    private void FinishWalkingThroughDoor()
    {
        motor.SetSolidCollisionEnabled(true);
        motor.SetIgnoredObstacle(null);

        if (activeDoor != null && activeDoor.IsOpen)
            activeDoor.SetState(false, playSound: true);

        if (crossingToOutside)
        {
            isIndoorsLocation = false;
            currentState = NpcState.WanderingOutdoors;
            ResetOutdoorCounters();
            PickZoneDestination(OutdoorCenter, outdoorWidth, outdoorHeight, Vector2.zero, allowHouseInterior: false);
        }
        else
        {
            activeDoor = null;
            isIndoorsLocation = true;
            currentState = NpcState.WanderingIndoors;
            ResetIndoorCounters();
            StartWaiting(Random.Range(minWaitTime, maxWaitTime));
        }
    }

    private void HandleDestinationReached()
    {
        if (currentState == NpcState.Fleeing)
        {
            if (fleeTimer > 0f) PickFleeDestination();
            return;
        }

        if (currentState == NpcState.WalkingThroughDoor)
        {
            FinishWalkingThroughDoor();
            return;
        }

        if (currentState == NpcState.GoingToDoorApproach)
        {
            BeginWalkingThroughDoor(true);
            return;
        }

        if (currentState == NpcState.ReturningToDoorApproach)
        {
            BeginWalkingThroughDoor(false);
            return;
        }

        if (currentState == NpcState.WanderingOutdoors)
        {
            walksDoneOutdoors++;
            if (walksDoneOutdoors >= targetWalksOutdoors || outdoorTimer <= 0f)
                BeginReturnHome();
            else
                StartWaiting(Random.Range(minWaitTime, maxWaitTime));
            return;
        }

        walksDoneIndoors++;
        StartWaiting(Random.Range(minWaitTime, maxWaitTime));
    }

    private void HandleBlockedOrStuck(Vector2 blockedDir)
    {
        if (currentState == NpcState.Fleeing)
        {
            PickFleeDestination();
            return;
        }

        if ((currentState == NpcState.GoingToDoorApproach || currentState == NpcState.ReturningToDoorApproach) && activeDoor != null)
        {
            Vector3 goalPos = currentState == NpcState.GoingToDoorApproach
                ? activeDoor.insidePoint.position
                : activeDoor.outsidePoint.position;

            if (Vector2.Distance(motor.FeetPosition, goalPos) <= doorInteractDistance * 1.35f)
            {
                BeginWalkingThroughDoor(currentState == NpcState.GoingToDoorApproach);
                return;
            }
        }

        isWaiting = false;
        if (isIndoorsLocation)
            PickZoneDestination(IndoorCenter, indoorWidth, indoorHeight, blockedDir, allowHouseInterior: true);
        else
            PickZoneDestination(OutdoorCenter, outdoorWidth, outdoorHeight, blockedDir, allowHouseInterior: false);
    }

    private void DecideNextAction()
    {
        if (house == null) return;

        if (currentState == NpcState.WanderingOutdoors)
        {
            if (outdoorTimer <= 0f || walksDoneOutdoors >= targetWalksOutdoors)
                BeginReturnHome();
            else
                PickZoneDestination(OutdoorCenter, outdoorWidth, outdoorHeight, Vector2.zero, allowHouseInterior: false);
            return;
        }

        bool shouldTryExit = currentState == NpcState.WanderingIndoors &&
                             houseDoors.Count > 0 &&
                             (wantsToGoOutside || Random.value < goOutsideChance);

        if (shouldTryExit && TryStartExitThroughDoor())
            return;

        activeDoor = null;
        currentState = NpcState.WanderingIndoors;
        PickZoneDestination(IndoorCenter, indoorWidth, indoorHeight, Vector2.zero, allowHouseInterior: true);
    }

    private bool TryStartExitThroughDoor()
    {
        if (houseDoors.Count == 0) FindAllDoorsInHouse();
        if (houseDoors.Count == 0) return false;

        Vector3 feet = motor.FeetPosition;
        for (int i = 0; i < houseDoors.Count; i++)
        {
            DoorController door = houseDoors[i];
            if (door == null || door.insidePoint == null) continue;

            Collider2D doorCol = door.GetComponentInChildren<Collider2D>();
            List<Vector3> path = pathfinder.FindPath(feet, door.insidePoint.position, motor.ColliderOffset, doorCol, door.insidePoint.position, allowHouseInterior: true);
            if (path != null && path.Count > 0)
            {
                activeDoor = door;
                lastUsedDoor = door;
                wantsToGoOutside = false;
                motor.SetIgnoredObstacle(doorCol);
                currentState = NpcState.GoingToDoorApproach;
                motor.SetPath(path);
                return true;
            }
        }

        return false;
    }

    private void BeginReturnHome()
    {
        currentState = NpcState.ReturningToDoorApproach;
        if (activeDoor == null) activeDoor = lastUsedDoor != null ? lastUsedDoor : (houseDoors.Count > 0 ? houseDoors[0] : null);

        if (activeDoor == null || activeDoor.outsidePoint == null)
        {
            currentState = NpcState.WanderingIndoors;
            StartWaiting(minWaitTime);
            return;
        }

        Collider2D doorCol = activeDoor.GetComponentInChildren<Collider2D>();
        List<Vector3> path = pathfinder.FindPath(motor.FeetPosition, activeDoor.outsidePoint.position, motor.ColliderOffset, doorCol, activeDoor.outsidePoint.position, allowHouseInterior: false);
        if (path != null && path.Count > 0)
        {
            motor.SetIgnoredObstacle(doorCol);
            motor.SetPath(path);
        }
        else
        {
            BeginWalkingThroughDoor(false);
        }
    }

    private void PickZoneDestination(Vector3 zoneCenter, float zoneWidth, float zoneHeight, Vector2 avoidDir, bool allowHouseInterior, float speedMult = 1f)
    {
        Vector3 feet = motor.FeetPosition;
        Vector3Int startCell = pathfinder.WorldToCell(feet);
        float halfW = Mathf.Max(0.2f, zoneWidth * 0.5f);
        float halfH = Mathf.Max(0.2f, zoneHeight * 0.5f);

        for (int attempt = 0; attempt < 25; attempt++)
        {
            Vector3 randomPos = new Vector3(
                zoneCenter.x + Random.Range(-halfW, halfW),
                zoneCenter.y + Random.Range(-halfH, halfH),
                0f
            );

            if (avoidDir.sqrMagnitude > 0.01f && attempt < 15)
            {
                Vector2 dirToCandidate = ((Vector2)randomPos - (Vector2)feet).normalized;
                if (Vector2.Dot(dirToCandidate, avoidDir) > 0.3f) continue;
            }

            Vector3Int targetCell = pathfinder.WorldToCell(randomPos);
            if (targetCell == startCell) continue;
            if (!pathfinder.IsCellWalkable(targetCell, gameObject, null, allowHouseInterior)) continue;

            List<Vector3> path = pathfinder.FindPath(feet, randomPos, motor.ColliderOffset, null, null, allowHouseInterior);
            if (path != null && path.Count > 0)
            {
                motor.SetPath(path, speedMult);
                return;
            }
        }

        StartWaiting(1f);
    }

    private void ResetIndoorCounters()
    {
        walksDoneIndoors = 0;
        timeSpentIndoors = 0f;
        wantsToGoOutside = false;
        targetWalksBeforeExit = Random.Range(minWalksBeforeExit, maxWalksBeforeExit + 1);
    }

    private void ResetOutdoorCounters()
    {
        walksDoneOutdoors = 0;
        outdoorTimer = outdoorDuration;
        targetWalksOutdoors = Random.Range(minWalksOutdoors, maxWalksOutdoors + 1);
    }

    private void StartWaiting(float duration)
    {
        isWaiting = true;
        waitTimer = duration;
        motor.Stop();
    }

    private void OnDrawGizmos()
    {
        if (house != null)
        {
            Gizmos.color = Color.green;
            Gizmos.DrawWireCube(IndoorCenter, new Vector3(indoorWidth, indoorHeight, 0f));

            Gizmos.color = Color.yellow;
            Gizmos.DrawWireCube(OutdoorCenter, new Vector3(outdoorWidth, outdoorHeight, 0f));
        }
    }
}