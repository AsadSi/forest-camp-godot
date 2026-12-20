using System;
using ForestCamp.Audio;
using ForestCamp.Game;
using ForestCamp.Level;
using ForestCamp.Player;
using Godot;

namespace ForestCamp.Creatures;

public enum CreatureState { Patrol, Investigate, Chase, Search }

/// <summary>Settings for the stalker.</summary>
public class CreatureSpec
{
    public string Name = "Antler Hollow";
    public Vector3 Spawn;
    public Vector3[] Route = Array.Empty<Vector3>();
    // Speeds in m/s. The player walks 3.4 and sprints 6.4: a chase is always slower than a sprint.
    public float Patrol = 1.4f, Investigate = 2.2f, Chase = 2.9f;
    public float SpeedPerKey = 0.15f;
    public float SightRange = 25f, SightAngle = 120f, SprintHear = 15f, WalkHear = 5f;
    public float SensesPerKey = 1.5f;
    public float EyeHeight = 2.8f;
    public float LoseSightGrace = 1.5f;
    public bool FreezesWhenLit = true; // can't move while the flashlight is on it
    public bool Jerky = true;          // stop-motion: short bursts with sudden stops
    public float BurstFactor = 1.6f;   // speed during a burst
    public Func<AudioStream> Step = () => SoundSynth.BoneClick(0);
    public Func<AudioStream> Voice;    // looping presence sound
}

/// <summary>
/// The stalker. It walks the navigation mesh (it never teleports):
/// Patrol → hears you → Investigate → sees you → Chase → loses you → Search → Patrol.
/// It cannot move while your flashlight is on it, and every key makes it faster and sharper.
/// </summary>
public partial class Creature : Node3D
{
    public CreatureSpec Spec;
    public Node3D Visual; // the model; jolted for the stop-motion look
    public CreatureState State { get; private set; } = CreatureState.Patrol;
    public float DistanceToPlayer { get; private set; } = float.MaxValue;
    public bool IsFrozen { get; private set; }
    public float Speed { get; private set; }
    public float MaxChaseSpeed => (Spec.Chase + Spec.SpeedPerKey * GameManager.KeysNeeded) * (Spec.Jerky ? Spec.BurstFactor : 1f);
    public string DebugInfo => $"game={GameManager.Instance?.State} speed={Speed:F2} dist={DistanceToPlayer:F1} state={State} frozen={IsFrozen} finished={_agent?.IsNavigationFinished()} next={_agent?.GetNextPathPosition()} pos={GlobalPosition}";

    public event Action<Creature, CreatureState> StateChanged;

    private NavigationAgent3D _agent;
    private PlayerController _player;
    private AnimationPlayer _anim;
    private AudioStreamPlayer3D _voice;
    private Vector3 _lastKnown;
    private float _stateTimer, _lastSeen = -999, _jerkTimer, _time;
    private int _routeIndex;
    private bool _jerkMoving = true;
    private readonly RandomNumberGenerator _rng = new();

    private int Keys => GameManager.Instance?.Keys ?? 0;

    public override void _Ready()
    {
        AddToGroup("creatures");
        _rng.Randomize();
        _agent = new NavigationAgent3D { PathDesiredDistance = 0.8f, TargetDesiredDistance = 1.0f, Radius = 0.4f, Height = 1.9f };
        AddChild(_agent);
        _player = GetTree().GetFirstNodeInGroup("player") as PlayerController;
        var anims = ModelUtil.FindAll<AnimationPlayer>(Visual ?? this);
        if (anims.Count > 0)
        {
            _anim = anims[0];
            foreach (var a in _anim.GetAnimationList())
            {
                if (a == "RESET") continue;
                _anim.GetAnimation(a).LoopMode = Animation.LoopModeEnum.Linear;
                _anim.Play(a);
                break;
            }
        }
        if (Spec.Voice != null)
        {
            // Positional loop: you hear it before you see it, louder as it gets close.
            _voice = new AudioStreamPlayer3D { Name = "Voice", Stream = Spec.Voice(), VolumeDb = -10, UnitSize = 3, MaxDistance = 30, Position = Vector3.Up * 2f };
            AddChild(_voice);
            _voice.Play();
        }
        _routeIndex = _rng.RandiRange(0, Math.Max(0, Spec.Route.Length - 1));
        CallDeferred(MethodName.NextPatrolPoint);
    }

