using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Tilemaps;

[RequireComponent(typeof(EntityMotor2D), typeof(GridPathfinder2D), typeof(MonsterCombatant))]
public class MonsterAI : MonoBehaviour
{
    private enum MonsterState
    {
        Idle,
        Patrol,
        Chase,
        BreachingDoor,
        PassingDoor
    }

    [Header("Detection & Memory")]
    [SerializeField] private float aggroRadius = 7.5f;
    [SerializeField] private float loseAggroRadius = 12f;
    [SerializeField] private float memoryDuration = 9f;
    [SerializeField] private LayerMask visionObstacleLayer;
    [SerializeField] private LayerMask interiorFloorLayer;
    [SerializeField] private LayerMask targetLayers = ~0;
    [SerializeField] private string playerTag = "Player";

    [Header("Melee Attack")]
    [SerializeField] private float attackRange = 1.25f;
    [SerializeField] private float chaseSpeedMultiplier = 1.3f;
    [SerializeField] private float repathInterval = 0.25f;
    [SerializeField] private float targetSwitchMargin = 0.75f;

    [Header("Doors & Breaching")]
    [SerializeField] private float doorInteractDistance = 1.25f;
    [SerializeField] private float doorExitReachDistance = 0.15f;

    [Header("Patrol & Loitering")]
    [SerializeField] private float patrolRadius = 4f;
    [SerializeField] private float patrolWaitMin = 1.2f;
    [SerializeField] private float patrolWaitMax = 2.8f;

    [Header("Idle Ambient Audio (2D Distance)")]
    [SerializeField] private AudioSource ambientAudioSource;
    [SerializeField] private AudioClip[] idleSounds;
    [SerializeField] private Vector2 idleSoundCooldownRange = new Vector2(4f, 10f);
    [SerializeField] private float idleSoundMaxDistance = 11f;
    [Range(0f, 1f)][SerializeField] private float idleSoundVolume = 0.85f;

    private EntityMotor2D motor;
    private GridPathfinder2D pathfinder;
    private MonsterCombatant combatant;

    private MonsterState state = MonsterState.Idle;
    private Vector3 loiterAnchor;
    private Transform targetTransform;
    private IDamageable targetDamageable;
    private Collider2D targetCollider;

    private Vector3 lastKnownTargetPos;
    private Transform lastKnownTargetHouse;
    private bool wasTargetVisibleLastFrame = false;
    private float memoryTimer = 0f;
    private bool hasRememberedLocation = false;
    private bool investigatingLastPos = false;

    private DoorController targetDoor;
    private DoorController lastPassedDoor;
    private float doorReuseCooldown = 0f;
    private Vector3 doorExitTarget;
    private float doorHitTimer = 0f;

    private float stateTimer = 0f;
    private float repathTimer = 0f;
    private float targetScanTimer = 0f;
    private float idleSoundTimer = 0f;
    private Transform cachedPlayer;

    private readonly Collider2D[] targetScanBuffer = new Collider2D[24];

    private void Awake()
    {
        motor = GetComponent<EntityMotor2D>();
        pathfinder = GetComponent<GridPathfinder2D>();
        combatant = GetComponent<MonsterCombatant>();
        loiterAnchor = transform.position;

        if (interiorFloorLayer.value == 0)
        {
            int floorLayer = LayerMask.NameToLayer("Interior Zone Layer");
            if (floorLayer >= 0)
                interiorFloorLayer = 1 << floorLayer;
        }

        if (visionObstacleLayer.value == 0)
        {
            int wallsLayer = LayerMask.NameToLayer("Walls");
            if (wallsLayer >= 0)
                visionObstacleLayer = 1 << wallsLayer;
        }

        SetupAmbientAudio();
    }

    private void SetupAmbientAudio()
    {
        if (ambientAudioSource == null)
            ambientAudioSource = GetComponent<AudioSource>();

        if (ambientAudioSource == null && idleSounds != null && idleSounds.Length > 0)
            ambientAudioSource = gameObject.AddComponent<AudioSource>();

        if (ambientAudioSource != null)
        {
            ambientAudioSource.playOnAwake = false;
            ambientAudioSource.spatialBlend = 0f;
        }
    }

