using ForestCamp.Audio;
using ForestCamp.Game;
using ForestCamp.Level;
using Godot;

namespace ForestCamp.Player;

/// <summary>
/// First-person player: walk, sprint (uses stamina), crouch (slow and quiet), mouse look,
/// flashlight, swimming in the lake and climbing the watchtower ladder.
/// <see cref="Noise"/> says how loud the player is right now (0 = silent, 1 = sprinting).
/// </summary>
public partial class PlayerController : CharacterBody3D
{
    public const float WalkSpeed = 3.4f;
    public const float SprintSpeed = 6.4f;
    public const float CrouchSpeed = 1.7f;
    public const float SwimSpeed = 2.2f;
    public const float StandEye = 1.65f;
    public const float CrouchEye = 1.0f;
    private const float MaxStepHeight = 0.55f;

    public static float MouseSensitivity = 0.0022f;

    public float Stamina { get; private set; } = 1f;
    public float Noise { get; private set; }
    public bool IsCrouching { get; private set; }
    public bool IsSprinting { get; private set; }
    public bool IsMoving { get; private set; }
    public bool IsSwimming { get; private set; }
    public bool IsClimbing => _climbingLadder != null;
    public Camera3D Camera { get; private set; }
    public Flashlight Flashlight { get; private set; }
    public Node3D Head => _head;
    /// <summary>Set by the level when the player is near the bottom or top of a ladder.</summary>
    public Ladder NearLadder;

    private const float StaminaDrain = 1f / 6f;   // 6 s of sprinting
    private const float StaminaRegen = 1f / 8f;
    private float _regenDelay, _bob, _stepDistance, _breathTimer, _deathTime;
    private bool _exhausted;
    private Node3D _head;
    private Ladder _climbingLadder;
    private uint _collisionMaskBeforeClimb;
    private Vector3 _deathLookFrom;

    public override void _Ready()
    {
        Controls.EnsureActions();
        AddToGroup("player");
        var shape = new CollisionShape3D { Shape = new CapsuleShape3D { Radius = 0.35f, Height = 1.8f } };
        AddChild(shape);
        shape.Position = Vector3.Up * 0.9f;

        _head = new Node3D { Name = "Head", Position = Vector3.Up * StandEye };
        AddChild(_head);
        Camera = new Camera3D { Name = "Camera", Current = true, Fov = 72, Near = 0.05f, Far = 300 };
        _head.AddChild(Camera);
        Flashlight = new Flashlight { Name = "Flashlight" };
        Camera.AddChild(Flashlight);

        FloorSnapLength = 0.4f;
        FloorMaxAngle = Mathf.DegToRad(50);
        if (GameManager.Instance != null) GameManager.Instance.StateChanged += OnGameState;
    }

    public override void _ExitTree()
    {
        if (GameManager.Instance != null) GameManager.Instance.StateChanged -= OnGameState;
    }

    private void OnGameState(GameState s)
    {
        if (s == GameState.Lost)
        {
            _deathTime = 0;
            _deathLookFrom = -Camera.GlobalTransform.Basis.Z;
            Sfx.Play(SoundSynth.Death, -2);
        }
        else if (s == GameState.Won) Sfx.Play(SoundSynth.Escape, -4);
    }

    public void LookTowards(Vector3 target)
    {
        var d = target - GlobalPosition;
        Rotation = new Vector3(0, Mathf.Atan2(-d.X, -d.Z), 0);
    }

