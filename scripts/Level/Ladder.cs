using ForestCamp.Player;
using Godot;

namespace ForestCamp.Level;

/// <summary>
/// The watchtower ladder. Hold W at the bottom to climb up through the hatch; stand by the hatch
/// at the top and hold S to climb down. Creatures can't climb, so the top is a refuge.
/// </summary>
public partial class Ladder : Node3D
{
    public Vector3 Bottom;   // where you stand to start climbing
    public Vector3 TopExit;  // where you step off at the top
    public Vector3 Hatch;    // stand here at the top to climb down

    public Vector3 Head => new(Bottom.X, TopExit.Y, Bottom.Z);

    public override void _Ready() => AddToGroup("ladders");

    public Vector3[] UpPath => new[] { Bottom, Head, TopExit };
    public Vector3[] DownPath => new[] { Hatch, Head, Bottom };

    public bool AtBottom(Vector3 p) => Near(p, Bottom, 1.2f);
    public bool AtTop(Vector3 p) => Near(p, Hatch, 1.0f);

    private static bool Near(Vector3 p, Vector3 t, float r) =>
        Mathf.Abs(p.Y - t.Y) < 1.2f && new Vector2(p.X - t.X, p.Z - t.Z).Length() < r;

    public override void _PhysicsProcess(double delta)
    {
        if (GetTree().GetFirstNodeInGroup("player") is not PlayerController pl) return;
        var p = pl.GlobalPosition;
        if (AtBottom(p) || AtTop(p)) pl.NearLadder = this;
        else if (pl.NearLadder == this) pl.NearLadder = null;
    }
}
