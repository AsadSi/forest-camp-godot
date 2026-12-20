using System;
using ForestCamp.Audio;
using ForestCamp.Game;
using ForestCamp.Player;
using Godot;

namespace ForestCamp.Creatures;

public enum CreatureState { Dormant, Rising, Patrol, Investigate, Chase, Search, Rooted }

/// <summary>Per-creature settings.</summary>
public class CreatureSpec
{
    public string Name = "Creature";
    public string WakeMessage = "";
    public int WakeAtKeys;
    public Vector3 Spawn;
    public Vector3[] Route = Array.Empty<Vector3>();
    // Speeds in m/s. The player walks 3.4 and sprints 6.4: every chase is slower than a sprint.
    public float Patrol = 1.5f, Investigate = 2.5f, Chase = 3.7f;
    public float SpeedPerKey = 0.1f;
    public float SightRange = 22f, SightAngle = 120f, SprintHear = 14f, WalkHear = 4f, LightNotice = 18f;
    public float EyeHeight = 1.7f;
    public float LoseSightGrace = 1.5f;
    // Twists.
    public bool Ambush;            // The Watcher: stands still, lunges when you walk close
    public float AmbushRange = 9f;
    public bool FreezesWhenLit;    // Antler Hollow
    public bool Jerky;             // Antler Hollow: stop-motion bursts
    public bool Rises;             // The Drowned: climbs out of the lake when it wakes
    public Vector3[] EmergePoints = Array.Empty<Vector3>();
    public Vector3 TerritoryCenter;
    public float TerritoryRadius;  // 0 = anywhere
    public float RiseTime = 3.5f;  // grace while it climbs out
    public Func<AudioStream> Step = () => SoundSynth.Footstep(0);
    public float StepStride = 1.1f;
    /// <summary>Looping sound it makes while awake (null = silent apart from steps).</summary>
    public Func<AudioStream> Voice;
}

/// <summary>
/// A creature walking on the navigation mesh (it never teleports while visible):
/// Patrol → hears something → Investigate → sees you → Chase → loses you → Search → Patrol.
/// </summary>
public partial class Creature : Node3D
{
    public CreatureSpec Spec;
    public Node3D Visual;          // the model; moved for rising and stop-motion jerks
    public CreatureState State { get; private set; } = CreatureState.Dormant;
    public float DistanceToPlayer { get; private set; } = float.MaxValue;
    public bool IsAwake => State is not (CreatureState.Dormant);
    public bool IsFrozen { get; private set; }
    public float Speed { get; private set; }
    public string DebugInfo => $"game={GameManager.Instance?.State} paused={GetTree().Paused} speed={Speed:F2} dist={DistanceToPlayer:F1} state={State} frozen={IsFrozen} finished={_agent?.IsNavigationFinished()} target={_agent?.TargetPosition} next={_agent?.GetNextPathPosition()} pos={GlobalPosition} proc={IsPhysicsProcessing()} visible={Visible}";
    public float MaxChaseSpeed => (Spec.Chase + Spec.SpeedPerKey * GameManager.KeysNeeded) * (Spec.Jerky ? 1.6f : 1f);

    public event Action<Creature, CreatureState> StateChanged;

    private NavigationAgent3D _agent;
    private PlayerController _player;
    private AnimationPlayer _anim;
    private Vector3 _lastKnown;
    private float _stateTimer, _lastSeen = -999, _riseTimer, _jerkTimer, _stepDistance, _time;
    private int _routeIndex;
    private bool _jerkMoving = true;
    private readonly RandomNumberGenerator _rng = new();

    private int Keys => GameManager.Instance?.Keys ?? 0;

