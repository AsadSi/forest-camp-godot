using System.Linq;
using ForestCamp.Game;
using ForestCamp.Player;
using Godot;

namespace ForestCamp.Creatures;

/// <summary>
/// Alleyana, a friend who follows the player. She walks or runs to keep up, points to the nearest
/// key now and then, and shouts when something starts chasing you. Creatures ignore her.
/// She can't swim or climb, so she waits and catches up afterwards.
/// </summary>
public partial class Companion : Node3D
{
    public const string FriendName = "Alleyana";
    public Node3D Visual;

    private NavigationAgent3D _agent;
    private PlayerController _player;
    private AnimationPlayer _anim;
    private float _hintTimer = 20f, _lastWarning = -999, _time;

    public override void _Ready()
    {
        _agent = new NavigationAgent3D { PathDesiredDistance = 0.8f, TargetDesiredDistance = 1.5f, Radius = 0.4f };
        AddChild(_agent);
        _player = GetTree().GetFirstNodeInGroup("player") as PlayerController;
        var anims = Level.ModelUtil.FindAll<AnimationPlayer>(Visual ?? this);
        if (anims.Count > 0)
        {
            _anim = anims[0];
            var name = _anim.GetAnimationList().FirstOrDefault(a => a != "RESET");
            if (name != null)
            {
                _anim.GetAnimation(name).LoopMode = Animation.LoopModeEnum.Linear;
                _anim.Play(name);
            }
        }
        foreach (var node in GetTree().GetNodesInGroup("creatures"))
            if (node is Creature c) c.StateChanged += OnCreatureState;
    }

    private void OnCreatureState(Creature c, CreatureState s)
    {
        if (s != CreatureState.Chase || _time - _lastWarning < 15f) return;
        _lastWarning = _time;
        string[] lines = { "Run! It's coming!", "Behind you! RUN!", $"{c.Spec.Name} is after you!" };
        GameManager.Instance.Say(FriendName, lines[GD.RandRange(0, lines.Length - 1)]);
    }

    public override void _PhysicsProcess(double delta)
    {
        float dt = (float)delta;
        _time += dt;
        if (_player == null) return;
        if (GameManager.Instance.State != GameState.Playing) { if (_anim != null) _anim.SpeedScale = 0.2f; return; }

        var p = _player.GlobalPosition;
        float distance = GlobalPosition.DistanceTo(p);
        var map = GetWorld3D().NavigationMap;
        var target = p - _player.GlobalTransform.Basis.Z * -2.2f + _player.GlobalTransform.Basis.X * 0.8f;

        if (distance > 35f && !InView(GlobalPosition)) CatchUp();

        float speed = 0;
        if (distance > 3f)
        {
            _agent.TargetPosition = NavigationServer3D.MapGetClosestPoint(map, target);
            if (!_agent.IsNavigationFinished())
            {
                var next = _agent.GetNextPathPosition();
                var to = next - GlobalPosition;
                to.Y = 0;
                if (to.Length() > 0.01f)
                {
                    float want = distance > 8f ? 6.0f : 3.2f;
                    float step = Mathf.Min(to.Length(), want * dt);
                    GlobalPosition = NavigationServer3D.MapGetClosestPoint(map, GlobalPosition + to.Normalized() * step);
                    speed = step / dt;
                    Face(to, dt);
                }
            }
        }
        else Face(p - GlobalPosition, dt);

        if (_anim != null) _anim.SpeedScale = speed < 0.1f ? 0.15f : Mathf.Clamp(speed / 1.6f, 0.6f, 2.2f);
        TickHints(dt);
    }

    private void Face(Vector3 dir, float dt)
    {
        dir.Y = 0;
        if (dir.LengthSquared() < 0.001f) return;
        float want = Mathf.Atan2(dir.X, dir.Z);
        float diff = Mathf.Wrap(want - Rotation.Y, -Mathf.Pi, Mathf.Pi);
        float max = Mathf.DegToRad(240) * dt;
        Rotation = new Vector3(0, Rotation.Y + Mathf.Clamp(diff, -max, max), 0);
    }

    private bool InView(Vector3 point)
    {
        var cam = GetViewport().GetCamera3D();
        return cam != null && !cam.IsPositionBehind(point + Vector3.Up) &&
               new Rect2(Vector2.Zero, GetViewport().GetVisibleRect().Size).HasPoint(cam.UnprojectPosition(point + Vector3.Up));
    }

    /// <summary>Left far behind (you swam or climbed): she slips in behind you, out of sight.</summary>
    private void CatchUp()
    {
        var behind = _player.GlobalPosition + _player.GlobalTransform.Basis.Z * 6f;
        var p = NavigationServer3D.MapGetClosestPoint(GetWorld3D().NavigationMap, behind);
        if (p.DistanceTo(behind) < 4f && !InView(p)) GlobalPosition = p;
    }

    private void TickHints(float dt)
    {
        if ((_hintTimer -= dt) > 0) return;
        _hintTimer = 45f;
        Pickup nearest = null;
        float best = float.MaxValue;
        foreach (var n in GetTree().GetNodesInGroup("keys"))
        {
            if (n is not Pickup k) continue;
            float d = k.GlobalPosition.DistanceTo(_player.GlobalPosition);
            if (d < best) { best = d; nearest = k; }
        }
        if (nearest == null) return;
        string where = nearest.Landmark switch
        {
            "Cabin" => "on the porch of the cabin by the path",
            "Pier" => "at the end of the pier",
            "Bus" => "by the old bus",
            "Watchtower" => "up in the watchtower. Climb the ladder",
            _ => "somewhere close",
        };
        GameManager.Instance.Say(FriendName, $"I think there's a key {where}.");
    }
}
