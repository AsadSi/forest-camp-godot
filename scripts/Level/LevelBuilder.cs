using System.Collections.Generic;
using ForestCamp.Player;
using Godot;

namespace ForestCamp.Level;

/// <summary>Builds the whole camp from code when the game starts.</summary>
public partial class LevelBuilder : Node3D
{
    private const string Scenery = "res://assets/models/scenery/";
    private const string Generated = "res://assets/models/generated/";

    private readonly RandomNumberGenerator _rng = new() { Seed = 1234 };
    private readonly List<Vector2> _trees = new();
    private StaticBody3D _obstacles;

    public PlayerController Player { get; private set; }

    public override void _Ready()
    {
        BuildEnvironment();
        AddChild(new Terrain());
        _obstacles = new StaticBody3D { Name = "Obstacles" };
        AddChild(_obstacles);

        BuildWater();
        BuildFence();
        BuildCamp();
        BuildTrees();

        Player = new PlayerController { Name = "Player" };
        AddChild(Player);
        Player.GlobalPosition = Terrain.OnGround(Layout.PlayerStart.X, Layout.PlayerStart.Z) + Vector3.Up * 0.1f;
        Player.LookTowards(new Vector3(0, 0, 0));
    }

    // ------------------------------------------------------------------ sky, light, fog

    private void BuildEnvironment()
    {
        var sky = new ProceduralSkyMaterial
        {
            SkyTopColor = new Color(0.03f, 0.05f, 0.1f),
            SkyHorizonColor = new Color(0.1f, 0.13f, 0.18f),
            GroundHorizonColor = new Color(0.1f, 0.13f, 0.18f),
            GroundBottomColor = new Color(0.02f, 0.02f, 0.03f),
            SunAngleMax = 0f,
        };
        var env = new Environment
        {
            BackgroundMode = Environment.BGMode.Sky,
            Sky = new Sky { SkyMaterial = sky },
            AmbientLightSource = Environment.AmbientSource.Color,
            AmbientLightColor = new Color(0.24f, 0.27f, 0.34f),
            AmbientLightEnergy = 1.0f,
            ReflectedLightSource = Environment.ReflectionSource.Disabled,
            TonemapMode = Environment.ToneMapper.Filmic,
            TonemapExposure = 1.15f,
            FogEnabled = true,
            FogLightColor = new Color(0.05f, 0.06f, 0.08f),
            FogDensity = 0.022f,
            FogSkyAffect = 0.6f,
            GlowEnabled = true,
            GlowIntensity = 0.6f,
        };
        AddChild(new WorldEnvironment { Environment = env, Name = "WorldEnvironment" });

        var moon = new DirectionalLight3D
        {
            Name = "Moon",
            LightColor = new Color(0.62f, 0.7f, 0.9f),
            LightEnergy = 0.55f,
            ShadowEnabled = true,
            DirectionalShadowMaxDistance = 60f,
        };
        AddChild(moon);
        moon.RotationDegrees = new Vector3(-50, 35, 0);
    }

    // ------------------------------------------------------------------ lake