    public override void _Ready()
    {
        AddToGroup("creatures");
        _rng.Randomize();
        _agent = new NavigationAgent3D
        {
            PathDesiredDistance = 0.8f,
            TargetDesiredDistance = 1.0f,
            Radius = 0.4f,
            Height = 1.9f,
            AvoidanceEnabled = false,
        };
        AddChild(_agent);
        _player = GetTree().GetFirstNodeInGroup("player") as PlayerController;
        if (Visual != null)
        {
            _anim = ModelUtilFind(Visual);
            if (_anim != null)
            {
                string best = null;
                int bestTracks = 0;
                var animRoot = _anim.GetNodeOrNull(_anim.RootNode);
                foreach (var a in _anim.GetAnimationList())
                {
                    if (a == "RESET") continue;
                    // Count only tracks whose target still exists (multi-character files are trimmed).
                    var anim = _anim.GetAnimation(a);
                    int live = 0;
                    for (int t = 0; t < anim.GetTrackCount(); t++)
                    {
                        var path = anim.TrackGetPath(t);
                        if (animRoot?.GetNodeOrNull(new NodePath(path.GetConcatenatedNames())) != null) live++;
                    }
                    if (live > bestTracks) { bestTracks = live; best = a; }
                }
                if (best != null)
                {
                    _anim.GetAnimation(best).LoopMode = Animation.LoopModeEnum.Linear;
                    _anim.Play(best);
                }
            }
        }
        _routeIndex = _rng.RandiRange(0, Math.Max(0, Spec.Route.Length - 1));
        GameManager.Instance.KeyCollected += OnKey;
        if (Spec.WakeAtKeys > 0) SetCreatureVisible(false);
        else CallDeferred(MethodName.Wake, false);
    }

    public override void _ExitTree()
    {
        if (GameManager.Instance != null) GameManager.Instance.KeyCollected -= OnKey;
    }

    private static AnimationPlayer ModelUtilFind(Node n) => Level.ModelUtil.FindAll<AnimationPlayer>(n) is { Count: > 0 } l ? l[0] : null;

    private void OnKey(int keys)
    {
        if (State == CreatureState.Dormant && keys >= Spec.WakeAtKeys) Wake(true);
    }

    private void Wake(bool announce)
    {
        if (Spec.Rises) MoveToEmergePoint();
        SetCreatureVisible(true);
        if (announce)
        {
            if (!string.IsNullOrEmpty(Spec.WakeMessage)) GameManager.Instance.Say(null, Spec.WakeMessage);
            Sfx.PlayAt(SoundSynth.Howl, GlobalPosition + Vector3.Up * 2, 6, 1, 120);
            if (Spec.Rises) Sfx.PlayAt(SoundSynth.WetStep, GlobalPosition, 4, 0.7f, 60);
        }
        if (Spec.Rises) { _riseTimer = 0; SetState(CreatureState.Rising); }
        else SetState(Spec.Ambush ? CreatureState.Rooted : CreatureState.Patrol);
    }

    /// <summary>The Drowned climbs out at the shore point furthest (by path) from the player, out of sight.</summary>
    private void MoveToEmergePoint()
    {
        if (Spec.EmergePoints.Length == 0 || _player == null) return;
        var map = GetWorld3D().NavigationMap;
        var playerPos = NavigationServer3D.MapGetClosestPoint(map, _player.GlobalPosition);
        Vector3 best = Spec.EmergePoints[0];
        float bestLen = -1;
        foreach (var p in Spec.EmergePoints)
        {
            var from = NavigationServer3D.MapGetClosestPoint(map, p);
            var path = NavigationServer3D.MapGetPath(map, from, playerPos, true);
            float len = 0;
            for (int i = 1; i < path.Length; i++) len += path[i - 1].DistanceTo(path[i]);
            if (path.Length == 0) len = from.DistanceTo(playerPos);
            if (len > bestLen) { bestLen = len; best = from; }
        }
        GlobalPosition = best; // still hidden under the water at this point
        var away = GlobalPosition - Spec.TerritoryCenter;
        Rotation = new Vector3(0, Mathf.Atan2(away.X, away.Z), 0);
        if (Visual != null) Visual.Position = new Vector3(0, -2.2f, 0);
    }

    /// <summary>For tests: put the creature somewhere in a given state.</summary>
    public void TestReset(Vector3 position, CreatureState state)
    {
        GlobalPosition = position;
        _lastKnown = position;
        _lastSeen = -999;
        SetCreatureVisible(true);
        SetState(state);
    }

