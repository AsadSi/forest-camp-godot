using System.Collections.Generic;
using System.Linq;
using ForestCamp.Creatures;
using ForestCamp.Game;
using ForestCamp.Level;
using ForestCamp.Player;
using Godot;

namespace ForestCamp.Tools;

/// <summary>
/// A bot that plays the real game for testing: walks to every key along navigation paths, climbs
/// the watchtower, walks the pier, sprints when chased, and leaves through the gate.
/// Run: godot-mono --path . -- --autoplay [--autoplay-speed=2]
/// Writes screenshots and a log to screenshots/autoplay/, then quits.
/// </summary>
public partial class AutoPlay : Node
{
    private enum Kind { Nav, Direct, Climb, Descend }
    private record Step(string Name, Kind Kind, System.Func<Vector3> Target, float Reach = 1.0f);

    private LevelBuilder _level;
    private PlayerController _player;
    private GameManager _gm;
    private readonly List<Step> _steps = new();
    private int _stepIndex;
    private Vector3[] _path = System.Array.Empty<Vector3>();
    private int _pathIndex;
    private int _stuckCount;
    private bool _holding;
    private float _repathTimer, _stuckTimer, _sidestep, _time, _logTimer;
    private Vector3 _stuckFrom;
    private string _dir;
    private int _shot;
    private bool _done;
    private float _closest = float.MaxValue;
    private string _closestBy = "";
    private readonly HashSet<string> _chasedBy = new();
    private readonly List<string> _log = new();

    public override void _Ready()
    {
        if (System.Array.IndexOf(OS.GetCmdlineUserArgs(), "--autoplay") < 0) { QueueFree(); return; }
        ProcessMode = ProcessModeEnum.Always;
        GameManager.SkipTitle = true;
        foreach (var a in OS.GetCmdlineUserArgs())
            if (a.StartsWith("--autoplay-speed=")) Engine.TimeScale = a["--autoplay-speed=".Length..].ToFloat();
        _dir = ProjectSettings.GlobalizePath("res://screenshots/autoplay");
        DirAccess.MakeDirRecursiveAbsolute(_dir);
        CallDeferred(MethodName.Setup);
    }

    private void Setup()
    {
        _level = GetTree().CurrentScene as LevelBuilder;
        _player = _level?.Player;
        _gm = GameManager.Instance;
        if (_player == null || _gm == null) { Log("no level/player"); Finish(); return; }

        // Remember key positions now: a collected key is removed from the scene.
        var keys = GetTree().GetNodesInGroup("keys").OfType<Pickup>().ToDictionary(k => k.Landmark, k => k.GlobalPosition);
        Vector3 Key(string landmark) => keys.TryGetValue(landmark, out var v) ? v : Vector3.Zero;
        var ladder = _level.TowerLadder;
        float shoreX = _level.PierShoreX;
        float pierZ = Layout.LakeCenter.Y;

        _steps.Add(new Step("cabin key", Kind.Nav, () => Key("Cabin")));
        _steps.Add(new Step("bus key", Kind.Nav, () => Key("Bus")));
        _steps.Add(new Step("ladder bottom", Kind.Nav, () => ladder.Bottom, 0.6f));
        _steps.Add(new Step("climb up", Kind.Climb, () => ladder.TopExit));
        _steps.Add(new Step("tower key", Kind.Direct, () => Key("Watchtower"), 0.6f));
        _steps.Add(new Step("hatch", Kind.Direct, () => ladder.Hatch, 0.5f));
        _steps.Add(new Step("climb down", Kind.Descend, () => ladder.Bottom));
        _steps.Add(new Step("pier start", Kind.Nav, () => Terrain.OnGround(shoreX + 3f, pierZ), 1.2f));
        _steps.Add(new Step("pier key", Kind.Direct, () => Key("Pier"), 0.6f));
        _steps.Add(new Step("back to shore", Kind.Direct, () => Terrain.OnGround(shoreX + 4f, pierZ), 1.2f));
        _steps.Add(new Step("gate", Kind.Nav, () => _level.Gate.ToGlobal(new Vector3(0, 0, 4)), 1.5f));
        _steps.Add(new Step("escape", Kind.Direct, () => _level.Gate.ToGlobal(new Vector3(0, 0, -5)), 1.0f));

        _player.Flashlight.SetOn(true);
        _gm.StateChanged += OnState;
        foreach (var c in _level.Creatures)
            c.StateChanged += (cr, s) =>
            {
                if (s == CreatureState.Chase) { Log($"CHASE starts: {cr.Spec.Name} at {cr.DistanceToPlayer:F1} m"); if (_chasedBy.Add(cr.Spec.Name)) Shot("chase-" + cr.Name); }
            };
        _gm.KeyCollected += k => { Log($"KEY {k}/4"); Shot($"key{k}"); };
        _gm.Message += (who, text) => Log($"SAY {(who == null ? "" : who + ": ")}{text}");
        Log("start");
        Shot("start");
    }

