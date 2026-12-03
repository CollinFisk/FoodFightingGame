using UnityEngine;
using UnityEngine.InputSystem;

[System.Serializable]
public struct AttackFrameData
{
    public string attackName;
    [Header("Frame Data (30 FPS)")]
    public int startupTicks;
    public int activeTicks;
    public int recoveryTicks;

    [Header("Hitbox Geometry (Relative to Player)")]
    public Vector2 hitboxOffset; // e.g., (1.2, 0.2) for forward punch
    public Vector2 hitboxSize;   // e.g., (1.0, 0.8)

    [Header("Combat Properties")]
    public int damage;
    public Vector2 knockback;    // e.g., (6f, 4f) launches opponent away and up
    public int hitstunTicks;     // How many ticks the opponent is stunned

    public readonly int TotalTicks => startupTicks + activeTicks + recoveryTicks;
}

[RequireComponent(typeof(Rigidbody2D))]
[RequireComponent(typeof(PlayerInput))]
public class Player1Controller : MonoBehaviour, IDamageable
{
    #region StoreData
    public enum AimDirection
    {
        Right,      // 0
        UpRight,    // 1
        Up,         // 2
        UpLeft,     // 3
        Left,       // 4
        DownLeft,   // 5
        Down,       // 6
        DownRight,  // 7
        Neutral     // 8
    }

    [Header("Component References")]
    private Rigidbody2D rb;
    private PlayerInput inputComponent;
    private Transform Attacker;
    private MeleeAttacks AttackMelee;

    [Header("Input & Ground Detection")]
    private Vector2 moveInput = Vector2.zero;
    [SerializeField] private LayerMask ground;
    [SerializeField] private float groundCheckRange = 0.2f;
    [SerializeField] private float deadzone = 0.25f;
    private RaycastHit2D OnGround;
    public bool onGround;

    [Header("Character Stats")]
    [SerializeField] private int health = 100;
    [SerializeField] private int maxHealth = 100;
    [SerializeField] private float jumpVelocity = 12f;
    [SerializeField] private float speed = 8f;

    [Header("Stat Modifiers")]
    public float speedMult = 1f;
    public float attackSpeedMult = 1f;
    public float jumpHeightMult = 1f;

    [Header("State & Facing")]
    [SerializeField] private bool canJump = true;
    [SerializeField] private bool canAttack = true;
    private bool facingRight = true;
    private bool isAttacking = false;

    [Header("30 FPS Tick & Buffer Tracking")]
    private int currentTick = 0;
    private int currentAttackElapsedTicks = 0;
    private int attackBufferTicks = 0;
    private int jumpBufferTicks = 0;
    public int bufferWindow = 3; // 3 ticks at 30 FPS (0.1 seconds)

    [Header("Custom Tick Physics (30 FPS)")]
    [SerializeField] private float gravityPerTick = -1.2f;     // Downward acceleration added each tick
    [SerializeField] private float maxFallSpeed = -18f;      // Terminal velocity
    [SerializeField] private BoxCollider2D bodyCollider;  // Your player's main body collider
    private Vector2 velocity = Vector2.zero;