    private AudioStreamPlayer3D _voice;

    private void SetCreatureVisible(bool v)
    {
        Visible = v;
        if (v && _voice == null && Spec.Voice != null)
        {
            // Positional loop: you hear it before you see it, louder as it gets close.
            _voice = new AudioStreamPlayer3D { Name = "Voice", Stream = Spec.Voice(), VolumeDb = -8, UnitSize = 3, MaxDistance = 30, Position = Vector3.Up * 1.5f };
            AddChild(_voice);
            _voice.Play();
        }
        if (_voice != null) _voice.StreamPaused = !v;
    }

    private void SetState(CreatureState s)
    {
        bool changed = s != State;
        State = s;
        _stateTimer = 0;
        if (changed)
        {
            StateChanged?.Invoke(this, s);
            if (s == CreatureState.Chase) Sfx.Play(SoundSynth.ChaseStinger, -8);
        }
        switch (s)
        {
            case CreatureState.Patrol: NextPatrolPoint(); break;
            case CreatureState.Investigate:
            case CreatureState.Search: SetTarget(ClampToTerritory(_lastKnown)); break;
            case CreatureState.Rooted: SetTarget(GlobalPosition); break;
        }
    }

    public override void _PhysicsProcess(double delta)
    {
        float dt = (float)delta;
        _time += dt;
        if (State == CreatureState.Dormant || _player == null) return;
        if (GameManager.Instance.State != GameState.Playing) { Animate(0, dt); return; }

        var playerPos = _player.GlobalPosition;
        DistanceToPlayer = Flat(GlobalPosition).DistanceTo(Flat(playerPos));

        if (State == CreatureState.Rising)
        {
            // Climbing out of the water: can't sense or chase yet.
            _riseTimer += dt;
            float t = Mathf.Clamp(_riseTimer / Spec.RiseTime, 0, 1);
            if (Visual != null) Visual.Position = new Vector3(0, Mathf.Lerp(-2.2f, 0, Mathf.SmoothStep(0, 1, t)), 0);
            FacePoint(playerPos, dt, 90);
            if (t >= 1) SetState(CreatureState.Patrol);
            Animate(0.6f, dt);
            return;
        }

        bool sees = SeesPlayer();

        // Antler Hollow: the beam pins it in place.
        IsFrozen = Spec.FreezesWhenLit && _player.Flashlight.IsIlluminating(GlobalPosition + Vector3.Up * Spec.EyeHeight, _player.Flashlight.Range, PlayerRids());
        if (IsFrozen) { Speed = 0; Animate(0, dt); return; }

        if (DistanceToPlayer <= 1.2f && Mathf.Abs(GlobalPosition.Y - playerPos.Y) < 2f && !_player.IsClimbing)
        {
            GameManager.Instance.Lose(Spec.Name, this);
            return;
        }

        bool inTerritory = Spec.TerritoryRadius <= 0 || Flat(playerPos).DistanceTo(Flat(Spec.TerritoryCenter)) <= Spec.TerritoryRadius;
        if (State == CreatureState.Rooted) TickRooted(dt, sees);
        else if (sees && inTerritory)
        {
            _lastSeen = _time;
            _lastKnown = playerPos;
            if (State != CreatureState.Chase) SetState(CreatureState.Chase);
        }
        else if (State != CreatureState.Chase && inTerritory && HearsPlayer())
        {
            _lastKnown = playerPos;
            if (State != CreatureState.Investigate) SetState(CreatureState.Investigate);
            else SetTarget(ClampToTerritory(_lastKnown));
        }

        float bonus = Spec.SpeedPerKey * Keys;
        float speed = State switch
        {
            CreatureState.Chase => Spec.Chase + bonus,
            CreatureState.Investigate => Spec.Investigate + bonus,
            CreatureState.Search => Spec.Investigate * 0.8f + bonus,
            CreatureState.Rooted => 0,
            _ => Spec.Patrol + bonus * 0.5f,
        };

        switch (State)
        {
            case CreatureState.Patrol:
                if (_agent.IsNavigationFinished()) { if (Spec.Ambush) SetState(CreatureState.Rooted); else NextPatrolPoint(); }
                break;
            case CreatureState.Investigate:
                if (_agent.IsNavigationFinished()) SetState(CreatureState.Search);
                break;
            case CreatureState.Chase:
                if (inTerritory && _time - _lastSeen <= Spec.LoseSightGrace)
                {
                    if (_time - _lastSeen < 0.5f) _lastKnown = playerPos;
                    SetTarget(ClampToTerritory(_lastKnown));
                }
                else SetState(CreatureState.Search);
                break;
            case CreatureState.Search:
                _stateTimer += dt;
                if (_stateTimer > 12f) SetState(Spec.Ambush ? CreatureState.Patrol : CreatureState.Patrol);
                else if (_agent.IsNavigationFinished())
                {
                    var r = _lastKnown + new Vector3(_rng.RandfRange(-8, 8), 0, _rng.RandfRange(-8, 8));
                    SetTarget(ClampToTerritory(r));
                }
                break;
        }

        // Stop-motion: move in short bursts with sudden stops.
        if (Spec.Jerky)
        {
            _jerkTimer -= dt;
            if (_jerkTimer <= 0)
            {
                _jerkMoving = !_jerkMoving;
                _jerkTimer = _jerkMoving ? _rng.RandfRange(0.25f, 0.45f) : _rng.RandfRange(0.12f, 0.3f);
                if (Visual != null) Visual.Rotation = new Vector3(_rng.RandfRange(-0.08f, 0.08f), 0, _rng.RandfRange(-0.08f, 0.08f));
                if (_jerkMoving && speed > 0) Sfx.PlayAt(SoundSynth.BoneClick(_rng.RandiRange(0, 2)), GlobalPosition + Vector3.Up * 2, -4);
            }
            speed = _jerkMoving ? speed * 1.6f : 0;
        }

        Move(speed, dt);
        if (State == CreatureState.Rooted || speed < 0.1f) FacePoint(playerPos, dt, Spec.Ambush ? 40 : 120);
        Animate(Speed, dt);
    }

