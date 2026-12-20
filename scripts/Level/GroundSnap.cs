using Godot;

namespace ForestCamp.Level;

/// <summary>
/// The navigation mesh floats a little above the real ground on slopes. Characters walk the
/// navmesh but stand on the real surface: terrain, porch or pier, found with a short ray.
/// </summary>
public static class GroundSnap
{
    public static Vector3 Snap(Node3D who, Vector3 pos)
    {
        var space = who.GetWorld3D().DirectSpaceState;
        var q = PhysicsRayQueryParameters3D.Create(pos + Vector3.Up * 1.0f, pos + Vector3.Down * 2.5f);
        if (who.GetTree().GetFirstNodeInGroup("player") is CollisionObject3D player)
            q.Exclude = new Godot.Collections.Array<Rid> { player.GetRid() };
        var hit = space.IntersectRay(q);
        if (hit.Count > 0) return new Vector3(pos.X, ((Vector3)hit["position"]).Y, pos.Z);
        return new Vector3(pos.X, Terrain.SampleHeight(pos.X, pos.Z), pos.Z);
    }
}