    [Header("Attack Frame Data (30 FPS)")]
    [SerializeField] private AttackFrameData jabData = new() { attackName = "Jab", startupTicks = 2, activeTicks = 2, recoveryTicks = 4 };
    [SerializeField] private AttackFrameData runningJabData = new() { attackName = "RunningJab", startupTicks = 3, activeTicks = 2, recoveryTicks = 6 };
    [SerializeField] private AttackFrameData upJabData = new() { attackName = "UpJab", startupTicks = 2, activeTicks = 2, recoveryTicks = 5 };
    [SerializeField] private AttackFrameData airKickData = new() { attackName = "AirKick", startupTicks = 2, activeTicks = 3, recoveryTicks = 4 };
    [SerializeField] private AttackFrameData forwardAirData = new() { attackName = "ForwardAir", startupTicks = 3, activeTicks = 3, recoveryTicks = 5 };
    [SerializeField] private AttackFrameData fallingKickData = new() { attackName = "FallingKick", startupTicks = 2, activeTicks = 4, recoveryTicks = 5 };
    [SerializeField] private AttackFrameData upAirData = new() { attackName = "UpAir", startupTicks = 2, activeTicks = 2, recoveryTicks = 5 };
    [SerializeField] private AttackFrameData downAirData = new() { attackName = "DownAir", startupTicks = 3, activeTicks = 3, recoveryTicks = 6 };
    private AttackFrameData activeAttack;
    public AimDirection CurrentDirection { get; private set; } = AimDirection.Neutral;
    public Vector2 SnappedVector { get; private set; } = Vector2.right;
    #endregion
    void Awake()
    {
        rb = GetComponent<Rigidbody2D>();
        inputComponent = GetComponent<PlayerInput>();
        if (transform.childCount > 0)
        {
            Attacker = transform.GetChild(0);
            AttackMelee = Attacker.GetComponent<MeleeAttacks>();
        }
    }
    private void Start()
    {
        canAttack = true;
        canJump = true;
        isAttacking = false;
        rb.bodyType = RigidbodyType2D.Kinematic;
        rb.linearVelocity = Vector2.zero;
    }

    private void OnEnable()
    {
        TickManager.OnTick += OnTick;
    }

    private void OnDisable()
    {
        TickManager.OnTick -= OnTick;
    }

    private void OnTick(int tick)
    {
        currentTick = tick;

        // 1. Ground Check

        // 2. Read 8-Way Stick Direction
        UpdateAimDirection(moveInput);

        // 3. Decrement Input Buffers
        if (attackBufferTicks > 0) attackBufferTicks--;

        // 4. Process Active Attack Frames (Startup -> Active -> Recovery)
        if (isAttacking)
        {
 
                bool wasAirborne = !onGround;
                ProcessAttackTick();
                if (!onGround) HandleMovementTick();
                ApplyCustomPhysicsTick();

                // If we started the tick in the air and just touched the ground, cancel the air attack!
                if (wasAirborne && onGround)
                {
                    isAttacking = false;
                    canAttack = true;
                    velocity.x = 0f; // Stop sliding on landing
                    Debug.Log($"[Tick {currentTick}] Aerial attack landing-canceled!");
                }
            return; // Lock normal movement while attacking
        }

        // 5. Execute Buffered Attack
        if (attackBufferTicks > 0 && canAttack)
        {
            attackBufferTicks = 0;
            ChooseAndStartAttack();
            ApplyCustomPhysicsTick();
            return;
        }

        // 6. Execute Buffered Jump
        JumpTick();

        // 7. Rotation & Movement
        RotationFlipController();
        HandleMovementTick();

        ApplyCustomPhysicsTick();
    }

    #region Input System Callbacks (Only record inputs/buffers)

    public void Move(InputAction.CallbackContext context)
    {
        moveInput = context.ReadValue<Vector2>();
    }

    public void PressA(InputAction.CallbackContext context)
    {
        if (context.performed)
        {
            attackBufferTicks = bufferWindow;
        }
    }

    public void Jump(InputAction.CallbackContext context)
    {
        if (context.started)
        {
            jumpBufferTicks = bufferWindow;
        }
    }

    public void PressLb(InputAction.CallbackContext context)
    {
        if (context.performed) Debug.Log("Read Lb Input");
    }

    public void PressRb(InputAction.CallbackContext context)
    {
        if (context.performed) Debug.Log("Read Rb Input");
    }

    public void PressB(InputAction.CallbackContext context)
    {
        if (context.performed) Debug.Log("Read B Input");
    }

    #endregion

    #region Tick Gameplay Logic

    private void HandleMovementTick()
    {
        if (CurrentDirection == AimDirection.Right ||
            CurrentDirection == AimDirection.UpRight ||
            CurrentDirection == AimDirection.DownRight ||
            CurrentDirection == AimDirection.Left ||
            CurrentDirection == AimDirection.UpLeft ||
            CurrentDirection == AimDirection.DownLeft)
        {
            velocity.x = moveInput.x * speed * speedMult;
        }
        else
        {
            velocity.x = 0f;
        }
    }