    private void OnEnable()
    {
        motor.OnDestinationReached += HandleDestinationReached;
        motor.OnBlockedOrStuck += HandleBlockedOrStuck;
        combatant.OnDamaged += HandleDamaged;
    }

    private void OnDisable()
    {
        motor.OnDestinationReached -= HandleDestinationReached;
        motor.OnBlockedOrStuck -= HandleBlockedOrStuck;
        combatant.OnDamaged -= HandleDamaged;
    }

    private void Start()
    {
        stateTimer = Random.Range(0.5f, patrolWaitMin);
        idleSoundTimer = Random.Range(idleSoundCooldownRange.x, idleSoundCooldownRange.y);
    }

    private void Update()
    {
        if (combatant.IsDead) return;

        if (doorReuseCooldown > 0f)
            doorReuseCooldown -= Time.deltaTime;

        targetScanTimer -= Time.deltaTime;
        if (targetScanTimer <= 0f)
        {
            targetScanTimer = 0.25f;
            if (state == MonsterState.Idle || state == MonsterState.Patrol)
                TryAcquireNearestTarget(allowSwitch: false);
            else if (state == MonsterState.Chase)
                TryAcquireNearestTarget(allowSwitch: true);
        }

        switch (state)
        {
            case MonsterState.Chase:
                UpdateChase();
                break;

            case MonsterState.BreachingDoor:
                UpdateBreachingDoor();
                break;

            case MonsterState.PassingDoor:
                if (!motor.IsMoving || Vector2.Distance(motor.FeetPosition, doorExitTarget) <= doorExitReachDistance)
                {
                    FinishPassingDoor();
                }
                break;

            case MonsterState.Idle:
                UpdateIdleAmbientAudio();
                stateTimer -= Time.deltaTime;
                if (stateTimer <= 0f)
                    StartPatrol();
                break;
        }
    }

    private Transform GetHouseAt(Vector2 worldPos)
    {
        if (interiorFloorLayer.value != 0)
        {
            bool prevQueries = Physics2D.queriesHitTriggers;
            Physics2D.queriesHitTriggers = true;
            Collider2D floor = Physics2D.OverlapPoint(worldPos, interiorFloorLayer);
            Physics2D.queriesHitTriggers = prevQueries;

            if (floor != null)
                return floor.transform.parent != null ? floor.transform.parent : floor.transform;
        }

        // Резервна перевірка по тайлам Floor_Tilemap та по точках InsidePoint дверей будинку
        DoorController[] allDoors = FindObjectsByType<DoorController>(FindObjectsSortMode.None);
        for (int i = 0; i < allDoors.Length; i++)
        {
            DoorController door = allDoors[i];
            if (door == null || door.insidePoint == null) continue;

            Transform houseRoot = door.transform.parent;
            if (houseRoot == null) continue;

            Tilemap[] tilemaps = houseRoot.GetComponentsInChildren<Tilemap>(true);
            for (int t = 0; t < tilemaps.Length; t++)
            {
                if (tilemaps[t] == null) continue;
                if (!tilemaps[t].name.ToLower().Contains("floor")) continue;

                Vector3Int cell = tilemaps[t].WorldToCell(worldPos);
                if (tilemaps[t].HasTile(cell))
                    return houseRoot;
            }

            if (Vector2.Distance(worldPos, door.insidePoint.position) <= 1.25f)
                return houseRoot;
        }

        return null;
    }

    private bool IsInsideHouse(Vector2 worldPos)
    {
        return GetHouseAt(worldPos) != null;
    }