    /// <summary>For tests: put the stalker somewhere in a given state.</summary>
    public void TestReset(Vector3 position, CreatureState state)
    {
        GlobalPosition = position;
        _lastKnown = position;
        _lastSeen = -999;
        SetState(state);
    }

    private void SetState(CreatureState s)
    {
        bool changed = s != State;
        State = s;
        _stateTimer = 0;
        if (changed) StateChanged?.Invoke(this, s);
        switch (s)
        {
            case CreatureState.Patrol: NextPatrolPoint(); break;
            case CreatureState.Investigate:
            case CreatureState.Search: SetTarget(_lastKnown); break;
        }
    }

    public override void _PhysicsProcess(double delta)
    {
        float dt = (float)delta;
        _time += dt;
        if (_player == null) return;
        if (GameManager.Instance.State != GameState.Playing) { Animate(0); return; }

        var playerPos = _player.GlobalPosition;
        DistanceToPlayer = Flat(GlobalPosition).DistanceTo(Flat(playerPos));

        // The beam pins it in place.
        IsFrozen = Spec.FreezesWhenLit && _player.Flashlight.IsIlluminating(GlobalPosition + Vector3.Up * Spec.EyeHeight, _player.Flashlight.Range, PlayerRids());
        if (IsFrozen) { Speed = 0; Animate(0); return; }

        if (DistanceToPlayer <= 1.2f && Mathf.Abs(GlobalPosition.Y - playerPos.Y) < 2f && !_player.IsClimbing)
        {
            GameManager.Instance.Lose(Spec.Name, this);
            return;
        }

        if (SeesPlayer())
        {
            _lastSeen = _time;
            _lastKnown = playerPos;
            if (State != CreatureState.Chase) SetState(CreatureState.Chase);
        }
        else if (State != CreatureState.Chase && HearsPlayer())
        {
            _lastKnown = playerPos;
            if (State != CreatureState.Investigate) SetState(CreatureState.Investigate);
            else SetTarget(_lastKnown);
        }

        float bonus = Spec.SpeedPerKey * Keys;
        float speed = State switch
        {
            CreatureState.Chase => Spec.Chase + bonus,
            CreatureState.Investigate => Spec.Investigate + bonus,
            CreatureState.Search => Spec.Investigate * 0.8f + bonus,
            _ => Spec.Patrol + bonus * 0.5f,
        };

        switch (State)
        {
            case CreatureState.Patrol:
                if (_agent.IsNavigationFinished()) NextPatrolPoint();
                break;
            case CreatureState.Investigate:
                if (_agent.IsNavigationFinished()) SetState(CreatureState.Search);
                break;
            case CreatureState.Chase:
                if (_time - _lastSeen <= Spec.LoseSightGrace)
                {
                    if (_time - _lastSeen < 0.5f) _lastKnown = playerPos;
                    SetTarget(_lastKnown);
                }
                else SetState(CreatureState.Search);
                break;
            case CreatureState.Search:
                _stateTimer += dt;
                if (_stateTimer > 12f) SetState(CreatureState.Patrol);
                else if (_agent.IsNavigationFinished())
                    SetTarget(_lastKnown + new Vector3(_rng.RandfRange(-8, 8), 0, _rng.RandfRange(-8, 8)));
                break;
        }

        // Stop-motion: short bursts with sudden stops, a bone click and a jolt at each start.
        if (Spec.Jerky)
        {
            _jerkTimer -= dt;
            if (_jerkTimer <= 0)
            {
                _jerkMoving = !_jerkMoving;
                _jerkTimer = _jerkMoving ? _rng.RandfRange(0.25f, 0.45f) : _rng.RandfRange(0.12f, 0.3f);
                if (Visual != null) Visual.Rotation = new Vector3(_rng.RandfRange(-0.08f, 0.08f), 0, _rng.RandfRange(-0.08f, 0.08f));
                if (_jerkMoving && Spec.Step != null) Sfx.PlayAt(Spec.Step(), GlobalPosition + Vector3.Up * 2, State == CreatureState.Chase ? 0 : -6, _rng.RandfRange(0.85f, 1.1f), 35);
            }
            speed = _jerkMoving ? speed * Spec.BurstFactor : 0;
        }

        Move(speed, dt);
        if (speed < 0.1f) FaceDirection(playerPos - GlobalPosition, dt, 120);
        Animate(Speed);
    }

