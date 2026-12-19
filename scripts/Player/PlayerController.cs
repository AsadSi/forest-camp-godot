using Godot;

namespace ForestCamp.Player;

/// <summary>
/// First-person player: walk, sprint (uses stamina), crouch (slow and quiet), mouse look.
/// <see cref="Noise"/> says how loud the player is right now (0 = silent, 1 = sprinting).
/// </summary>
public partial class PlayerController : CharacterBody3D
{
    public const float WalkSpeed = 3.4f;
    public const float SprintSpeed = 6.4f;
    public const float CrouchSpeed = 1.7f;
    public const float StandEye = 1.65f;
    public const float CrouchEye = 1.0f;

    public static float MouseSensitivity = 0.0022f;

    public float Stamina { get; private set; } = 1f;
    public float Noise { get; private set; }
    public bool IsCrouching { get; private set; }
    public bool IsSprinting { get; private set; }
    public Camera3D Camera { get; private set; }

    private const float StaminaDrain = 1f / 6f;   // 6 s of sprinting
    private const float StaminaRegen = 1f / 8f;
    private float _regenDelay;
    private bool _exhausted;
    private float _bob;
    private Node3D _head;
    private CollisionShape3D _shape;

    public override void _Ready()
    {
        Controls.EnsureActions();
        _shape = new CollisionShape3D { Shape = new CapsuleShape3D { Radius = 0.35f, Height = 1.8f } };
        AddChild(_shape);
        _shape.Position = Vector3.Up * 0.9f;

        _head = new Node3D { Name = "Head", Position = Vector3.Up * StandEye };
        AddChild(_head);
        Camera = new Camera3D { Name = "Camera", Current = true, Fov = 72, Near = 0.05f };
        _head.AddChild(Camera);

        FloorSnapLength = 0.4f;
        FloorMaxAngle = Mathf.DegToRad(50);
        Input.MouseMode = Input.MouseModeEnum.Captured;
    }

    public void LookTowards(Vector3 target)
    {
        var d = target - GlobalPosition;
        Rotation = new Vector3(0, Mathf.Atan2(-d.X, -d.Z), 0);
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is InputEventMouseMotion m && Input.MouseMode == Input.MouseModeEnum.Captured)
        {
            RotateY(-m.Relative.X * MouseSensitivity);
            var r = _head.Rotation;
            r.X = Mathf.Clamp(r.X - m.Relative.Y * MouseSensitivity, Mathf.DegToRad(-85), Mathf.DegToRad(85));
            _head.Rotation = r;
        }
        else if (e is InputEventMouseButton { Pressed: true } && Input.MouseMode != Input.MouseModeEnum.Captured)
        {
            Input.MouseMode = Input.MouseModeEnum.Captured;
        }
    }

    public override void _PhysicsProcess(double delta)
    {
        float dt = (float)delta;
        var input = Input.GetVector("move_left", "move_right", "move_forward", "move_back");
        bool moving = input.LengthSquared() > 0.01f;

        IsCrouching = Input.IsActionPressed("crouch");
        IsSprinting = moving && !IsCrouching && !_exhausted && Input.IsActionPressed("sprint");

        // Stamina: sprinting drains it; running out means no sprint until it is a third full again.
        if (IsSprinting)
        {
            Stamina = Mathf.Max(0, Stamina - StaminaDrain * dt);
            _regenDelay = 1f;
            if (Stamina <= 0) _exhausted = true;
        }
        else if ((_regenDelay -= dt) <= 0)
        {
            Stamina = Mathf.Min(1, Stamina + StaminaRegen * dt);
            if (Stamina > 0.33f) _exhausted = false;
        }

        float speed = IsCrouching ? CrouchSpeed : IsSprinting ? SprintSpeed : WalkSpeed;
        var dir = (Transform.Basis * new Vector3(input.X, 0, input.Y)).Normalized();
        var v = Velocity;
        float accel = IsOnFloor() ? 12f : 3f;
        v.X = Mathf.MoveToward(v.X, dir.X * speed, accel * speed * dt);
        v.Z = Mathf.MoveToward(v.Z, dir.Z * speed, accel * speed * dt);
        if (!IsOnFloor()) v.Y -= 9.8f * dt;
        Velocity = v;
        MoveAndSlide();

        Noise = !moving ? 0f : IsCrouching ? 0.15f : IsSprinting ? 1f : 0.45f;

        // Crouch: lower the eyes smoothly; head bob while walking.
        float eye = IsCrouching ? CrouchEye : StandEye;
        float horizontal = new Vector2(Velocity.X, Velocity.Z).Length();
        _bob += horizontal * dt * 2.2f;
        float bobAmount = IsOnFloor() ? Mathf.Min(horizontal / SprintSpeed, 1) * 0.05f : 0;
        var hp = _head.Position;
        hp.Y = Mathf.Lerp(hp.Y, eye, 10 * dt) + Mathf.Sin(_bob * 2) * bobAmount * 0.2f;
        _head.Position = hp;
    }
}
