using System.Collections.Generic;
using ForestCamp.Level;
using ForestCamp.Player;
using Godot;

namespace ForestCamp.Tools;

/// <summary>
/// Automated checks. Run: godot-mono --headless --path . -- --selftest
/// Prints PASS/FAIL lines and exits with code 0 (all passed) or 1.
/// </summary>
public partial class SelfTest : Node
{
    private readonly List<string> _failures = new();

    public override async void _Ready()
    {
        if (System.Array.IndexOf(OS.GetCmdlineUserArgs(), "--selftest") < 0) { QueueFree(); return; }
        await Frames(10);
        var level = GetTree().CurrentScene as LevelBuilder;
        var player = level?.Player;
        Check(player != null, "level builds a player");
        if (player == null) { Finish(); return; }

        await Seconds(1.5f);
        float ground = Terrain.SampleHeight(player.GlobalPosition.X, player.GlobalPosition.Z);
        Check(player.IsOnFloor() && Mathf.Abs(player.GlobalPosition.Y - ground) < 0.15f,
              $"player stands on the ground (y {player.GlobalPosition.Y:F2}, ground {ground:F2})");

        float walk = await MeasureSpeed(player, "move_forward");
        float sprint = await MeasureSpeed(player, "move_forward", "sprint");
        float crouch = await MeasureSpeed(player, "move_forward", "crouch");
        Check(walk > 3f && walk < 3.6f, $"walk speed {walk:F2} m/s");
        Check(sprint > walk * 1.6f, $"sprint speed {sprint:F2} m/s");
        Check(crouch < walk * 0.6f, $"crouch speed {crouch:F2} m/s");
        Check(player.Stamina < 1f, $"sprinting used stamina ({player.Stamina:F2} left)");

        CheckTreesOnGround(level);
        Finish();
    }

    private async System.Threading.Tasks.Task<float> MeasureSpeed(PlayerController p, params string[] actions)
    {
        foreach (var a in actions) Input.ActionPress(a);
        await Seconds(0.6f); // accelerate
        var start = p.GlobalPosition;
        await Seconds(1f);
        var moved = p.GlobalPosition - start;
        foreach (var a in actions) Input.ActionRelease(a);
        await Seconds(0.5f);
        return new Vector2(moved.X, moved.Z).Length();
    }

    /// <summary>Every tree's base must be at or just below the physics ground under it.</summary>
    private void CheckTreesOnGround(LevelBuilder level)
    {
        var space = level.GetWorld3D().DirectSpaceState;
        var trees = level.GetNode<Node3D>("Trees");
        var obstacles = level.GetNode<StaticBody3D>("Obstacles").GetRid();
        int floating = 0, total = 0;
        foreach (var child in trees.GetChildren())
        {
            var t = (Node3D)child;
            var p = t.GlobalPosition;
            var query = PhysicsRayQueryParameters3D.Create(p + Vector3.Up * 50, p + Vector3.Down * 50);
            query.Exclude = new Godot.Collections.Array<Rid> { obstacles };
            var hit = space.IntersectRay(query);
            total++;
            if (hit.Count == 0) continue;
            float groundY = ((Vector3)hit["position"]).Y;
            if (p.Y > groundY + 0.02f) { floating++; if (floating <= 3) GD.Print($"  floating tree at {p} (ground {groundY:F2})"); }
        }
        Check(total > 500 && floating == 0, $"all {total} trees touch the ground ({floating} floating)");
    }

    private void Check(bool ok, string what)
    {
        GD.Print((ok ? "PASS " : "FAIL ") + what);
        if (!ok) _failures.Add(what);
    }

    private void Finish()
    {
        GD.Print(_failures.Count == 0 ? "ALL PASSED" : $"{_failures.Count} FAILED");
        GetTree().Quit(_failures.Count == 0 ? 0 : 1);
    }

    private async System.Threading.Tasks.Task Frames(int n)
    {
        for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private async System.Threading.Tasks.Task Seconds(float s) =>
        await ToSignal(GetTree().CreateTimer(s, true, true), SceneTreeTimer.SignalName.Timeout);
}
