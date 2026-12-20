using ForestCamp.Player;
using Godot;

namespace ForestCamp.Level;

/// <summary>
/// The watchtower ladder. Hold W/S for direct vertical movement; W at the top steps onto
/// the cabin floor, and S near the top climbs back down. Creatures can't climb.
/// </summary>
public partial class Ladder : Node3D
{
    public Vector3 Bottom;   // where you stand to start climbing
    public Vector3 TopExit;  // where you step off at the top
    public Vector3 Hatch;    // stand here at the top to climb down

    public Vector3 Head => new(Bottom.X, TopExit.Y, Bottom.Z);

    public override void _Ready() => AddToGroup("ladders");

    public bool AtBottom(Vector3 p) => Near(p, Bottom, 1.2f);

    /// <summary>Is <paramref name="forward"/> pointing at the ladder? Stops you re-climbing as you walk away.</summary>
    public bool FacedBy(Vector3 forward)
    {
        var toLadder = new Vector3(Hatch.X - Bottom.X, 0, Hatch.Z - Bottom.Z).Normalized();
        forward.Y = 0;
        return forward.Normalized().Dot(toLadder) > 0.35f;
    }
    public bool AtTop(Vector3 p) => Near(p, TopExit, 1.5f) || Near(p, Hatch, 1.0f) || Near(p, Head, 1.0f);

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
