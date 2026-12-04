// EntityMotor2D.cs
using System;
using System.Collections.Generic;
using UnityEngine;

[RequireComponent(typeof(Rigidbody2D))]
public class EntityMotor2D : MonoBehaviour
{
    [Header("Movement Speed")]
    [SerializeField] private float moveSpeed = 2.2f;
    [SerializeField] private float waypointReachDistance = 0.08f;
    [SerializeField] private float stuckTimeThreshold = 0.35f;

    [Header("Push & Knockback")]
    [SerializeField] private float playerPushSpeed = 1.2f;
    [SerializeField] private float pushDecay = 12f;
    [SerializeField] private LayerMask obstacleLayer;

    private Rigidbody2D rb;
    private Animator animator;
    private Collider2D solidCollider;

    private List<Vector3> currentPath = new List<Vector3>();
    private int currentWaypointIndex = 0;

    private Vector2 directTarget;
    private bool hasDirectTarget = false;
    private float directStopDistance = 0.1f;

    private Vector2 currentMoveDir;
    private Vector2 pushVelocity;
    private Vector2 lookDirOverride;
    private float speedMultiplier = 1f;

    private Vector2 lastCheckPosition;
    private float stuckTimer = 0f;
    private Collider2D ignoredObstacleRoot;

    public event Action OnDestinationReached;
    public event Action<Vector2> OnBlockedOrStuck;

    public bool IsMoving => HasPath || hasDirectTarget;
    public bool HasPath => currentPath != null && currentWaypointIndex < currentPath.Count;
    public Vector2 FeetPosition => rb.position + ColliderOffset;

    public Vector2 ColliderOffset => solidCollider != null
        ? Vector2.Scale(solidCollider.offset, (Vector2)transform.lossyScale)
        : Vector2.zero;

    private void Awake()
    {
        rb = GetComponent<Rigidbody2D>();
        animator = GetComponent<Animator>();

        Collider2D[] colliders = GetComponentsInChildren<Collider2D>(true);
        for (int i = 0; i < colliders.Length; i++)
        {
            if (colliders[i] != null && !colliders[i].isTrigger)
            {
                solidCollider = colliders[i];
                break;
            }
        }

        rb.bodyType = RigidbodyType2D.Dynamic;
        rb.mass = 0.35f;
        rb.linearDamping = 14f;
        rb.gravityScale = 0f;
        rb.freezeRotation = true;
        lastCheckPosition = rb.position;
    }

    private void Update()
    {
        UpdateAnimation();
    }

    private void FixedUpdate()
    {
        if (pushVelocity.sqrMagnitude > 0.0001f)
            pushVelocity = Vector2.MoveTowards(pushVelocity, Vector2.zero, pushDecay * Time.fixedDeltaTime);
        else
            pushVelocity = Vector2.zero;

        if (hasDirectTarget)
        {
            StepDirectMove();
            return;
        }

        if (!HasPath)
        {
            currentMoveDir = Vector2.zero;
            stuckTimer = 0f;
            lastCheckPosition = rb.position;

            if (pushVelocity.sqrMagnitude > 0.0001f)
                rb.MovePosition(rb.position + pushVelocity * Time.fixedDeltaTime);
            return;
        }

        StepPathMove();
    }

    public void SetPath(List<Vector3> path, float customSpeedMultiplier = 1f)
    {
        hasDirectTarget = false;
        speedMultiplier = customSpeedMultiplier;
        currentPath = path ?? new List<Vector3>();
        currentWaypointIndex = 0;
        stuckTimer = 0f;
        lastCheckPosition = rb.position;
    }

    public void MoveDirectTo(Vector3 worldPos, float stopDistance = 0.1f, float customSpeedMultiplier = 1f)
    {
        currentPath.Clear();
        currentWaypointIndex = 0;
        directTarget = worldPos;
        directStopDistance = stopDistance;
        speedMultiplier = customSpeedMultiplier;
        hasDirectTarget = true;
        stuckTimer = 0f;
        lastCheckPosition = rb.position;
    }

    public void Stop()
    {
        currentPath.Clear();
        currentWaypointIndex = 0;
        hasDirectTarget = false;
        currentMoveDir = Vector2.zero;
        stuckTimer = 0f;
    }

    public void SetLookDirection(Vector2 dir)
    {
        lookDirOverride = dir.sqrMagnitude > 0.001f ? dir.normalized : Vector2.zero;
    }

    public void ApplyKnockback(Vector2 impulse)
    {
        pushVelocity = impulse;
        stuckTimer = 0f;
    }

    public void SetSolidCollisionEnabled(bool enabled)
    {
        if (solidCollider != null)
            solidCollider.enabled = enabled;
    }

    public void SetIgnoredObstacle(Collider2D root)
    {
        ignoredObstacleRoot = root;
    }