    private void UpdateIdleAmbientAudio()
    {
        if (idleSounds == null || idleSounds.Length == 0) return;

        idleSoundTimer -= Time.deltaTime;
        if (idleSoundTimer > 0f) return;

        idleSoundTimer = Random.Range(idleSoundCooldownRange.x, idleSoundCooldownRange.y);

        if (cachedPlayer == null)
        {
            GameObject playerObj = GameObject.FindGameObjectWithTag(playerTag);
            if (playerObj != null) cachedPlayer = playerObj.transform;
        }

        Vector2 listenerPos = cachedPlayer != null
            ? (Vector2)cachedPlayer.position
            : (Camera.main != null ? (Vector2)Camera.main.transform.position : (Vector2)transform.position);

        float dist = Vector2.Distance((Vector2)transform.position, listenerPos);
        if (dist > idleSoundMaxDistance) return;

        if (ambientAudioSource == null)
            SetupAmbientAudio();

        if (ambientAudioSource == null) return;

        AudioClip clip = idleSounds[Random.Range(0, idleSounds.Length)];
        if (clip == null) return;

        float volumeFactor = 1f - Mathf.Clamp01(dist / Mathf.Max(0.1f, idleSoundMaxDistance));
        ambientAudioSource.pitch = Random.Range(0.9f, 1.1f);
        ambientAudioSource.PlayOneShot(clip, idleSoundVolume * volumeFactor);
    }

    private void HandleDamaged(float damage, GameObject attacker)
    {
        if (combatant.IsDead || attacker == null) return;

        IDamageable dmg = attacker.GetComponentInParent<IDamageable>();
        if (dmg != null && !dmg.IsDead && dmg.TargetTransform != transform)
        {
            SetTarget(dmg.TargetTransform, dmg);
            Vector2 knockDir = ((Vector2)transform.position - (Vector2)attacker.transform.position).normalized;
            motor.ApplyKnockback(knockDir * 3.5f);
        }
    }

    private void SetTarget(Transform target, IDamageable dmg)
    {
        targetTransform = target;
        targetDamageable = dmg;
        targetCollider = target.GetComponentInChildren<Collider2D>();
        lastKnownTargetPos = target.position;
        lastKnownTargetHouse = GetHouseAt(target.position);
        loiterAnchor = lastKnownTargetPos;
        wasTargetVisibleLastFrame = true;
        hasRememberedLocation = true;
        investigatingLastPos = false;
        memoryTimer = memoryDuration;

        motor.SetSolidCollisionEnabled(true);
        state = MonsterState.Chase;
        repathTimer = 0f;
    }