    private void Move(float speed, float dt)
    {
        Speed = 0;
        if (speed <= 0 || _agent.IsNavigationFinished()) return;
        var next = _agent.GetNextPathPosition();
        var to = next - GlobalPosition;
        var flat = new Vector3(to.X, 0, to.Z);
        if (flat.Length() < 0.01f) return;
        float stepLen = Mathf.Min(flat.Length(), speed * dt);
        var pos = GlobalPosition + flat.Normalized() * stepLen;
        // Stay glued to the navigation mesh surface.
        // Stay on the navigation mesh sideways (search at the path's height: the navmesh can float
        // above the ground on slopes), then stand on the real ground.
        var onNav = NavigationServer3D.MapGetClosestPoint(GetWorld3D().NavigationMap, new Vector3(pos.X, next.Y, pos.Z));
        GlobalPosition = Level.GroundSnap.Snap(this, new Vector3(onNav.X, pos.Y, onNav.Z));
        Speed = stepLen / dt;
        FaceDirection(flat, dt, 300);

        _stepDistance += stepLen;
        if (_stepDistance > Spec.StepStride && Spec.Step != null && !Spec.Jerky)
        {
            _stepDistance = 0;
            Sfx.PlayAt(Spec.Step(), GlobalPosition, State == CreatureState.Chase ? 0 : -6, _rng.RandfRange(0.85f, 1.05f), 30);
        }
    }

    private void Animate(float speed, float dt)
    {
        if (_anim == null) return;
        _anim.SpeedScale = speed < 0.1f ? 0.15f : Mathf.Clamp(speed / 1.4f, 0.6f, 2.4f);
    }

    private void FacePoint(Vector3 p, float dt, float degPerSec) => FaceDirection(p - GlobalPosition, dt, degPerSec);