    private void Move(float speed, float dt)
    {
        Speed = 0;
        if (speed <= 0 || _agent.IsNavigationFinished()) return;
        var next = _agent.GetNextPathPosition();
        var flat = new Vector3(next.X - GlobalPosition.X, 0, next.Z - GlobalPosition.Z);
        if (flat.Length() < 0.01f) return;
        float stepLen = Mathf.Min(flat.Length(), speed * dt);
        var pos = GlobalPosition + flat.Normalized() * stepLen;
        // Stay on the navigation mesh sideways (search at the path's height: the navmesh can float
        // above the ground on slopes), then stand on the real ground.
        var onNav = NavigationServer3D.MapGetClosestPoint(GetWorld3D().NavigationMap, new Vector3(pos.X, next.Y, pos.Z));
        GlobalPosition = GroundSnap.Snap(this, new Vector3(onNav.X, pos.Y, onNav.Z));
        Speed = stepLen / dt;
        FaceDirection(flat, dt, 300);
    }

    private void Animate(float speed)
    {
        if (_anim != null) _anim.SpeedScale = speed < 0.1f ? 0.15f : Mathf.Clamp(speed / 1.4f, 0.6f, 2.4f);
    }

    private void FaceDirection(Vector3 dir, float dt, float degPerSec)
    {
        dir.Y = 0;
        if (dir.LengthSquared() < 0.0001f) return;
        float want = Mathf.Atan2(dir.X, dir.Z); // the model faces +Z
        float diff = Mathf.Wrap(want - Rotation.Y, -Mathf.Pi, Mathf.Pi);
        float max = Mathf.DegToRad(degPerSec) * dt;
        Rotation = new Vector3(0, Rotation.Y + Mathf.Clamp(diff, -max, max), 0);
    }

    private void NextPatrolPoint()
    {
        if (Spec.Route.Length == 0) return;
        // Mostly walk the route, sometimes cut across to a random point.
        _routeIndex = _rng.Randf() < 0.3f ? _rng.RandiRange(0, Spec.Route.Length - 1) : (_routeIndex + 1) % Spec.Route.Length;
        SetTarget(Spec.Route[_routeIndex]);
    }

    private void SetTarget(Vector3 p)
    {
        // Aim at the ground: a player up the watchtower must not pull it onto an unreachable floor.
        p.Y = Terrain.SampleHeight(p.X, p.Z) + 0.02f;
        _agent.TargetPosition = p;
    }

    private Godot.Collections.Array<Rid> PlayerRids() => new() { _player.GetRid() };

    private bool SeesPlayer()
    {
        float range = Spec.SightRange + Spec.SensesPerKey * 0.5f * Keys;
        var eyes = GlobalPosition + Vector3.Up * Spec.EyeHeight;
        var target = _player.Head.GlobalPosition;
        var to = target - eyes;
        float dist = to.Length();
        if (dist > range) return false;
        if (State != CreatureState.Chase && Mathf.RadToDeg(GlobalTransform.Basis.Z.AngleTo(to)) > Spec.SightAngle * 0.5f) return false;
        // A crouching player in the dark is hard to spot from far away.
        if (_player.IsCrouching && !_player.Flashlight.IsOn && dist > range * 0.5f) return false;
        var hit = GetWorld3D().DirectSpaceState.IntersectRay(PhysicsRayQueryParameters3D.Create(eyes, target));
        return hit.Count == 0 || (Node)hit["collider"] == _player;
    }

    private bool HearsPlayer()
    {
        float bonus = Spec.SensesPerKey * Keys;
        if (_player.IsSprinting && DistanceToPlayer <= Spec.SprintHear + bonus) return true;
        return _player.IsMoving && !_player.IsCrouching && DistanceToPlayer <= Spec.WalkHear + bonus * 0.5f;
    }

    private static Vector2 Flat(Vector3 v) => new(v.X, v.Z);
}
