using Godot;

namespace ForestCamp.Level;

/// <summary>
/// Builds the look of every character (model, size, tint, pose) in one place, so the camp and the
/// test field show exactly the same thing.
/// </summary>
public static class Characters
{
    public const string Alleyana = "Alleyana";
    public const string DeadCamper = "The Dead Camper";
    public const string Drowned = "The Drowned";
    public const string Watcher = "The Watcher";
    public const string AntlerHollow = "Antler Hollow";

    public static readonly string[] All = { Alleyana, DeadCamper, Drowned, Watcher, AntlerHollow };

    private const string CreaturesPath = "res://assets/models/creatures/";
    private const string Generated = "res://assets/models/generated/";
    private const string ZombiePath = "res://assets/LocalOnly/Zombie/Zombie.fbx";
    private const string AlleyanaPath = "res://assets/LocalOnly/Alleyana/Alleyana.fbx";

    /// <summary>True when the local-only model is present (otherwise a stand-in is used).</summary>
    public static bool HasOwnModel(string who) => who switch
    {
        Alleyana => ModelUtil.Exists(AlleyanaPath),
        DeadCamper => ModelUtil.Exists(ZombiePath),
        _ => true,
    };

    /// <summary>The model for a character, sized and tinted. Call <see cref="Finish"/> once it is in the scene.</summary>
    public static Node3D Make(string who)
    {
        Node3D v;
        switch (who)
        {
            case Alleyana:
                v = ModelUtil.Spawn(HasOwnModel(Alleyana) ? AlleyanaPath : CreaturesPath + "AnimeGirl.glb", 1.7f, Fit.Height, "AlleyanaModel");
                break;
            case DeadCamper:
                // Local-only (licence): keep zombie B and its hair from the multi-character pack.
                v = HasOwnModel(DeadCamper)
                    ? ModelUtil.Spawn(ZombiePath, 1.9f, Fit.Height, "Zombie", m => ModelUtil.KeepMeshes(m, "lpMale_zombie_B", "acc_men_hair_brown"))
                    : FallbackZombie();
                ModelUtil.Tint(v, new Color(0.55f, 0.6f, 0.55f));
                break;
            case Drowned:
                v = ModelUtil.Spawn(CreaturesPath + "MissGalaxy.glb", 1.9f, Fit.Height, "MissGalaxy");
                ModelUtil.Tint(v, new Color(0.45f, 0.55f, 0.6f)); // cold, waterlogged
                break;
            case Watcher:
                // Horns and twin tails count in her height; 1.9 m overall puts her head at adult height.
                v = ModelUtil.Spawn(CreaturesPath + "AnimeGirl.glb", 1.9f, Fit.Height, "AnimeGirl");
                break;
            case AntlerHollow:
                v = ModelUtil.Spawn(Generated + "AntlerHollow.glb", 3.2f, Fit.Height, "AntlerHollow");
                break;
            default:
                return null;
        }
        return v;
    }

    /// <summary>Pose and material steps that need the model to be in the scene tree.</summary>
    public static void Finish(string who, Node3D visual)
    {
        if (who == Watcher)
        {
            // A pale, greyed figure standing in the trees: visible if you look, never bright.
            Pale(visual, new Color(0.62f, 0.64f, 0.72f), 0.12f);
            LowerArms(visual);
        }
        else if (who == Alleyana && !HasOwnModel(Alleyana)) LowerArms(visual); // the stand-in is T-posed
    }

    public static Node3D FallbackZombie()
    {
        var root = new Node3D { Name = "ZombieFallback" };
        var mat = new StandardMaterial3D { AlbedoColor = new Color(0.22f, 0.28f, 0.22f), Roughness = 1f };
        root.AddChild(new MeshInstance3D { Mesh = new CapsuleMesh { Radius = 0.34f, Height = 1.45f }, MaterialOverride = mat, Position = Vector3.Up * 0.82f });
        root.AddChild(new MeshInstance3D { Mesh = new SphereMesh { Radius = 0.27f, Height = 0.54f }, MaterialOverride = mat, Position = Vector3.Up * 1.67f });
        foreach (int sign in new[] { -1, 1 })
            root.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.16f, 0.85f, 0.16f) }, MaterialOverride = mat, Position = new Vector3(sign * 0.42f, 1.05f, 0.12f), RotationDegrees = new Vector3(25, 0, sign * 8) });
        return root;
    }

    /// <summary>
    /// Lowers a T-posed model's arms so they hang at its sides. Works in world space (call it once the
    /// model is in the scene): each upper arm is turned from its rest direction (shoulder → elbow)
    /// to point down and slightly outwards.
    /// </summary>
    public static void LowerArms(Node3D visual)
    {
        foreach (var sk in ModelUtil.FindAll<Skeleton3D>(visual))
            foreach (var (arm, elbow) in new[] { ("Left arm", "Left elbow"), ("Right arm", "Right elbow") })
            {
                int a = sk.FindBone(arm), e = sk.FindBone(elbow);
                if (a < 0 || e < 0) continue;
                var armRest = sk.GetBoneGlobalRest(a);
                var from = (sk.GetBoneGlobalRest(e).Origin - armRest.Origin).Normalized(); // skeleton space
                var down = (sk.GlobalTransform.Basis.Inverse() * Vector3.Down).Normalized();
                var outwards = new Vector3(from.X, 0, from.Z).Normalized();
                var to = (down * 0.96f + outwards * 0.28f).Normalized();
                var newGlobal = new Basis(new Quaternion(from, to)) * armRest.Basis;
                int parent = sk.GetBoneParent(a);
                var parentBasis = parent >= 0 ? sk.GetBoneGlobalRest(parent).Basis : Basis.Identity;
                sk.SetBonePoseRotation(a, (parentBasis.Inverse() * newGlobal).Orthonormalized().GetRotationQuaternion());
            }
    }

    /// <summary>Pale, faintly glowing look so a still figure reads as a shape in the dark.</summary>
    public static void Pale(Node3D visual, Color tint, float glow)
    {
        foreach (var mi in ModelUtil.FindAll<MeshInstance3D>(visual))
            for (int i = 0; i < (mi.Mesh?.GetSurfaceCount() ?? 0); i++)
            {
                if ((mi.GetSurfaceOverrideMaterial(i) ?? mi.Mesh.SurfaceGetMaterial(i))?.Duplicate() is not StandardMaterial3D m) continue;
                m.AlbedoColor *= tint;
                m.EmissionEnabled = true;
                m.Emission = tint * glow;
                m.EmissionEnergyMultiplier = 1f;
                mi.SetSurfaceOverrideMaterial(i, m);
            }
    }
}