    private void BuildWater()
    {
        var mat = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.05f, 0.09f, 0.1f, 0.88f),
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            Metallic = 0.4f,
            Roughness = 0.08f,
        };
        float size = (Layout.LakeRadius + 8) * 2;
        var water = new MeshInstance3D
        {
            Name = "Water",
            Mesh = new PlaneMesh { Size = new Vector2(size, size) },
            MaterialOverride = mat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        AddChild(water);
        water.Position = new Vector3(Layout.LakeCenter.X, Layout.WaterLevel, Layout.LakeCenter.Y);

        // Pier from the east shore towards the middle of the lake.
        var pier = ModelUtil.Spawn(Scenery + "Pier.glb", 14f, Fit.Length, "Pier");
        AddChild(pier);
        pier.Position = new Vector3(Layout.LakeCenter.X + 12.5f, Layout.WaterLevel - 2.6f, Layout.LakeCenter.Y);
        pier.RotationDegrees = new Vector3(0, 90, 0);
    }

    // ------------------------------------------------------------------ fence and gate

    private void BuildFence()
    {
        var wood = new StandardMaterial3D { AlbedoColor = new Color(0.22f, 0.16f, 0.11f), Roughness = 0.95f };
        float h = Layout.Half;
        var corners = new[] { new Vector2(-h, -h), new Vector2(h, -h), new Vector2(h, h), new Vector2(-h, h) };
        for (int side = 0; side < 4; side++)
        {
            var a = corners[side];
            var b = corners[(side + 1) % 4];
            int posts = Mathf.CeilToInt(a.DistanceTo(b) / 3f);
            for (int i = 0; i < posts; i++)
            {
                var p0 = a.Lerp(b, (float)i / posts);
                var p1 = a.Lerp(b, (float)(i + 1) / posts);
                var mid = (p0 + p1) / 2;
                if (side == 0 && Mathf.Abs(mid.X) < Layout.GateWidth / 2 + 0.5f) continue; // gate gap
                FenceSegment(p0, p1, wood);
            }
        }
        BuildGate(wood);
    }

    private void FenceSegment(Vector2 p0, Vector2 p1, Material mat)
    {
        var g0 = Terrain.OnGround(p0.X, p0.Y);
        var g1 = Terrain.OnGround(p1.X, p1.Y);
        AddBox(g0 + Vector3.Up * 0.9f, new Vector3(0.18f, 1.9f, 0.18f), Basis.Identity, mat);
        var dir = g1 - g0;
        var basis = Basis.LookingAt(dir.Normalized(), Vector3.Up);
        foreach (float y in new[] { 0.55f, 1.35f })
            AddBox((g0 + g1) / 2 + Vector3.Up * y, new Vector3(0.08f, 0.16f, dir.Length()), basis, mat);

        // One collision box per segment, tall enough that nobody climbs it.
        var shape = new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(0.3f, 3f, dir.Length()) } };
        _obstacles.AddChild(shape);
        shape.GlobalTransform = new Transform3D(basis, (g0 + g1) / 2 + Vector3.Up * 1.5f);
    }

    private void BuildGate(Material wood)
    {
        var gate = new Node3D { Name = "Gate" };
        AddChild(gate);
        gate.Position = Terrain.OnGround(Layout.Gate.X, Layout.Gate.Z);
        // Two tall posts and two door leaves; ExitGate will swing the leaves open later.
        foreach (int s in new[] { -1, 1 })
        {
            AddBox(gate.Position + new Vector3(s * (Layout.GateWidth / 2 + 0.2f), 1.4f, 0), new Vector3(0.3f, 2.8f, 0.3f), Basis.Identity, wood);
            var leaf = new StaticBody3D { Name = s < 0 ? "LeafLeft" : "LeafRight" };
            gate.AddChild(leaf);
            leaf.Position = new Vector3(s * Layout.GateWidth / 2, 0, 0); // hinge at the post
            var w = Layout.GateWidth / 2;
            var leafMesh = new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(w, 2.2f, 0.12f) }, MaterialOverride = wood };
            leaf.AddChild(leafMesh);
            leafMesh.Position = new Vector3(-s * w / 2, 1.15f, 0);
            var col = new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(w, 2.6f, 0.3f) } };
            leaf.AddChild(col);
            col.Position = leafMesh.Position;
        }
    }

    // ------------------------------------------------------------------ camp buildings

    private void BuildCamp()
    {
        Place(ModelUtil.Spawn(Scenery + "Shed.glb", 4.2f, Fit.Height, "Cabin1"), Layout.Cabin1, 90, new Vector3(7.5f, 4, 5));
        Place(ModelUtil.Spawn(Scenery + "Shed.glb", 4.2f, Fit.Height, "Cabin2"), Layout.Cabin2, -90, new Vector3(7.5f, 4, 5));
        Place(ModelUtil.Spawn(Scenery + "Shed.glb", 4.2f, Fit.Height, "Cabin3"), Layout.Cabin3, 200, new Vector3(7.5f, 4, 5));
        Place(ModelUtil.Spawn(Scenery + "Bus.glb", 9f, Fit.Length, "Bus"), Layout.Bus, 25, new Vector3(2.6f, 3, 9));
        Place(ModelUtil.Spawn(Scenery + "Watchtower.glb", 11f, Fit.Height, "Watchtower"), Layout.Watchtower, 0, new Vector3(3.5f, 4, 3.5f));
        BuildCampfire();
    }

    /// <summary>Puts a model on the ground and gives it a simple box collider of the given size.</summary>
    private void Place(Node3D model, Vector3 at, float yaw, Vector3 collider)
    {
        AddChild(model);
        model.Position = Terrain.OnGround(at.X, at.Z) - Vector3.Up * 0.05f;
        model.RotationDegrees = new Vector3(0, yaw, 0);
        var shape = new CollisionShape3D { Shape = new BoxShape3D { Size = collider } };
        _obstacles.AddChild(shape);
        shape.GlobalTransform = new Transform3D(model.Basis, model.Position + Vector3.Up * collider.Y / 2);
    }

    private void BuildCampfire()
    {
        var at = Terrain.OnGround(Layout.Campfire.X, Layout.Campfire.Z);
        var log = new StandardMaterial3D { AlbedoColor = new Color(0.15f, 0.1f, 0.07f) };
        for (int i = 0; i < 5; i++)
        {
            var basis = new Basis(Vector3.Up, i * Mathf.Tau / 5) * new Basis(Vector3.Right, Mathf.DegToRad(70));
            AddCylinder(at + new Vector3(0, 0.25f, 0) + new Basis(Vector3.Up, i * Mathf.Tau / 5) * new Vector3(0, 0, 0.3f), 0.08f, 1.1f, basis, log);
        }
        var ember = new StandardMaterial3D
        {
            AlbedoColor = new Color(1f, 0.45f, 0.1f),
            EmissionEnabled = true,
            Emission = new Color(1f, 0.4f, 0.08f),
            EmissionEnergyMultiplier = 3f,
        };
        AddCylinder(at + Vector3.Up * 0.12f, 0.35f, 0.15f, Basis.Identity, ember);
        AddChild(new OmniLight3D
        {
            Name = "CampfireLight",
            Position = at + Vector3.Up * 1.0f,
            LightColor = new Color(1f, 0.55f, 0.25f),
            LightEnergy = 2.5f,
            OmniRange = 16f,
            ShadowEnabled = true,
        });
    }

    // ------------------------------------------------------------------ trees

    private void BuildTrees()
    {
        string[] pines = { Scenery + "Pine.glb", Generated + "PineA.glb", Generated + "PineB.glb", Generated + "PineC.glb" };
        var trees = new Node3D { Name = "Trees" };
        AddChild(trees);

        // Inside the fence: a scattered forest with paths and clearings kept open.
        ScatterTrees(trees, pines, 230, Layout.Half - 2, 4.5f, inside: true);
        // Outside: dense forest that hides the edge of the world.
        ScatterTrees(trees, pines, 650, Layout.WorldHalf - 4, 3.2f, inside: false);
    }

    private void ScatterTrees(Node3D parent, string[] pines, int count, float extent, float spacing, bool inside)
    {
        int placed = 0;
        for (int attempt = 0; attempt < count * 20 && placed < count; attempt++)
        {
            var p = new Vector2(_rng.RandfRange(-extent, extent), _rng.RandfRange(-extent, extent));
            bool isInside = Mathf.Max(Mathf.Abs(p.X), Mathf.Abs(p.Y)) < Layout.Half - 1.5f;
            if (inside != isInside) continue;
            if (!inside && Mathf.Max(Mathf.Abs(p.X), Mathf.Abs(p.Y)) < Layout.Half + 2f) continue;
            if (inside && Blocked(p)) continue;
            if (TooClose(p, spacing)) continue;

            bool dead = _rng.Randf() < 0.12f;
            var path = dead ? Generated + "DeadTree.glb" : pines[_rng.RandiRange(0, pines.Length - 1)];
            float height = dead ? _rng.RandfRange(5f, 7f) : _rng.RandfRange(8f, 13f);
            var tree = ModelUtil.Spawn(path, height, Fit.Height);
            parent.AddChild(tree);
            // Sink a little so slopes never show a gap under the trunk.
            tree.Position = Terrain.OnGround(p.X, p.Y) - Vector3.Up * 0.25f;
            tree.RotationDegrees = new Vector3(0, _rng.RandfRange(0, 360), 0);
            if (!inside) ModelUtil.SetShadows(tree, false);

            if (inside)
            {
                var trunk = new CollisionShape3D { Shape = new CylinderShape3D { Radius = 0.35f, Height = 4f } };
                _obstacles.AddChild(trunk);
                trunk.Position = tree.Position + Vector3.Up * 2f;
            }
            _trees.Add(p);
            placed++;
        }
    }

    private bool TooClose(Vector2 p, float spacing)
    {
        foreach (var t in _trees)
            if (t.DistanceSquaredTo(p) < spacing * spacing) return true;
        return false;
    }

    /// <summary>Places inside the fence that must stay free of trees.</summary>
    private static bool Blocked(Vector2 p)
    {
        if (p.DistanceTo(Layout.LakeCenter) < Layout.LakeRadius + 4) return true;
        if (Mathf.Abs(p.X) < 4.5f) return true; // path from the start to the gate
        if (p.DistanceTo(new Vector2(Layout.Campfire.X, Layout.Campfire.Z)) < 26) return true;
        foreach (var pad in Layout.Pads)
            if (p.DistanceTo(new Vector2(pad.X, pad.Y)) < pad.Z + 3) return true;
        if (p.DistanceTo(new Vector2(Layout.PlayerStart.X, Layout.PlayerStart.Z)) < 8) return true;
        return false;
    }

    // ------------------------------------------------------------------ helpers

    private void AddBox(Vector3 pos, Vector3 size, Basis basis, Material mat)
    {
        var m = new MeshInstance3D { Mesh = new BoxMesh { Size = size }, MaterialOverride = mat };
        AddChild(m);
        m.Transform = new Transform3D(basis, pos);
    }

    private void AddCylinder(Vector3 pos, float radius, float height, Basis basis, Material mat)
    {
        var m = new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = radius, BottomRadius = radius, Height = height }, MaterialOverride = mat };
        AddChild(m);
        m.Transform = new Transform3D(basis, pos);
    }
}
