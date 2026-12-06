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

    [Header("Monster Detection & Flee")]
    [SerializeField] private float monsterDetectRadius = 7.5f;
    [SerializeField] private float safeDistanceFromMonster = 10f;
    [SerializeField] private LayerMask visionObstacleLayer;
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
    private float threatScanTimer = 0f;

    private float outdoorTimer = 0f;
    private int walksDoneIndoors = 0;
    private int targetWalksBeforeExit = 3;
    private float timeSpentIndoors = 0f;
    private bool wantsToGoOutside = false;
    private int walksDoneOutdoors = 0;
    private int targetWalksOutdoors = 3;
    private bool lastNoAIState = false;

    private readonly Collider2D[] threatScanBuffer = new Collider2D[16];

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

        if (visionObstacleLayer.value == 0)
        {
            int wallsLayer = LayerMask.NameToLayer("Walls");
            if (wallsLayer >= 0)
                visionObstacleLayer = 1 << wallsLayer;
        }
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

        TriggerFleeFromThreat(attacker != null ? attacker.transform : null, applyKnockback: true);
    }

    private void TriggerFleeFromThreat(Transform threat, bool applyKnockback)
    {
        if (DialogueManager.Instance != null && DialogueManager.Instance.IsDialogueActive)
            DialogueManager.Instance.EndDialogue();

        isTalking = false;
        isWaiting = false;
        motor.SetLookDirection(Vector2.zero);
        motor.SetSolidCollisionEnabled(true);

        fleeThreat = threat;
        fleeTimer = fleeDuration;
        currentState = NpcState.Fleeing;

        if (applyKnockback && fleeThreat != null)
        {
            Vector2 awayDir = ((Vector2)transform.position - (Vector2)fleeThreat.position).normalized;
            if (awayDir.sqrMagnitude < 0.01f) awayDir = Random.insideUnitCircle.normalized;
            motor.ApplyKnockback(awayDir * hitKnockbackForce);
        }

        // Якщо NPC на вулиці і є будинок — намагаємось забігти додому, якщо двері не заблоковані зомбі
        if (!isIndoorsLocation && houseDoors.Count > 0 && TryRunHomeFromThreat())
            return;

        PickFleeDestination();
    }

    private bool TryRunHomeFromThreat()
    {
        DoorController bestDoor = null;
        float bestScore = float.MaxValue;

        for (int i = 0; i < houseDoors.Count; i++)
        {
            DoorController door = houseDoors[i];
            if (door == null || door.outsidePoint == null) continue;

            // Не біжимо до дверей, якщо зомбі стоїть ближче до них, ніж сам NPC
            if (fleeThreat != null)
            {
                float npcToDoor = Vector2.Distance(motor.FeetPosition, door.outsidePoint.position);
                float threatToDoor = Vector2.Distance(fleeThreat.position, door.outsidePoint.position);
                if (threatToDoor < npcToDoor * 0.85f)
                    continue;
            }

            float dist = Vector2.Distance(motor.FeetPosition, door.outsidePoint.position);
            if (dist < bestScore)
            {
                bestScore = dist;
                bestDoor = door;
            }
        }

        if (bestDoor == null) return false;

        activeDoor = bestDoor;
        lastUsedDoor = bestDoor;

        if (Vector2.Distance(motor.FeetPosition, bestDoor.outsidePoint.position) <= doorInteractDistance)
        {
            BeginWalkingThroughDoor(false);
            return true;
        }

        Collider2D doorCol = bestDoor.GetComponentInChildren<Collider2D>();
        List<Vector3> path = pathfinder.FindPath(
            motor.FeetPosition,
            bestDoor.outsidePoint.position,
            motor.ColliderOffset,
            doorCol,
            bestDoor.outsidePoint.position,
            allowHouseInterior: false
        );

        if (path != null && path.Count > 0)
        {
            currentState = NpcState.ReturningToDoorApproach;
            motor.SetIgnoredObstacle(doorCol);
            motor.SetPath(path, fleeSpeedMultiplier);
            return true;
        }

        return false;
    }

    private void Update()
    {
        if (noAI != lastNoAIState)
            ApplyNoAIState();

        UpdateSortingOrder();

        if (!noAI && (combatEntity == null || !combatEntity.IsDead))
        {
            threatScanTimer -= Time.deltaTime;
            if (threatScanTimer <= 0f)
            {
                threatScanTimer = 0.25f;
                ScanForVisibleMonsters();
            }
        }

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
            if (fleeThreat != null)
            {
                float distToThreat = Vector2.Distance(motor.FeetPosition, fleeThreat.position);
                if (distToThreat < monsterDetectRadius && HasLineOfSight(fleeThreat))
                    fleeTimer = fleeDuration;
                else if (distToThreat >= safeDistanceFromMonster)
                    fleeTimer -= Time.deltaTime * 1.5f;
                else
                    fleeTimer -= Time.deltaTime;
            }
            else
            {
                fleeTimer -= Time.deltaTime;
            }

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

    private void ScanForVisibleMonsters()
    {
        if (currentState == NpcState.WalkingThroughDoor) return;

        int count = Physics2D.OverlapCircleNonAlloc(motor.FeetPosition, monsterDetectRadius, threatScanBuffer);
        Transform nearestThreat = null;
        float nearestDist = float.MaxValue;

        for (int i = 0; i < count; i++)
        {
            Collider2D col = threatScanBuffer[i];
            if (col == null || col.transform.IsChildOf(transform)) continue;

            MonsterAI monster = col.GetComponentInParent<MonsterAI>();
            if (monster == null) continue;

            CharacterEntity monsterEntity = monster.GetComponent<CharacterEntity>();
            if (monsterEntity != null && monsterEntity.IsDead) continue;

            float dist = Vector2.Distance(motor.FeetPosition, monster.transform.position);
            if (dist >= nearestDist) continue;

            if (HasLineOfSight(monster.transform))
            {
                nearestDist = dist;
                nearestThreat = monster.transform;
            }
        }

        if (nearestThreat != null)
        {
            if (currentState == NpcState.Fleeing)
            {
                fleeThreat = nearestThreat;
                fleeTimer = fleeDuration;
            }
            else
            {
                TriggerFleeFromThreat(nearestThreat, applyKnockback: false);
            }
        }
    }

    private bool HasLineOfSight(Transform target)
    {
        if (target == null) return false;

        Vector2 origin = motor.FeetPosition;
        Vector2 targetPos = target.position;
        Vector2 dir = targetPos - origin;
        float dist = dir.magnitude;
        if (dist <= 0.1f) return true;

        int mask = visionObstacleLayer.value != 0 ? visionObstacleLayer.value : ~0;
        RaycastHit2D[] hits = Physics2D.RaycastAll(origin, dir.normalized, dist, mask);

        for (int i = 0; i < hits.Length; i++)
        {
            Collider2D col = hits[i].collider;
            if (col == null || col.isTrigger) continue;
            if (col.transform == transform || col.transform.IsChildOf(transform)) continue;
            if (col.transform == target || col.transform.IsChildOf(target)) continue;
            if (col.GetComponentInParent<CharacterEntity>() != null) continue;

            DoorController door = col.GetComponentInParent<DoorController>();
            if (door != null && door.IsOpen) continue;

            return false;
        }

        return true;
    }

    private bool IsMonsterNearPosition(Vector2 pos, float radius)
    {
        Collider2D[] hits = Physics2D.OverlapCircleAll(pos, radius);
        for (int i = 0; i < hits.Length; i++)
        {
            if (hits[i] == null) continue;
            MonsterAI monster = hits[i].GetComponentInParent<MonsterAI>();
            if (monster == null) continue;

            CharacterEntity entity = monster.GetComponent<CharacterEntity>();
            if (entity == null || !entity.IsDead)
                return true;
        }
        return false;
    }

    private void PickFleeDestination()
    {
        Vector2 awayDir = fleeThreat != null
            ? ((Vector2)transform.position - (Vector2)fleeThreat.position).normalized
            : Random.insideUnitCircle.normalized;

        if (awayDir.sqrMagnitude < 0.01f) awayDir = Vector2.right;

        if (isIndoorsLocation && house != null)
        {
            PickZoneDestination(IndoorCenter, indoorWidth, indoorHeight, -awayDir, allowHouseInterior: true, speedMult: fleeSpeedMultiplier);
            return;
        }

        Vector3 startFeet = motor.FeetPosition;
        for (int attempt = 0; attempt < 20; attempt++)
        {
            float angleOffset = Random.Range(-65f, 65f);
            Vector2 dir = Quaternion.Euler(0f, 0f, angleOffset) * awayDir;
            Vector3 candidate = startFeet + (Vector3)(dir * Random.Range(fleeDistance * 0.7f, fleeDistance * 1.25f));

            if (fleeThreat != null && Vector2.Distance(candidate, fleeThreat.position) < monsterDetectRadius * 0.9f)
                continue;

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
        {
            // Якщо NPC збирався вийти на вулицю, але там стоїть зомбі — скасовуємо вихід
            if (goingOut && IsMonsterNearPosition(activeDoor.outsidePoint.position, monsterDetectRadius))
            {
                activeDoor = null;
                currentState = NpcState.WanderingIndoors;
                StartWaiting(Random.Range(minWaitTime, maxWaitTime));
                return;
            }

            BeginWalkingThroughDoor(goingOut);
        }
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
        float speedMult = fleeThreat != null ? fleeSpeedMultiplier : 1f;
        motor.MoveDirectTo(targetPoint - (Vector3)motor.ColliderOffset, doorExitReachDistance, speedMult);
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

            if (fleeThreat != null && fleeTimer > 0f)
            {
                currentState = NpcState.Fleeing;
                PickFleeDestination();
            }
            else
            {
                currentState = NpcState.WanderingIndoors;
                ResetIndoorCounters();
                StartWaiting(Random.Range(minWaitTime, maxWaitTime));
            }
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
            if (door == null || door.insidePoint == null || door.outsidePoint == null) continue;

            // Не виходимо з дому, якщо біля дверей зовні є зомбі
            if (IsMonsterNearPosition(door.outsidePoint.position, monsterDetectRadius))
                continue;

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
        float speedMult = fleeThreat != null ? fleeSpeedMultiplier : 1f;
        List<Vector3> path = pathfinder.FindPath(motor.FeetPosition, activeDoor.outsidePoint.position, motor.ColliderOffset, doorCol, activeDoor.outsidePoint.position, allowHouseInterior: false);
        if (path != null && path.Count > 0)
        {
            motor.SetIgnoredObstacle(doorCol);
            motor.SetPath(path, speedMult);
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

            // Уникаємо точок поруч із зомбі
            if (IsMonsterNearPosition(randomPos, monsterDetectRadius * 0.8f))
                continue;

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