    /// <summary>The closest door within reach in front of the player, or null.</summary>
    public Door NearestDoor()
    {
        Door best = null;
        float bestD = 2.4f;
        foreach (var n in GetTree().GetNodesInGroup("doors"))
        {
            if (n is not Door d) continue;
            var mid = d.DoorCenter;
            float dist = Camera.GlobalPosition.DistanceTo(mid);
            if (dist < bestD) { bestD = dist; best = d; }
        }
        return best;
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e.IsActionPressed("interact") && Playing && NearestDoor() is { } door) { door.Toggle(); return; }
        if (e is InputEventMouseMotion m && Input.MouseMode == Input.MouseModeEnum.Captured && Playing)
        {
            RotateY(-m.Relative.X * MouseSensitivity);
            var r = _head.Rotation;
            r.X = Mathf.Clamp(r.X - m.Relative.Y * MouseSensitivity, Mathf.DegToRad(-85), Mathf.DegToRad(85));
            _head.Rotation = r;
        }
    }

    private static bool Playing => GameManager.Instance == null || GameManager.Instance.State == GameState.Playing;

    public override void _Process(double delta)
    {
        var gm = GameManager.Instance;
        if (gm?.State == GameState.Lost && gm.Killer != null) DeathCamera((float)delta, gm.Killer);
    }

    /// <summary>Snap round to face the creature, with a shake and a fall to the ground.</summary>
    private void DeathCamera(float dt, Node3D killer)
    {
        _deathTime += dt;
        var target = killer.GlobalPosition + Vector3.Up * 1.5f;
        var want = (target - Camera.GlobalPosition).Normalized();
        _deathLookFrom = _deathLookFrom.Lerp(want, Mathf.Min(1, dt * 14)).Normalized();
        float shake = Mathf.Max(0, 0.6f - _deathTime) * 0.08f;
        var jitter = new Vector3(GD.Randf() - 0.5f, GD.Randf() - 0.5f, 0) * shake;
        Camera.LookAt(Camera.GlobalPosition + _deathLookFrom + jitter, Vector3.Up);
        float fall = Mathf.Clamp((_deathTime - 0.8f) * 1.5f, 0, 1);
        _head.Position = new Vector3(0, Mathf.Lerp(StandEye, 0.4f, fall), 0);
        Camera.Fov = Mathf.Lerp(Camera.Fov, 55, dt * 4);
    }

    public override void _PhysicsProcess(double delta)
    {
        float dt = (float)delta;
        if (!Playing) { Velocity = Vector3.Zero; return; }

        var input = Input.GetVector("move_left", "move_right", "move_forward", "move_back");
        IsMoving = input.LengthSquared() > 0.01f;
        if (_climbingLadder != null) { Climb(dt, input); return; }

        // W/S directly control climbing; there is no timed path or automatic traversal.
        if (NearLadder != null)
        {
            if (NearLadder.AtBottom(GlobalPosition) && input.Y < -0.5f && NearLadder.FacedBy(-GlobalTransform.Basis.Z)) { StartClimb(NearLadder); return; }
            if (NearLadder.AtTop(GlobalPosition) && input.Y > 0.5f) { StartClimb(NearLadder); return; }
        }

        float ground = Terrain.SampleHeight(GlobalPosition.X, GlobalPosition.Z);
        IsSwimming = InLake() && ground < Layout.WaterLevel - 1.3f && GlobalPosition.Y < Layout.WaterLevel - 0.9f;
        IsCrouching = Input.IsActionPressed("crouch") && !IsSwimming;
        IsSprinting = IsMoving && !IsCrouching && !IsSwimming && !_exhausted && Input.IsActionPressed("sprint");

        UpdateStamina(dt);

        float speed = IsSwimming ? SwimSpeed : IsCrouching ? CrouchSpeed : IsSprinting ? SprintSpeed : WalkSpeed;
        var dir = (Transform.Basis * new Vector3(input.X, 0, input.Y)).Normalized();
        var v = Velocity;
        float accel = IsOnFloor() || IsSwimming ? 12f : 3f;
        v.X = Mathf.MoveToward(v.X, dir.X * speed, accel * speed * dt);
        v.Z = Mathf.MoveToward(v.Z, dir.Z * speed, accel * speed * dt);
        if (IsSwimming)
        {
            // Float with the eyes just above the water; swimming into the bank walks you out.
            float floatY = Layout.WaterLevel - StandEye + 0.35f;
            v.Y = (floatY - GlobalPosition.Y) * 3f;
        }
        else if (!IsOnFloor()) v.Y -= 9.8f * dt;
        Velocity = v;
        TryStepUp(new Vector3(v.X, 0, v.Z) * dt);
        MoveAndSlide();

        Noise = !IsMoving ? 0f : IsSwimming ? 0.3f : IsCrouching ? 0.15f : IsSprinting ? 1f : 0.45f;
        Footsteps(dt);
        UpdateHead(dt);
    }

    private static bool InLake(Vector3 p) =>
        new Vector2(p.X, p.Z).DistanceTo(Layout.LakeCenter) < Layout.LakeRadius + 6;

    private bool InLake() => InLake(GlobalPosition);

    /// <summary>Lift over low porch and cabin thresholds without stepping onto walls or trees.</summary>
    private void TryStepUp(Vector3 horizontal)
    {
        if (!IsOnFloor() || IsSwimming || horizontal.LengthSquared() < 0.000001f || !TestMove(GlobalTransform, horizontal)) return;
        var raised = GlobalTransform;
        raised.Origin += Vector3.Up * MaxStepHeight;
        if (TestMove(raised, horizontal)) return;

        var from = GlobalPosition + horizontal.Normalized() * 0.45f + Vector3.Up * (MaxStepHeight + 0.05f);
        var query = PhysicsRayQueryParameters3D.Create(from, from + Vector3.Down * (MaxStepHeight + 0.1f));
        query.Exclude = new Godot.Collections.Array<Rid> { GetRid() };
        var hit = GetWorld3D().DirectSpaceState.IntersectRay(query);
        if (hit.Count == 0) return;
        float rise = ((Vector3)hit["position"]).Y - GlobalPosition.Y;
        var normal = (Vector3)hit["normal"];
        if (rise >= -0.05f && rise <= MaxStepHeight && normal.AngleTo(Vector3.Up) <= FloorMaxAngle)
            GlobalPosition = new Vector3(GlobalPosition.X, ((Vector3)hit["position"]).Y + 0.02f, GlobalPosition.Z);
    }

    private void UpdateStamina(float dt)
    {
        // Sprinting drains it; running out means no sprint until it is a third full again.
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
    }

    private void UpdateHead(float dt)
    {
        float eye = IsCrouching ? CrouchEye : StandEye;
        float horizontal = new Vector2(Velocity.X, Velocity.Z).Length();
        _bob += horizontal * dt * 2.2f;
        float bobAmount = IsOnFloor() ? Mathf.Min(horizontal / SprintSpeed, 1) * 0.05f : 0;
        var hp = _head.Position;
        hp.Y = Mathf.Lerp(hp.Y, eye, 10 * dt) + Mathf.Sin(_bob * 2) * bobAmount * 0.2f;
        _head.Position = hp;
    }

    private void Footsteps(float dt)
    {
        float horizontal = new Vector2(Velocity.X, Velocity.Z).Length();
        if ((IsOnFloor() || IsSwimming) && horizontal > 0.3f)
        {
            _stepDistance += horizontal * dt;
            float stride = IsSwimming ? 1.6f : IsSprinting ? 2.1f : 1.5f;
            if (_stepDistance > stride)
            {
                _stepDistance = 0;
                float pitch = (float)GD.RandRange(0.9, 1.1);
                if (IsSwimming || GlobalPosition.Y < Layout.WaterLevel + 0.1f && InLake())
                    Sfx.Play(SoundSynth.WetStep, IsSwimming ? -8 : -12, IsSwimming ? 0.6f : 1.1f);
                else
                    Sfx.Play(SoundSynth.Footstep(GD.RandRange(0, 3)), IsCrouching ? -22 : IsSprinting ? -8 : -14, pitch);
            }
        }

        // Ragged breathing when out of breath.
        if (Stamina < 0.4f && (_breathTimer -= dt) <= 0)
        {
            _breathTimer = 1.2f;
            Sfx.Play(SoundSynth.Breath, Mathf.Lerp(-6, -18, Stamina / 0.4f), (float)GD.RandRange(0.95, 1.1));
        }
    }

    private void StartClimb(Ladder ladder)
    {
        _climbingLadder = ladder;
        _collisionMaskBeforeClimb = CollisionMask;
        // Only the ladder ignores world collision; normal walking is restored on step-off.
        CollisionMask = 0;
        Velocity = Vector3.Zero;
        IsSwimming = IsCrouching = IsSprinting = false;
    }

    /// <summary>Direct ladder movement: W rises, S descends, and releasing both stops immediately.</summary>
    private void Climb(float dt, Vector2 input)
    {
        const float climbSpeed = 2.4f;
        var ladder = _climbingLadder;
        float beforeY = GlobalPosition.Y;
        bool atTop = beforeY >= ladder.Head.Y - 0.03f;
        bool stepOff = atTop && input.Y < -0.5f;

        var target = stepOff ? ladder.TopExit : ladder.Head;
        var offset = new Vector2(target.X - GlobalPosition.X, target.Z - GlobalPosition.Z);
        Vector2 horizontal = offset.LengthSquared() > 0.0001f
            ? offset.Normalized() * Mathf.Min(2f, offset.Length() * 8f)
            : Vector2.Zero;
        float vertical = stepOff ? 0f : -input.Y * climbSpeed;
        Velocity = new Vector3(horizontal.X, vertical, horizontal.Y);
        MoveAndSlide();

        var p = GlobalPosition;
        p.Y = Mathf.Clamp(p.Y, ladder.Bottom.Y, ladder.Head.Y);
        GlobalPosition = p;
        Noise = 0.3f;
        IsMoving = input.LengthSquared() > 0.01f;
        if ((_stepDistance += Mathf.Abs(p.Y - beforeY)) > 0.45f)
        {
            _stepDistance = 0;
            Sfx.Play(SoundSynth.Footstep(GD.RandRange(0, 3)), -16, 1.4f);
        }

        float exitDistance = new Vector2(p.X - ladder.TopExit.X, p.Z - ladder.TopExit.Z).Length();
        if (stepOff && exitDistance < 0.16f) StopClimb();
        else if (p.Y <= ladder.Bottom.Y + 0.02f && input.Y > 0.5f) StopClimb();
        UpdateHead(dt);
    }

    private void StopClimb()
    {
        CollisionMask = _collisionMaskBeforeClimb;
        _climbingLadder = null;
        Velocity = Vector3.Zero;
    }
}
