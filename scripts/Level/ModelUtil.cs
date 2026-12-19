using Godot;

namespace ForestCamp.Level;

public enum Fit { Height, Length }

/// <summary>Loads a model and wraps it so its base sits at y = 0 and it has a chosen real-world size.</summary>
public static class ModelUtil
{
    public static bool Exists(string path) => ResourceLoader.Exists(path);

    /// <summary>
    /// Instantiates <paramref name="path"/> inside a new Node3D. The model is scaled so its height
    /// (or longest horizontal side) equals <paramref name="size"/>, centred on x/z, with its lowest point at y = 0.
    /// </summary>
    public static Node3D Spawn(string path, float size, Fit fit = Fit.Height, string name = null)
    {
        var holder = new Node3D { Name = name ?? path.GetFile().GetBaseName() };
        var scene = GD.Load<PackedScene>(path);
        if (scene == null) return holder;
        var model = scene.Instantiate<Node3D>();
        holder.AddChild(model);

        var box = LocalBounds(model);
        float current = fit == Fit.Height ? box.Size.Y : Mathf.Max(box.Size.X, box.Size.Z);
        if (current > 0.0001f)
        {
            float s = size / current;
            model.Scale = Vector3.One * s;
            var c = box.GetCenter();
            model.Position = new Vector3(-c.X * s, -box.Position.Y * s, -c.Z * s);
        }
        return holder;
    }

    /// <summary>Bounding box of every mesh under <paramref name="root"/>, in root's local space.</summary>
    public static Aabb LocalBounds(Node3D root)
    {
        var inv = Transform3D.Identity;
        Aabb? total = null;
        Walk(root, inv, ref total);
        return total ?? new Aabb();
    }

    private static void Walk(Node node, Transform3D xform, ref Aabb? total)
    {
        foreach (var child in node.GetChildren())
        {
            if (child is not Node3D n) continue;
            var t = xform * n.Transform;
            if (n is MeshInstance3D mi && mi.Mesh != null)
            {
                var b = t * mi.Mesh.GetAabb();
                total = total == null ? b : total.Value.Merge(b);
            }
            Walk(n, t, ref total);
        }
    }

    public static void SetShadows(Node node, bool on)
    {
        foreach (var child in node.GetChildren())
        {
            if (child is GeometryInstance3D g)
                g.CastShadow = on ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off;
            SetShadows(child, on);
        }
    }
}