    private void StepDirectMove()
    {
        Vector2 pos = rb.position;
        Vector2 diff = directTarget - pos;

        if (diff.magnitude <= directStopDistance)
        {
            hasDirectTarget = false;
            currentMoveDir = Vector2.zero;
            OnDestinationReached?.Invoke();
            return;
        }

        currentMoveDir = diff.normalized;
        float speed = moveSpeed * speedMultiplier;
        rb.MovePosition(pos + (currentMoveDir * speed + pushVelocity) * Time.fixedDeltaTime);
    }

    private void StepPathMove()
    {
        Vector2 wpTarget = currentPath[currentWaypointIndex];
        Vector2 pos = rb.position;
        Vector2 diff = wpTarget - pos;

        if (diff.magnitude <= waypointReachDistance)
        {
            currentWaypointIndex++;
            stuckTimer = 0f;
            lastCheckPosition = pos;

            if (currentWaypointIndex >= currentPath.Count)
            {
                currentMoveDir = Vector2.zero;
                OnDestinationReached?.Invoke();
            }
            return;
        }

        Vector2 dir = diff.normalized;
        float speed = moveSpeed * speedMultiplier;

        if (pushVelocity.sqrMagnitude < 0.05f && (IsBlockedAhead(dir) || CheckIfStuck(pos, speed)))
        {
            stuckTimer = 0f;
            lastCheckPosition = pos;
            Stop();
            OnBlockedOrStuck?.Invoke(dir);
            return;
        }

        currentMoveDir = dir;
        rb.MovePosition(pos + (currentMoveDir * speed + pushVelocity) * Time.fixedDeltaTime);
    }

    private bool CheckIfStuck(Vector2 currentPos, float speed)
    {
        float movedDistance = Vector2.Distance(currentPos, lastCheckPosition);
        float minExpectedMove = speed * Time.fixedDeltaTime * 0.25f;

        if (movedDistance < minExpectedMove)
        {
            stuckTimer += Time.fixedDeltaTime;
            if (stuckTimer >= stuckTimeThreshold)
                return true;
        }
        else
        {
            stuckTimer = 0f;
            lastCheckPosition = currentPos;
        }

        return false;
    }

    private bool IsBlockedAhead(Vector2 direction)
    {
        Vector2 checkOrigin = rb.position + ColliderOffset;
        Vector2 boxSize = solidCollider != null
            ? (Vector2)solidCollider.bounds.size * 0.85f
            : Vector2.one * 0.35f;

        RaycastHit2D[] hits = Physics2D.BoxCastAll(checkOrigin, boxSize, 0f, direction, 0.22f, obstacleLayer);
        for (int i = 0; i < hits.Length; i++)
        {
            Collider2D col = hits[i].collider;
            if (col == null || col.gameObject == gameObject || col.isTrigger)
                continue;

            if (ignoredObstacleRoot != null &&
                (col == ignoredObstacleRoot || col.transform.IsChildOf(ignoredObstacleRoot.transform)))
                continue;

            return true;
        }

        return false;
    }

    private void OnCollisionStay2D(Collision2D collision)
    {
        if (solidCollider != null && !solidCollider.enabled) return;

        if (collision.collider != null && collision.collider.CompareTag("Player"))
        {
            if (IsMoving)
            {
                Vector2 awayFromPlayer = ((Vector2)transform.position - (Vector2)collision.transform.position).normalized;
                if (awayFromPlayer.sqrMagnitude < 0.01f) awayFromPlayer = Vector2.right;
                pushVelocity = awayFromPlayer * playerPushSpeed;
            }
            stuckTimer = 0f;
            return;
        }

        if (!IsMoving || currentMoveDir.sqrMagnitude < 0.01f) return;

        for (int i = 0; i < collision.contactCount; i++)
        {
            Vector2 normal = collision.GetContact(i).normal;
            if (Vector2.Dot(currentMoveDir, -normal) > 0.5f)
            {
                stuckTimer += Time.fixedDeltaTime * 2f;
                if (stuckTimer >= stuckTimeThreshold)
                {
                    Vector2 blocked = currentMoveDir;
                    Stop();
                    OnBlockedOrStuck?.Invoke(blocked);
                }
                break;
            }
        }
    }

    private void UpdateAnimation()
    {
        if (animator == null) return;

        if (!IsMoving && lookDirOverride.sqrMagnitude > 0.001f)
        {
            animator.SetFloat("X", lookDirOverride.x);
            animator.SetFloat("Y", lookDirOverride.y);
            animator.SetFloat("Speed", 0f);
            return;
        }

        animator.SetFloat("X", currentMoveDir.x);
        animator.SetFloat("Y", currentMoveDir.y);
        animator.SetFloat("Speed", currentMoveDir.sqrMagnitude);
    }

    private void OnDrawGizmosSelected()
    {
        if (Application.isPlaying && currentPath != null && currentPath.Count > 0)
        {
            Gizmos.color = Color.cyan;
            for (int i = currentWaypointIndex; i < currentPath.Count - 1; i++)
            {
                Gizmos.DrawLine(currentPath[i], currentPath[i + 1]);
            }
        }
    }
}