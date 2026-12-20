using System.Linq;
using Godot;

namespace ForestCamp.Level;

public enum Fit { Height, Length }

/// <summary>Loads a model and wraps it so its base sits at y = 0 and it has a chosen real-world size.</summary>
public static class ModelUtil
{
    public static bool Exists(string path) => ResourceLoader.Exists(path);

    /// <summary>Removes every mesh except the named ones, then any skeleton left with no mesh.</summary>
    public static void KeepMeshes(Node3D model, params string[] names)
    {
        foreach (var mi in FindAll<MeshInstance3D>(model))
            if (System.Array.IndexOf(names, mi.Name.ToString()) < 0) { mi.GetParent().RemoveChild(mi); mi.QueueFree(); }
        foreach (var sk in FindAll<Skeleton3D>(model))
            if (FindAll<MeshInstance3D>(sk).Count == 0) { sk.GetParent().RemoveChild(sk); sk.QueueFree(); }
    }

    /// <summary>
    /// Instantiates <paramref name="path"/> inside a new Node3D. The model is scaled so its height
    /// (or longest horizontal side) equals <paramref name="size"/>, centred on x/z, with its lowest point at y = 0.
    /// </summary>
    public static Node3D Spawn(string path, float size, Fit fit = Fit.Height, string name = null, System.Action<Node3D> prepare = null)
    {
        var holder = new Node3D { Name = name ?? path.GetFile().GetBaseName() };
        var scene = GD.Load<PackedScene>(path);
        if (scene == null) return holder;
        var model = scene.Instantiate<Node3D>();
        holder.AddChild(model);
        prepare?.Invoke(model);

        var box = LocalBounds(model);
        if (OS.GetCmdlineUserArgs().Contains("--debug-bounds"))
        {
            GD.Print($"BOUNDS {path}: {box}");
            foreach (var mi in FindAll<MeshInstance3D>(model)) GD.Print($"   mesh {mi.Name} skin={mi.Skin != null} parent={mi.GetParent()?.GetType().Name} aabb={mi.Mesh?.GetAabb()}");
        }
        float current = fit == Fit.Height ? box.Size.Y : Mathf.Max(box.Size.X, box.Size.Z);
        // Some rigged imports use centimetre geometry plus a 0.001 armature scale.
        // Their initial bounds are tiny, but still valid and must not skip normalisation.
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
        var box = total ?? new Aabb();
        // Some FBX rigs store the mesh in tiny units and scale it up with the bones (Alleyana's
        // mesh is 13 cm). Only then measure the character by its skeleton instead.
        if (box.GetLongestAxisSize() < 0.3f)
        {
            var skeletons = new System.Collections.Generic.List<(Skeleton3D, Transform3D)>();
            Skeletons(root, Transform3D.Identity, skeletons);
            Aabb? bones = null;
            foreach (var (sk, t) in skeletons)
                if (SkeletonBounds(sk, t) is { } b) bones = bones == null ? b : bones.Value.Merge(b);
            if (bones != null) box = bones.Value;
        }
        return box;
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

    /// <summary>Every skeleton under <paramref name="node"/> with its transform relative to the walk's root.</summary>
    private static void Skeletons(Node node, Transform3D xform, System.Collections.Generic.List<(Skeleton3D, Transform3D)> found)
    {
        foreach (var child in node.GetChildren())
        {
            if (child is not Node3D n) continue;
            var t = xform * n.Transform;
            if (n is Skeleton3D sk) found.Add((sk, t));
            Skeletons(n, t, found);
        }
    }


    /// <summary>
    /// The character's standing height from its skeleton's rest pose. Uses the eye bones (eyes sit at
    /// about 93% of body height) or the head bone (about 87%), because rigs often carry helper bones
    /// (effects, hair tips) that float above the head. Falls back to the box around all bones.
    /// </summary>
    private static Aabb? SkeletonBounds(Skeleton3D sk, Transform3D xform)
    {
        if (sk.GetBoneCount() == 0) return null;
        Aabb? box = null;
        float eyes = 0, head = 0;
        int eyeCount = 0;
        for (int i = 0; i < sk.GetBoneCount(); i++)
        {
            var p = xform * sk.GetBoneGlobalRest(i).Origin;
            box = box == null ? new Aabb(p, Vector3.Zero) : box.Value.Expand(p);
            string name = sk.GetBoneName(i).ToString().ToLowerInvariant();
            if (name.Contains("eye") && !name.Contains("brow") && !name.Contains("lid") && !name.Contains("lash")) { eyes += p.Y; eyeCount++; }
            else if (name.EndsWith("head") || name.EndsWith("-head") || name == "head") head = Mathf.Max(head, p.Y);
        }
        var b = box.Value;
        float bottom = b.Position.Y;
        float top;
        if (eyeCount > 0) top = bottom + (eyes / eyeCount - bottom) / 0.935f;
        else if (head > bottom) top = bottom + (head - bottom) / 0.87f;
        else
        {
            float h = b.Size.Y;
            return new Aabb(b.Position - new Vector3(0, h * 0.04f, 0), b.Size + new Vector3(0, h * 0.12f, 0));
        }
        return new Aabb(new Vector3(b.Position.X, bottom, b.Position.Z), new Vector3(b.Size.X, top - bottom, b.Size.Z));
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
