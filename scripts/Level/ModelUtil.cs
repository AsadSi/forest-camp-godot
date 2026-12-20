using System.Linq;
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

        if (!ModelBoundsCache.TryGetValue(path, out var box)) ModelBoundsCache[path] = box = LocalBounds(model);
        float current = fit == Fit.Height ? box.Size.Y : Mathf.Max(box.Size.X, box.Size.Z);
        if (current > 0f)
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
        Aabb? total = null;
        Walk(root, Transform3D.Identity, ref total);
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
                // Transform the triangle corners themselves: transforming a box through rotated
                // parent nodes inflates it, which lifts the model off the ground.
                var faces = Faces(mi.Mesh);
                Aabb b;
                if (faces.Length == 0) b = t * mi.Mesh.GetAabb();
                else
                {
                    b = new Aabb(t * faces[0], Vector3.Zero);
                    foreach (var v in faces) b = b.Expand(t * v);
                }
                total = total == null ? b : total.Value.Merge(b);
            }
            Walk(n, t, ref total);
        }
    }

    /// <summary>Instantiates a model at a fixed scale, keeping its own origin.</summary>
    public static Node3D SpawnScaled(string path, float scale, string name = null)
    {
        var holder = new Node3D { Name = name ?? path.GetFile().GetBaseName() };
        var scene = GD.Load<PackedScene>(path);
        if (scene == null) return holder;
        var model = scene.Instantiate<Node3D>();
        model.Scale = Vector3.One * scale;
        holder.AddChild(model);
        return holder;
    }

    /// <summary>
    /// Adds exact (triangle) collision for every mesh under <paramref name="root"/> to <paramref name="body"/>.
    /// Both sides of each triangle collide, because downloaded models are often single-sided.
    /// Call after root is in the tree and placed.
    /// </summary>
    public static void AddTrimeshCollision(Node3D root, StaticBody3D body, System.Func<MeshInstance3D, bool> include = null)
    {
        foreach (var mi in FindAll<MeshInstance3D>(root))
        {
            if (mi.Mesh == null || (include != null && !include(mi))) continue;
            var shape = mi.Mesh.CreateTrimeshShape();
            if (shape == null) continue;
            shape.BackfaceCollision = true;
            var cs = new CollisionShape3D { Shape = shape, Name = "Trimesh_" + mi.Name };
            body.AddChild(cs);
            cs.GlobalTransform = mi.GlobalTransform;
        }
    }

    public static System.Collections.Generic.List<T> FindAll<T>(Node root) where T : Node
    {
        var list = new System.Collections.Generic.List<T>();
        void Walk(Node n)
        {
            if (n is T t) list.Add(t);
            foreach (var c in n.GetChildren()) Walk(c);
        }
        Walk(root);
        return list;
    }

    private static readonly System.Collections.Generic.Dictionary<ulong, Vector3[]> FacesCache = new();
    private static readonly System.Collections.Generic.Dictionary<string, Aabb> ModelBoundsCache = new();

    private static Vector3[] Faces(Mesh mesh)
    {
        ulong id = mesh.GetInstanceId();
        if (!FacesCache.TryGetValue(id, out var f)) FacesCache[id] = f = mesh.GetFaces();
        return f;
    }

    /// <summary>Bounds of a mesh in world space.</summary>
    public static Aabb WorldBounds(MeshInstance3D mi) => mi.GlobalTransform * mi.Mesh.GetAabb();

    /// <summary>Multiplies the albedo of every material under root (darkens or tints a model).</summary>
    public static void Tint(Node root, Color tint)
    {
        foreach (var mi in FindAll<MeshInstance3D>(root))
        {
            if (mi.Mesh == null) continue;
            for (int i = 0; i < mi.Mesh.GetSurfaceCount(); i++)
            {
                if (mi.Mesh.SurfaceGetMaterial(i)?.Duplicate() is not StandardMaterial3D m) continue;
                m.AlbedoColor *= tint;
                mi.SetSurfaceOverrideMaterial(i, m);
            }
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