    private void OnState(GameState s)
    {
        if (s == GameState.Lost) { Log($"CAUGHT by {_gm.CaughtBy} after {_time:F0}s"); GetTree().CreateTimer(2.5, true, false, true).Timeout += () => { Shot("caught"); Finish(); }; }
        if (s == GameState.Won) { Log($"ESCAPED after {_time:F0}s"); GetTree().CreateTimer(1.5, true, false, true).Timeout += () => { Shot("won"); Finish(); }; }
    }

    public override void _PhysicsProcess(double delta)
    {
        if (_done || _player == null || _gm?.State != GameState.Playing) return;
        float dt = (float)delta;
        _time += dt;
        if (_time > 600) { Log("timeout"); Finish(); return; }
        TrackThreats(dt);

        if (_stepIndex >= _steps.Count) { Release(); return; }
        var step = _steps[_stepIndex];
        var target = step.Target();
        var p = _player.GlobalPosition;

        switch (step.Kind)
        {
            case Kind.Climb:
            case Kind.Descend:
                if (step.Kind == Kind.Climb && !_player.IsClimbing)
                {
                    var face = _level.TowerLadder.Hatch - _level.TowerLadder.Bottom;
                    _player.Rotation = new Vector3(0, Mathf.Atan2(-face.X, -face.Z), 0);
                }
                Press("move_forward", step.Kind == Kind.Climb);
                Press("move_back", step.Kind == Kind.Descend);
                if (!_player.IsClimbing && p.DistanceTo(target) < 1.6f && Mathf.Abs(p.Y - target.Y) < 0.6f) Next(step, p);
                else if ((_stuckTimer += dt) > 25) { Log($"STUCK on ladder ({step.Name}) at {p}"); Shot("stuck-ladder"); Finish(); }
                return;
        }

        if (Flat(p).DistanceTo(Flat(target)) < step.Reach && Mathf.Abs(p.Y - target.Y) < 1.8f) { Next(step, p); return; }

        Vector3 aim = target;
        if (step.Kind == Kind.Nav)
        {
            if ((_repathTimer -= dt) <= 0 || _pathIndex >= _path.Length)
            {
                _repathTimer = 0.5f;
                var map = _player.GetWorld3D().NavigationMap;
                _path = NavigationServer3D.MapGetPath(map, NavigationServer3D.MapGetClosestPoint(map, p), NavigationServer3D.MapGetClosestPoint(map, target), true);
                _pathIndex = 1;
            }
            while (_pathIndex < _path.Length && Flat(p).DistanceTo(Flat(_path[_pathIndex])) < 0.7f) _pathIndex++;
            aim = _pathIndex < _path.Length ? _path[_pathIndex] : target;
        }

        // Unstick: if barely moving, side-step for a moment.
        _stuckTimer += dt;
        if (_stuckTimer > 2f)
        {
            if (p.DistanceTo(_stuckFrom) < 0.5f)
            {
                _sidestep = 0.8f;
                _stuckCount++;
                Log($"stuck near {Fmt(p)} going to {step.Name}");
                if (_stuckCount == 1) Shot("stuck-" + step.Name.Replace(" ", "-"));
                if (_stuckCount >= 15) { Log($"GAVE UP on {step.Name}: stuck at {Fmt(p)}"); Next(step, p); return; }
            }
            _stuckFrom = p;
            _stuckTimer = 0;
        }

        // The game's main trick: keep the light on a close chaser (it freezes) and back away.
        // Start when a chaser gets within 14 m; keep going until it is 22 m away (no dithering at the edge).
        var hunter = _level.Creatures.Where(c => (c.State == CreatureState.Chase || _holding) && c.DistanceToPlayer < (_holding ? 22f : 14f))
            .OrderBy(c => c.DistanceToPlayer).FirstOrDefault();
        if (hunter != null && _player.Flashlight.Battery > 0.03f && step.Kind != Kind.Climb && step.Kind != Kind.Descend)
        {
            if (!_player.Flashlight.IsOn) _player.Flashlight.SetOn(true);
            var look = hunter.GlobalPosition - p;
            _player.Rotation = new Vector3(0, Mathf.Atan2(-look.X, -look.Z), 0);
            Press("move_forward", false);
            Press("move_back", true);
            Press("sprint", false);
            if (!_holding) { _holding = true; Log($"lights {hunter.Spec.Name} at {hunter.DistanceToPlayer:F1} m and backs away"); }
            return;
        }
        _holding = false;

        // Evade: a chaser close and roughly ahead pushes the heading sideways, away from it.
        var threat = _level.Creatures.Where(c => c.Visible && c.State == CreatureState.Chase && c.DistanceToPlayer < 12f)
            .OrderBy(c => c.DistanceToPlayer).FirstOrDefault();
        var to = aim - p;
        if (threat != null)
        {
            var away = p - threat.GlobalPosition; away.Y = 0;
            var goal = to; goal.Y = 0;
            if (goal.Normalized().Dot(-away.Normalized()) > 0.2f) // it's between us and the goal
            {
                var dodge = new Vector3(-away.Z, 0, away.X).Normalized();
                if (dodge.Dot(goal) < 0) dodge = -dodge;
                to = (away.Normalized() + dodge * 1.2f) * 5f;
                _repathTimer = 0;
            }
        }
        _player.Rotation = new Vector3(0, Mathf.Atan2(-to.X, -to.Z), 0);
        Press("move_forward", true);
        Press("move_back", false);
        bool side = (_sidestep -= dt) > 0;
        Press("move_right", side);
        Press("sprint", ThreatClose() && _player.Stamina > 0.05f);
    }