    private void TryAcquireNearestTarget(bool allowSwitch)
    {
        ContactFilter2D filter = new ContactFilter2D();
        filter.useTriggers = true;
        filter.SetLayerMask(targetLayers);

        int count = Physics2D.OverlapCircle(motor.FeetPosition, aggroRadius, filter, targetScanBuffer);

        IDamageable bestTarget = null;
        Transform bestTransform = null;
        float bestDist = float.MaxValue;

        for (int i = 0; i < count; i++)
        {
            Collider2D col = targetScanBuffer[i];
            if (col == null || col.transform.IsChildOf(transform) || col.gameObject == gameObject)
                continue;

            if (col.GetComponentInParent<MonsterAI>() != null)
                continue;

            bool isPlayer = col.CompareTag(playerTag) || col.GetComponentInParent<PlayerStats>() != null;
            NpcCombatant npc = col.GetComponentInParent<NpcCombatant>();

            if (!isPlayer && npc == null)
                continue;

            IDamageable dmg = col.GetComponentInParent<IDamageable>();
            if (dmg == null || dmg.IsDead || dmg.TargetTransform == null)
                continue;

            float dist = Vector2.Distance(motor.FeetPosition, dmg.TargetTransform.position);
            if (dist >= bestDist) continue;

            if (HasLineOfSight(dmg.TargetTransform))
            {
                bestDist = dist;
                bestTarget = dmg;
                bestTransform = dmg.TargetTransform;
            }
        }

        if (bestTarget == null || bestTransform == null) return;

        if (!allowSwitch || targetTransform == null)
        {
            SetTarget(bestTransform, bestTarget);
            return;
        }

        if (bestTransform != targetTransform)
        {
            bool currentVisible = HasLineOfSight(targetTransform);
            float currentDist = GetDistanceToTarget();

            if (!currentVisible || bestDist + targetSwitchMargin < currentDist)
            {
                SetTarget(bestTransform, bestTarget);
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
            if (col == null || col.isTrigger)
                continue;

            if (col.transform == transform || col.transform.IsChildOf(transform))
                continue;
            if (col.transform == target || col.transform.IsChildOf(target))
                continue;

            if (col.GetComponentInParent<CharacterEntity>() != null)
                continue;

            DoorController door = col.GetComponentInParent<DoorController>();
            if (door != null && door.IsOpen)
                continue;

            return false;
        }

        return true;
    }

    private float GetDistanceToTarget()
    {
        if (targetTransform == null) return float.MaxValue;

        if (targetCollider != null)
        {
            Vector2 closest = targetCollider.ClosestPoint(motor.FeetPosition);
            return Vector2.Distance(motor.FeetPosition, closest);
        }

        return Vector2.Distance(motor.FeetPosition, targetTransform.position);
    }

    private void UpdateChase()
    {
        if (targetTransform == null || targetDamageable == null || targetDamageable.IsDead)
        {
            LoseTarget();
            return;
        }

        float distance = GetDistanceToTarget();
        bool canSee = distance <= loseAggroRadius && HasLineOfSight(targetTransform);

        if (canSee)
        {
            lastKnownTargetPos = targetTransform.position;
            lastKnownTargetHouse = GetHouseAt(targetTransform.position);
            loiterAnchor = lastKnownTargetPos;
            wasTargetVisibleLastFrame = true;
            hasRememberedLocation = true;
            investigatingLastPos = false;
            memoryTimer = memoryDuration;
        }
        else
        {
            // Якщо гравець зачинив двері перед носом або зайшов за поріг — запам'ятовуємо його позицію за дверима
            if (wasTargetVisibleLastFrame && distance <= loseAggroRadius)
            {
                lastKnownTargetPos = targetTransform.position;
                lastKnownTargetHouse = GetHouseAt(targetTransform.position);
                if (lastKnownTargetHouse == null)
                {
                    DoorController nearDoor = FindDoorNearPosition(targetTransform.position, 2.2f);
                    if (nearDoor != null && nearDoor.transform.parent != null)
                    {
                        lastKnownTargetHouse = nearDoor.transform.parent;
                        if (nearDoor.insidePoint != null)
                            lastKnownTargetPos = nearDoor.insidePoint.position;
                    }
                }
                loiterAnchor = lastKnownTargetPos;
                hasRememberedLocation = true;
                memoryTimer = memoryDuration;
            }
            wasTargetVisibleLastFrame = false;

            memoryTimer -= Time.deltaTime;
            if (memoryTimer <= 0f || distance > loseAggroRadius * 1.5f)
            {
                LoseTarget();
                return;
            }

            Transform monsterHouse = GetHouseAt(motor.FeetPosition);
            bool needDoorTransition = monsterHouse != lastKnownTargetHouse;

            if (!needDoorTransition && hasRememberedLocation && Vector2.Distance(motor.FeetPosition, lastKnownTargetPos) <= 0.65f)
            {
                LoseTarget();
                return;
            }

            investigatingLastPos = true;
        }

        if (canSee && distance <= attackRange)
        {
            motor.Stop();
            motor.SetLookDirection((Vector2)targetTransform.position - (Vector2)transform.position);
            combatant.TryAttack(targetDamageable);
            return;
        }

        Vector3 destination = canSee ? targetTransform.position : lastKnownTargetPos;
        Transform goalHouse = canSee ? GetHouseAt(targetTransform.position) : lastKnownTargetHouse;

        DoorController doorInWay = FindRelevantDoorInWay(goalHouse);
        if (doorInWay != null)
        {
            if (doorInWay.IsOpen)
            {
                BeginPassingThroughDoor(doorInWay);
                return;
            }
            else if (hasRememberedLocation)
            {
                BeginBreachingDoor(doorInWay);
                return;
            }
        }

        repathTimer -= Time.deltaTime;
        if (repathTimer <= 0f || !motor.IsMoving)
        {
            repathTimer = repathInterval;
            BuildSmartPathTo(destination, goalHouse);
        }
    }

    private DoorController FindDoorNearPosition(Vector2 pos, float radius)
    {
        DoorController[] allDoors = FindObjectsByType<DoorController>(FindObjectsSortMode.None);
        DoorController best = null;
        float bestDist = radius;

        for (int i = 0; i < allDoors.Length; i++)
        {
            DoorController d = allDoors[i];
            if (d == null) continue;
            float dist = Vector2.Distance(pos, d.transform.position);
            if (dist < bestDist)
            {
                bestDist = dist;
                best = d;
            }
        }

        return best;
    }

    private void BuildSmartPathTo(Vector3 destination, Transform goalHouse)
    {
        Transform monsterHouse = GetHouseAt(motor.FeetPosition);
        bool differentInteriorState = monsterHouse != goalHouse;

        if (differentInteriorState)
        {
            DoorController crossingDoor = FindDoorForHouseTransition(monsterHouse, goalHouse, destination);
            if (crossingDoor != null)
            {
                Transform approachPoint = monsterHouse == null ? crossingDoor.outsidePoint : crossingDoor.insidePoint;
                Collider2D doorCol = crossingDoor.BlockingCollider != null
                    ? crossingDoor.BlockingCollider
                    : crossingDoor.GetComponentInChildren<Collider2D>();

                float distToApproach = Vector2.Distance(motor.FeetPosition, approachPoint.position);
                float distToDoor = Vector2.Distance(motor.FeetPosition, crossingDoor.transform.position);

                if (distToApproach <= doorInteractDistance || distToDoor <= doorInteractDistance)
                {
                    if (crossingDoor.IsOpen)
                        BeginPassingThroughDoor(crossingDoor);
                    else if (hasRememberedLocation)
                        BeginBreachingDoor(crossingDoor);
                    return;
                }

                Vector3 walkableApproach = FindWalkableNear(approachPoint.position, doorCol, monsterHouse != null);
                List<Vector3> pathToDoor = pathfinder.FindPath(
                    motor.FeetPosition,
                    walkableApproach,
                    motor.ColliderOffset,
                    ignoredRoot: doorCol,
                    exactFinalTarget: walkableApproach,
                    allowHouseInterior: monsterHouse != null
                );

                if (pathToDoor != null && pathToDoor.Count > 0)
                {
                    targetDoor = crossingDoor;
                    motor.SetIgnoredObstacle(doorCol);
                    motor.SetPath(pathToDoor, chaseSpeedMultiplier);
                    return;
                }
            }
        }

        List<Vector3> path = pathfinder.FindPath(
            motor.FeetPosition,
            destination,
            motor.ColliderOffset,
            allowHouseInterior: monsterHouse != null
        );

        if (path != null && path.Count > 0)
        {
            motor.SetIgnoredObstacle(null);
            motor.SetPath(path, chaseSpeedMultiplier);
            return;
        }

        if (investigatingLastPos)
            LoseTarget();
        else
            motor.Stop();
    }

    private Vector3 FindWalkableNear(Vector3 origin, Collider2D ignoredRoot, bool allowHouseInterior)
    {
        Vector3Int centerCell = pathfinder.WorldToCell(origin);
        if (pathfinder.IsCellWalkable(centerCell, gameObject, ignoredRoot, allowHouseInterior))
            return origin;

        for (int r = 1; r <= 2; r++)
        {
            for (int dx = -r; dx <= r; dx++)
            {
                for (int dy = -r; dy <= r; dy++)
                {
                    Vector3Int c = new Vector3Int(centerCell.x + dx, centerCell.y + dy, 0);
                    if (pathfinder.IsCellWalkable(c, gameObject, ignoredRoot, allowHouseInterior))
                        return pathfinder.CellToWorldCenter(c);
                }
            }
        }

        return origin;
    }

    private DoorController FindRelevantDoorInWay(Transform goalHouse)
    {
        Transform monsterHouse = GetHouseAt(motor.FeetPosition);
        if (monsterHouse == goalHouse) return null;

        DoorController[] allDoors = FindObjectsByType<DoorController>(FindObjectsSortMode.None);
        for (int i = 0; i < allDoors.Length; i++)
        {
            DoorController door = allDoors[i];
            if (door == null || door.outsidePoint == null || door.insidePoint == null) continue;
            if (door == lastPassedDoor && doorReuseCooldown > 0f) continue;
            if (!DoesDoorConnectHouses(door, monsterHouse, goalHouse)) continue;

            Transform approachPoint = monsterHouse == null ? door.outsidePoint : door.insidePoint;
            float distToDoor = Vector2.Distance(motor.FeetPosition, door.transform.position);
            float distToApproach = Vector2.Distance(motor.FeetPosition, approachPoint.position);

            if (distToDoor <= doorInteractDistance || distToApproach <= doorInteractDistance)
                return door;
        }

        return null;
    }

    private DoorController FindDoorForHouseTransition(Transform monsterHouse, Transform goalHouse, Vector3 goalPos)
    {
        DoorController[] allDoors = FindObjectsByType<DoorController>(FindObjectsSortMode.None);
        DoorController best = null;
        float bestScore = float.MaxValue;

        for (int i = 0; i < allDoors.Length; i++)
        {
            DoorController door = allDoors[i];
            if (door == null || door.outsidePoint == null || door.insidePoint == null) continue;
            if (door == lastPassedDoor && doorReuseCooldown > 0f) continue;

            if (!DoesDoorConnectHouses(door, monsterHouse, goalHouse))
                continue;

            float score = Vector2.Distance(motor.FeetPosition, door.transform.position) +
                          Vector2.Distance(door.transform.position, goalPos);

            if (score < bestScore)
            {
                bestScore = score;
                best = door;
            }
        }

        return best;
    }

    private bool DoesDoorConnectHouses(DoorController door, Transform monsterHouse, Transform goalHouse)
    {
        Transform doorHouse = door.transform.parent != null ? door.transform.parent : GetHouseAt(door.insidePoint.position);

        if (monsterHouse == null && goalHouse != null)
            return doorHouse == goalHouse;

        if (monsterHouse != null && goalHouse == null)
            return doorHouse == monsterHouse;

        if (monsterHouse != null && goalHouse != null)
            return doorHouse == monsterHouse || doorHouse == goalHouse;

        return false;
    }

    private void BeginPassingThroughDoor(DoorController door)
    {
        targetDoor = door;
        bool goingInside = !IsInsideHouse(motor.FeetPosition);
        doorExitTarget = goingInside ? door.insidePoint.position : door.outsidePoint.position;

        state = MonsterState.PassingDoor;
        motor.SetSolidCollisionEnabled(false);
        motor.MoveDirectTo(doorExitTarget - (Vector3)motor.ColliderOffset, doorExitReachDistance, chaseSpeedMultiplier);
    }

    private void FinishPassingDoor()
    {
        lastPassedDoor = targetDoor;
        doorReuseCooldown = 1.25f;
        targetDoor = null;

        motor.SetSolidCollisionEnabled(true);
        motor.SetIgnoredObstacle(null);
        state = MonsterState.Chase;
        repathTimer = 0f;
    }

    private void BeginBreachingDoor(DoorController door)
    {
        targetDoor = door;
        loiterAnchor = door.outsidePoint != null ? door.outsidePoint.position : transform.position;
        state = MonsterState.BreachingDoor;
        doorHitTimer = 0f;
        motor.Stop();
        motor.SetLookDirection((Vector2)door.transform.position - (Vector2)transform.position);
    }

    private void UpdateBreachingDoor()
    {
        if (targetDoor == null || !hasRememberedLocation)
        {
            state = MonsterState.Chase;
            return;
        }

        memoryTimer -= Time.deltaTime;
        if (memoryTimer <= 0f)
        {
            LoseTarget();
            return;
        }

        if (targetDoor.IsOpen)
        {
            BeginPassingThroughDoor(targetDoor);
            return;
        }

        if (Vector2.Distance(motor.FeetPosition, targetDoor.transform.position) > doorInteractDistance * 1.6f)
        {
            state = MonsterState.Chase;
            return;
        }

        motor.SetLookDirection((Vector2)targetDoor.transform.position - (Vector2)transform.position);

        doorHitTimer -= Time.deltaTime;
        if (doorHitTimer <= 0f)
        {
            float dmg = combatant.ConsumeDoorHitCooldown();
            doorHitTimer = combatant.AttackCooldown;
            targetDoor.TakeDoorDamage(dmg, gameObject);
        }
    }

    private void LoseTarget()
    {
        // Залишаємо точку патрулювання там, де зомбі втратив гравця, щоб він ошивався навколо будинку/дверей
        loiterAnchor = transform.position;

        targetTransform = null;
        targetDamageable = null;
        targetCollider = null;
        targetDoor = null;
        lastKnownTargetHouse = null;
        wasTargetVisibleLastFrame = false;
        hasRememberedLocation = false;
        investigatingLastPos = false;
        memoryTimer = 0f;

        motor.SetSolidCollisionEnabled(true);
        motor.SetIgnoredObstacle(null);
        motor.SetLookDirection(Vector2.zero);
        motor.Stop();

        state = MonsterState.Idle;
        stateTimer = Random.Range(patrolWaitMin, patrolWaitMax);
    }

    private void StartPatrol()
    {
        Vector3 feet = motor.FeetPosition;
        bool currentlyInside = IsInsideHouse(feet);

        for (int i = 0; i < 15; i++)
        {
            Vector2 offset = Random.insideUnitCircle * patrolRadius;
            Vector3 candidate = loiterAnchor + (Vector3)offset;
            Vector3Int cell = pathfinder.WorldToCell(candidate);

            if (IsInsideHouse(candidate) != currentlyInside)
                continue;

            if (!pathfinder.IsCellWalkable(cell, gameObject, allowHouseInterior: currentlyInside))
                continue;

            List<Vector3> path = pathfinder.FindPath(feet, candidate, motor.ColliderOffset, allowHouseInterior: currentlyInside);
            if (path != null && path.Count > 0)
            {
                state = MonsterState.Patrol;
                motor.SetPath(path, 0.85f);
                return;
            }
        }

        state = MonsterState.Idle;
        stateTimer = 1f;
    }

    private void HandleDestinationReached()
    {
        if (state == MonsterState.PassingDoor)
        {
            FinishPassingDoor();
            return;
        }

        if (state == MonsterState.Chase && investigatingLastPos)
        {
            Transform monsterHouse = GetHouseAt(motor.FeetPosition);
            if (monsterHouse == lastKnownTargetHouse)
            {
                LoseTarget();
            }
            else
            {
                repathTimer = 0f;
            }
            return;
        }

        if (state == MonsterState.Patrol)
        {
            state = MonsterState.Idle;
            stateTimer = Random.Range(patrolWaitMin, patrolWaitMax);
        }
    }

    private void HandleBlockedOrStuck(Vector2 blockedDir)
    {
        if (state == MonsterState.PassingDoor)
        {
            FinishPassingDoor();
            return;
        }

        if (state == MonsterState.Chase)
        {
            DoorController door = FindRelevantDoorInWay(lastKnownTargetHouse);
            if (door != null)
            {
                if (door.IsOpen)
                    BeginPassingThroughDoor(door);
                else if (hasRememberedLocation)
                    BeginBreachingDoor(door);
                return;
            }

            if (investigatingLastPos)
            {
                Transform monsterHouse = GetHouseAt(motor.FeetPosition);
                if (monsterHouse == lastKnownTargetHouse)
                {
                    LoseTarget();
                    return;
                }
            }

            repathTimer = 0.1f;
            return;
        }

        if (state == MonsterState.Patrol)
        {
            state = MonsterState.Idle;
            stateTimer = 1f;
        }
    }

    private void OnDrawGizmosSelected()
    {
        Gizmos.color = new Color(1f, 0.6f, 0f, 0.5f);
        Gizmos.DrawWireSphere(transform.position, aggroRadius);

        Gizmos.color = Color.red;
        Gizmos.DrawWireSphere(transform.position, attackRange);
    }
}