    private void JumpTick()
    {
        if (jumpBufferTicks > 0 && onGround && !isAttacking)
        {
            jumpBufferTicks = 0;
            onGround = false;
            canJump = false;
            velocity.y = jumpVelocity * jumpHeightMult;
            Debug.Log($"[Tick {currentTick}] Jumped!");
        }
    }

    private void ApplyCustomPhysicsTick()
    {
        if (!onGround)
        {
            velocity.y = Mathf.Max(velocity.y + gravityPerTick, maxFallSpeed);
        }

        float dt = 1f / 30f;
        Vector2 moveDelta = velocity * dt;

        if (moveDelta.x != 0f)
        {
            Vector2 dirX = new(Mathf.Sign(moveDelta.x), 0f);
            RaycastHit2D wallHit = Physics2D.BoxCast(
                bodyCollider.bounds.center, bodyCollider.bounds.size * 0.95f, 0f, dirX,
                Mathf.Abs(moveDelta.x), ground);
            if (wallHit.collider != null)
            {
                moveDelta.x = dirX.x * Mathf.Max(0f, wallHit.distance - 0.01f);
                velocity.x = 0f;
            }
        }

        // 4. Vertical Ground / Ceiling Check (Prevents falling through floors)
        if (moveDelta.y <= 0f) // Falling or grounded
        {
            float checkDist = Mathf.Max(Mathf.Abs(moveDelta.y), groundCheckRange);
            RaycastHit2D floorHit = Physics2D.BoxCast(
                bodyCollider.bounds.center,
                bodyCollider.bounds.size * 0.95f,
                0f,
                Vector2.down,
                checkDist,
                ground
            );

            if (floorHit.collider != null && floorHit.distance <= Mathf.Abs(moveDelta.y) + 0.02f)
            {
                moveDelta.y = -Mathf.Max(0f, floorHit.distance - 0.01f);
                velocity.y = 0f;
                onGround = true;
                canJump = true;
            }
            else
            {
                onGround = false;
                canJump = false;
            }
        }
        else // Rising upward (Jumping)
        {
            onGround = false;
            canJump = false;

            RaycastHit2D ceilingHit = Physics2D.BoxCast(
                bodyCollider.bounds.center,
                bodyCollider.bounds.size * 0.95f,
                0f,
                Vector2.up,
                moveDelta.y,
                ground
            );

            if (ceilingHit.collider != null)
            {
                moveDelta.y = Mathf.Max(0f, ceilingHit.distance - 0.01f);
                velocity.y = 0f;
            }
        }

        // 5. Commit final position for this tick
        transform.position += (Vector3)moveDelta;
    }

    private void ChooseAndStartAttack()
    {
        bool holdingHorizontal =
            CurrentDirection == AimDirection.Right || CurrentDirection == AimDirection.UpRight || CurrentDirection == AimDirection.DownRight ||
            CurrentDirection == AimDirection.Left || CurrentDirection == AimDirection.UpLeft || CurrentDirection == AimDirection.DownLeft;

        if (onGround)
        {
            if (CurrentDirection == AimDirection.Up || CurrentDirection == AimDirection.UpRight || CurrentDirection == AimDirection.UpLeft)
            {
                StartAttack(upJabData);
            }
            else if (Mathf.Abs(velocity.x) >= 1f || holdingHorizontal)
            {
                StartAttack(runningJabData);
            }
            else
            {
                StartAttack(jabData);
            }
        }
        else // In Air
        {
            if (CurrentDirection == AimDirection.Up)
            {
                StartAttack(upAirData);
            }
            else if (CurrentDirection == AimDirection.Down)
            {
                StartAttack(downAirData);
            }
            else if (holdingHorizontal)
            {
                if (velocity.y < 0f)
                    StartAttack(fallingKickData);
                else
                    StartAttack(forwardAirData);
            }
            else
            {
                StartAttack(airKickData);
            }
        }
    }