    private void Next(Step step, Vector3 p)
    {
        Log($"reached {step.Name} at {Fmt(p)} ({_time:F0}s)");
        if (step.Name is "climb up" or "tower key" or "pier key") Shot(step.Name.Replace(" ", "-"));
        _stepIndex++;
        _path = System.Array.Empty<Vector3>();
        _stuckTimer = 0;
        _stuckCount = 0;
        _stuckFrom = p;
        Release();
    }

    private void TrackThreats(float dt)
    {
        foreach (var c in _level.Creatures)
        {
            
            if (c.DistanceToPlayer < _closest) { _closest = c.DistanceToPlayer; _closestBy = c.Spec.Name; }
        }
        if ((_logTimer -= dt) <= 0)
        {
            _logTimer = 10;
            var near = _level.Creatures
                .Select(c => $"{c.Spec.Name}:{c.State}@{c.DistanceToPlayer:F0}m");
            Log($"t={_time:F0}s keys={_gm.Keys} stamina={_player.Stamina:F2} battery={_player.Flashlight.Battery:F2} | {string.Join(", ", near)}");
        }
    }

    private bool ThreatClose() =>
        _level.Creatures.Any(c => c.Visible && c.State is CreatureState.Chase or CreatureState.Investigate && c.DistanceToPlayer < 18);

    private static void Press(string action, bool on)
    {
        if (on && !Input.IsActionPressed(action)) Input.ActionPress(action);
        else if (!on && Input.IsActionPressed(action)) Input.ActionRelease(action);
    }

    private static void Release()
    {
        foreach (var a in new[] { "move_forward", "move_back", "move_left", "move_right", "sprint", "crouch" }) Press(a, false);
    }

    private void Shot(string name)
    {
        var path = $"{_dir}/{++_shot:00}-{name}.png";
        GetViewport().GetTexture().GetImage().SavePng(path);
    }

    private void Log(string line)
    {
        var l = $"[{_time,6:F1}] {line}";
        _log.Add(l);
        GD.Print("AUTOPLAY " + l);
    }

    private void Finish()
    {
        if (_done) return;
        _done = true;
        Release();
        Log($"SUMMARY outcome={_gm?.State} keys={_gm?.Keys} time={_time:F0}s chasedBy=[{string.Join(", ", _chasedBy)}] closest={_closest:F1}m ({_closestBy})");
        using var f = FileAccess.Open($"{_dir}/log.txt", FileAccess.ModeFlags.Write);
        foreach (var l in _log) f.StoreLine(l);
        Engine.TimeScale = 1;
        GetTree().Quit(_gm?.State == GameState.Won ? 0 : 1);
    }

    private static Vector2 Flat(Vector3 v) => new(v.X, v.Z);
    private static string Fmt(Vector3 v) => $"({v.X:F1}, {v.Y:F1}, {v.Z:F1})";
}