    private void FaceDirection(Vector3 dir, float dt, float degPerSec)
    {
        dir.Y = 0;
        if (dir.LengthSquared() < 0.0001f) return;
        float want = Mathf.Atan2(dir.X, dir.Z); // model faces +Z
        float cur = Rotation.Y;
        float diff = Mathf.Wrap(want - cur, -Mathf.Pi, Mathf.Pi);
        float max = Mathf.DegToRad(degPerSec) * dt;
        Rotation = new Vector3(0, cur + Mathf.Clamp(diff, -max, max), 0);
    }

    private void TickRooted(float dt, bool sees)
    {
        _stateTimer += dt;
        // She feels footsteps: walking past is enough, crouching lets you sneak by.
        float trigger = Spec.AmbushRange + 0.5f * Keys;
        bool close = DistanceToPlayer <= trigger;
        bool felt = close && _player.IsMoving && !_player.IsCrouching;
        bool heardRun = _player.IsSprinting && DistanceToPlayer <= trigger * 1.5f;
        if (felt || heardRun)
        {
            _lastSeen = _time;
            _lastKnown = _player.GlobalPosition;
            SetState(CreatureState.Chase);
        }
        else if (_stateTimer > 40f) SetState(CreatureState.Patrol); // drift to another spot
    }

    private void NextPatrolPoint()
    {
        if (Spec.Route.Length == 0) return;
        _routeIndex = _rng.Randf() < 0.3f ? _rng.RandiRange(0, Spec.Route.Length - 1) : (_routeIndex + 1) % Spec.Route.Length;
        SetTarget(Spec.Route[_routeIndex]);
    }

    /// <summary>Keep targets on the ground even when the player is swimming or on the tower.</summary>
    private void SetTarget(Vector3 p)
    {
        p.Y = Level.Terrain.SampleHeight(p.X, p.Z) + 0.02f;
        _agent.TargetPosition = p;
    }

    private Vector3 ClampToTerritory(Vector3 p)
    {
        if (Spec.TerritoryRadius <= 0) return p;
        var c = Spec.TerritoryCenter;
        var off = Flat(p) - Flat(c);
        if (off.Length() <= Spec.TerritoryRadius) return p;
        var clamped = Flat(c) + off.Normalized() * Spec.TerritoryRadius;
        return new Vector3(clamped.X, p.Y, clamped.Y);
    }

    private Godot.Collections.Array<Rid> PlayerRids() => new() { _player.GetRid() };

    private bool SeesPlayer()
    {
        float range = Spec.SightRange + 0.75f * Keys;
        var eyes = GlobalPosition + Vector3.Up * Spec.EyeHeight;
        var target = _player.Head.GlobalPosition;
        var to = target - eyes;
        float dist = to.Length();
        if (dist > range) return false;
        var forward = GlobalTransform.Basis.Z;
        if (State != CreatureState.Chase && Mathf.RadToDeg(forward.AngleTo(to)) > Spec.SightAngle * 0.5f) return false;
        // A crouching player in the dark is hard to spot from far away.
        if (_player.IsCrouching && !_player.Flashlight.IsOn && dist > range * 0.5f) return false;
        var q = PhysicsRayQueryParameters3D.Create(eyes, target);
        var hit = GetWorld3D().DirectSpaceState.IntersectRay(q);
        return hit.Count == 0 || (Node)hit["collider"] == _player;
    }

    private bool HearsPlayer()
    {
        float bonus = 1.5f * Keys;
        if (_player.IsSprinting && DistanceToPlayer <= Spec.SprintHear + bonus) return true;
        if (_player.IsMoving && !_player.IsCrouching && DistanceToPlayer <= Spec.WalkHear + bonus * 0.5f) return true;
        // Shining the light on it gets its attention (Antler Hollow freezes instead).
        return !Spec.FreezesWhenLit && _player.Flashlight.IsIlluminating(GlobalPosition + Vector3.Up * Spec.EyeHeight, Spec.LightNotice + bonus, PlayerRids());
    }

    private static Vector2 Flat(Vector3 v) => new(v.X, v.Z);
}