    private void StartAttack(AttackFrameData data)
    {
        isAttacking = true;
        canAttack = false;
        activeAttack = data;
        currentAttackElapsedTicks = 0;

        if (onGround) velocity.x = 0f; // Stop sliding on ground attack startup
        Debug.Log($"[Tick {currentTick}] Started {data.attackName}");
    }

    private void ProcessAttackTick()
    {
        currentAttackElapsedTicks++;

        // 1. Startup Phase
        if (currentAttackElapsedTicks <= activeAttack.startupTicks)
        {
            // Wind-up frames (hitbox still off)
        }
        // 2. Active Hitbox Phase
        else if (currentAttackElapsedTicks <= activeAttack.startupTicks + activeAttack.activeTicks)
        {
            // Turn ON your melee hitbox here!
        }
        // 3. Recovery Phase
        else if (currentAttackElapsedTicks <= activeAttack.TotalTicks)
        {
            // Turn OFF your melee hitbox here!
        }
        // 4. Finished -> Replaces EndAttackCooldown()
        else
        {
            isAttacking = false;
            canAttack = true;
            Debug.Log($"[Tick {currentTick}] {activeAttack.attackName} Complete");
        }
    }

    private void UpdateAimDirection(Vector2 input)
    {
        int sliceIndex;

        if (input.magnitude < deadzone)
        {
            sliceIndex = 8; // Neutral
        }
        else
        {
            float angle = Mathf.Atan2(input.y, input.x) * Mathf.Rad2Deg;
            if (angle < 0) angle += 360f;
            sliceIndex = Mathf.RoundToInt(angle / 45f) % 8;
        }
        switch (sliceIndex)
        {
            case 0:
                CurrentDirection = AimDirection.Right;
                SnappedVector = Vector2.right;
                break;
            case 1:
                CurrentDirection = AimDirection.UpRight;
                SnappedVector = new Vector2(1f, 1f).normalized;
                break;
            case 2:
                CurrentDirection = AimDirection.Up;
                SnappedVector = Vector2.up;
                break;
            case 3:
                CurrentDirection = AimDirection.UpLeft;
                SnappedVector = new Vector2(-1f, 1f).normalized;
                break;
            case 4:
                CurrentDirection = AimDirection.Left;
                SnappedVector = Vector2.left;
                break;
            case 5:
                CurrentDirection = AimDirection.DownLeft;
                SnappedVector = new Vector2(-1f, -1f).normalized;
                break;
            case 6:
                CurrentDirection = AimDirection.Down;
                SnappedVector = Vector2.down;
                break;
            case 7:
                CurrentDirection = AimDirection.DownRight;
                SnappedVector = new Vector2(1f, -1f).normalized;
                break;
            case 8:
                CurrentDirection = AimDirection.Neutral;
                SnappedVector = new Vector2(Mathf.Sign(transform.localScale.x), 0f);
                break;
        }
    }
    private void RotationFlipController()
    {
        if (velocity.x < -0.1f && facingRight)
        {
            FlipRotation();
        }
        else if (velocity.x > 0.1f && !facingRight)
        {
            FlipRotation();
        }
    }
    private void FlipRotation()
    {
        facingRight = !facingRight;
        Vector3 scale = transform.localScale;
        scale.x *= -1;
        transform.localScale = scale;
    }
    #endregion
    private void OnCollisionEnter2D(Collision2D collision)
    {
        if (collision.gameObject.CompareTag("Player2AttackZone") ||
        collision.gameObject.CompareTag("Projectile"))
        {
            health--;
        }
    }
    private int hitstunTicksRemaining = 0;

    public void ReceiveHit(int damage, Vector2 knockback, int hitstunTicks)
    {
        health = Mathf.Max(0, health - damage);
        hitstunTicksRemaining = hitstunTicks;

        // Cancel any attack we were doing
        isAttacking = false;
        //isHitboxActive = false;
        canAttack = true;

        // Apply knockback directly to our custom tick velocity
        velocity = knockback;
        onGround = false;

        Debug.Log($"[Tick {currentTick}] Took {damage} damage! Health: {health}/{maxHealth}");
    }
}