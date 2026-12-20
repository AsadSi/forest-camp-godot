using System;
using System.Collections.Generic;
using ForestCamp.Audio;
using ForestCamp.Creatures;
using ForestCamp.Game;
using ForestCamp.Player;
using ForestCamp.UI;
using Godot;
using Environment = Godot.Environment;

namespace ForestCamp.Level;

/// <summary>Builds and connects the whole camp when the game starts.</summary>
public partial class LevelBuilder : Node3D
{
    private const string Scenery = "res://assets/models/scenery/";
    private const string CreaturesPath = "res://assets/models/creatures/";
    private const string Generated = "res://assets/models/generated/";
    private const float TowerScale = 0.075f;
    private const float TowerFloorLocal = 143.4f; // top of the cabin floor slab (measured: floor 141.7–143.3, roof underside 172.1)

    private readonly RandomNumberGenerator _rng = new() { Seed = 1234 };
    private readonly List<Vector2> _trees = new();
    private readonly List<CollisionShape3D> _doorBakeColliders = new();
    private readonly Node3D[] _cabins = new Node3D[3];
    private readonly Door[] _cabinDoors = new Door[3];
    private StaticBody3D _obstacles;
    private Node3D _pier;
    private Vector3 _towerOrigin;
    private float _towerFloorTop;
    private float _crackTimer = 9f;

    public const float PierDeckAboveWater = 0.12f;

    public PlayerController Player { get; private set; }
    public ExitGate Gate { get; private set; }
    public NavigationRegion3D Navigation { get; private set; }
    public Ladder TowerLadder { get; private set; }
    public List<Creature> Creatures { get; } = new();

    public override void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        GameManager.SkipTitle = Array.IndexOf(args, "--selftest") >= 0 || Array.IndexOf(args, "--autoplay") >= 0 || Array.Exists(args, a => a.StartsWith("--screenshot="));

        // GameManager must exist before anything that subscribes to it enters the tree.
        AddChild(new GameManager { Name = "GameManager" });
        BuildEnvironment();
        AddChild(new Terrain());
        _obstacles = new StaticBody3D { Name = "Obstacles" };
        AddChild(_obstacles);

        BuildWater();
        BuildFence();
        BuildCabins();
        BuildBus();
        BuildWatchtower();
        BuildPier();
        BuildCampfire();
        PlacePickups();
        BuildTrees();
        BuildNavigation();

        Player = new PlayerController { Name = "Player" };
        AddChild(Player);
        Player.GlobalPosition = Terrain.OnGround(Layout.PlayerStart.X, Layout.PlayerStart.Z) + Vector3.Up * 0.1f;
        Player.LookTowards(new Vector3(0, 0, 0));

        AddCreatures();
        AddCompanion();
        AddChild(new GameUI { Name = "GameUI" });
        BuildAudio();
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

    // ------------------------------------------------------------------ lake and pier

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
    }

    private const float PierLength = 14f;
    /// <summary>Where the bank reaches the pier deck (for tests).</summary>
    public float PierShoreX { get; private set; }

    private void BuildPier()
    {
        _pier = ModelUtil.Spawn(Scenery + "Pier.glb", PierLength, Fit.Length, "Pier");
        AddChild(_pier);
        float deckTarget = Layout.WaterLevel + PierDeckAboveWater;

        // Anchor the shore end where the bank reaches deck height, and let it rest a little on land,
        // so you can walk straight from the grass onto the planks.
        float shoreX = Layout.LakeCenter.X;
        while (shoreX < Layout.LakeCenter.X + Layout.LakeRadius + 10 &&
               Terrain.SampleHeight(shoreX, Layout.LakeCenter.Y) < deckTarget) shoreX += 0.1f;
        float landEnd = shoreX + 1.2f;
        _pier.Position = new Vector3(landEnd - PierLength / 2, 0, Layout.LakeCenter.Y);
        _pier.RotationDegrees = new Vector3(0, 90, 0);
        PierShoreX = shoreX;

        // Cube.001 is the upper deck. Align its actual triangles rather than guessing a model offset.
        float lakeEnd = landEnd - PierLength;
        foreach (var mi in ModelUtil.FindAll<MeshInstance3D>(_pier))
        {
            if (!mi.Name.ToString().Replace(".", "_").StartsWith("Cube_001")) continue;
            var deck = ModelUtil.WorldBounds(mi);
            // Height from the deck's top, and its east (shore) end exactly at landEnd.
            _pier.GlobalPosition += new Vector3(landEnd - deck.End.X, deckTarget - deck.End.Y, 0);
            lakeEnd = deck.Position.X + (landEnd - deck.End.X);
            break;
        }
        ModelUtil.AddTrimeshCollision(_pier, _obstacles);

        var end = new Vector3(lakeEnd + 1.0f, deckTarget + 0.02f, Layout.LakeCenter.Y);
        AddPickup(Pickup.Create(PickupKind.Key, end, "Pier"));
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
                if (side == 0 && Mathf.Abs(mid.X) < Layout.GateWidth / 2 + 0.5f) continue;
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

        var shape = new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(0.3f, 3f, dir.Length()) } };
        _obstacles.AddChild(shape);
        shape.GlobalTransform = new Transform3D(basis, (g0 + g1) / 2 + Vector3.Up * 1.5f);
    }

    private void BuildGate(Material wood)
    {
        Gate = new ExitGate { Name = "Gate" };
        Gate.Position = Terrain.OnGround(Layout.Gate.X, Layout.Gate.Z);
        foreach (int s in new[] { -1, 1 })
        {
            AddBox(Gate.Position + new Vector3(s * (Layout.GateWidth / 2 + 0.2f), 1.4f, 0), new Vector3(0.3f, 2.8f, 0.3f), Basis.Identity, wood);
            var leaf = new StaticBody3D { Name = s < 0 ? "LeafLeft" : "LeafRight" };
            Gate.AddChild(leaf);
            leaf.Position = new Vector3(s * Layout.GateWidth / 2, 0, 0);
            float w = Layout.GateWidth / 2;
            var leafMesh = new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(w, 2.2f, 0.12f) }, MaterialOverride = wood };
            leaf.AddChild(leafMesh);
            leafMesh.Position = new Vector3(-s * w / 2, 1.15f, 0);
            var col = new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(w, 2.6f, 0.3f) } };
            leaf.AddChild(col);
            col.Position = leafMesh.Position;
        }
        AddChild(Gate); // ExitGate._Ready expects both leaves and GameManager to exist.
    }

    // ------------------------------------------------------------------ camp buildings

    private void BuildCabins()
    {
        var positions = new[] { Layout.Cabin1, Layout.Cabin2, Layout.Cabin3 };
        var yaws = new[] { 90f, -90f, 200f };
        for (int i = 0; i < positions.Length; i++)
        {
            var cabin = ModelUtil.Spawn(Scenery + "Shed.glb", 4.2f, Fit.Height, $"Cabin{i + 1}");
            AddChild(cabin);
            cabin.Position = Terrain.OnGround(positions[i].X, positions[i].Z) - Vector3.Up * 0.05f;
            cabin.RotationDegrees = new Vector3(0, yaws[i], 0);
            _cabins[i] = cabin;

            MeshInstance3D doorMesh = null, handle = null;
            foreach (var mi in ModelUtil.FindAll<MeshInstance3D>(cabin))
            {
                if (mi.Name == "Door_Exterior4_0") doorMesh = mi;
                else if (mi.Name == "DoorHandle_Exterior4_0") handle = mi;
            }
            if (doorMesh != null)
            {
                var door = Door.FromMeshes(cabin, doorMesh, handle);
                _cabinDoors[i] = door;
                ModelUtil.AddTrimeshCollision(cabin, _obstacles, mi => mi != doorMesh && mi != handle);

                // A closed static proxy is baked into navigation, then removed for the player.
                var blocker = new CollisionShape3D { Shape = doorMesh.Mesh.CreateTrimeshShape() };
                if (blocker.Shape is ConcavePolygonShape3D concave) concave.BackfaceCollision = true;
                _obstacles.AddChild(blocker);
                blocker.GlobalTransform = doorMesh.GlobalTransform;
                _doorBakeColliders.Add(blocker);
            }
            else
            {
                GD.PushError($"{cabin.Name}: door mesh was not found");
                ModelUtil.AddTrimeshCollision(cabin, _obstacles);
            }
        }
    }

    private void BuildBus()
    {
        var bus = ModelUtil.Spawn(Scenery + "Bus.glb", 9f, Fit.Length, "Bus");
        AddChild(bus);
        bus.Position = Terrain.OnGround(Layout.Bus.X, Layout.Bus.Z) - Vector3.Up * 0.05f;
        bus.RotationDegrees = new Vector3(0, 25, 0);
        // One box around the body: the exact triangles snag the player on bumpers and wheels.
        var box = ModelUtil.LocalBounds(bus);
        var shape = new CollisionShape3D { Name = "BusBox", Shape = new BoxShape3D { Size = box.Size } };
        _obstacles.AddChild(shape);
        shape.GlobalTransform = new Transform3D(bus.GlobalBasis, bus.ToGlobal(box.GetCenter()));

        var key = bus.GlobalPosition + bus.Basis * new Vector3(0, 0, 5.2f);
        key = Terrain.OnGround(key.X, key.Z) + Vector3.Up * 0.03f;
        AddPickup(Pickup.Create(PickupKind.Key, key, "Bus"));
    }

    private void BuildWatchtower()
    {
        var tower = ModelUtil.SpawnScaled(Scenery + "Watchtower.glb", TowerScale, "Watchtower");
        AddChild(tower);
        _towerOrigin = Terrain.OnGround(Layout.Watchtower.X, Layout.Watchtower.Z);
        tower.GlobalPosition = _towerOrigin;
        ModelUtil.AddTrimeshCollision(tower, _obstacles);

        _towerFloorTop = _towerOrigin.Y + TowerFloorLocal * TowerScale;
        AddSolidBox(new Vector3(_towerOrigin.X, _towerFloorTop - 0.1f, _towerOrigin.Z),
            new Vector3(36 * TowerScale, 0.2f, 36 * TowerScale), Basis.Identity);

        // Four invisible safety walls around the small cabin floor.
        const float wallHeight = 2f;
        float edge = 18 * TowerScale;
        foreach (int sign in new[] { -1, 1 })
        {
            AddSolidBox(_towerOrigin + new Vector3(sign * edge, _towerFloorTop - _towerOrigin.Y + wallHeight / 2, 0),
                new Vector3(0.08f, wallHeight, edge * 2), Basis.Identity);
            AddSolidBox(_towerOrigin + new Vector3(0, _towerFloorTop - _towerOrigin.Y + wallHeight / 2, sign * edge),
                new Vector3(edge * 2, wallHeight, 0.08f), Basis.Identity);
        }

        TowerLadder = new Ladder
        {
            Name = "WatchtowerLadder",
            Bottom = TowerPoint(11, 0, 6),
            Hatch = TowerPoint(11, TowerFloorLocal, -9),
            TopExit = TowerPoint(-6, TowerFloorLocal, 6),
        };
        AddChild(TowerLadder);
        AddPickup(Pickup.Create(PickupKind.Key, TowerPoint(-6, TowerFloorLocal, -6) + Vector3.Up * 0.02f, "Watchtower"));
    }

    private Vector3 TowerPoint(float x, float y, float z) =>
        _towerOrigin + new Vector3(x * TowerScale, y * TowerScale, z * TowerScale);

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

    // ------------------------------------------------------------------ pickups

    private void PlacePickups()
    {
        if (_cabinDoors[0] != null)
        {
            var cabin = _cabins[0];
            var door = _cabinDoors[0].DoorCenter;
            var outward = door - cabin.GlobalPosition;
            outward.Y = 0;
            outward = outward.Normalized();
            var at = door + outward * 0.85f;
            at.Y = cabin.GlobalPosition.Y + 0.19f;
            AddPickup(Pickup.Create(PickupKind.Key, at, "Cabin"));
        }
        else AddPickup(Pickup.Create(PickupKind.Key, Terrain.OnGround(-10, -5), "Cabin"));

        for (int i = 0; i < _cabins.Length; i++)
            AddPickup(Pickup.Create(PickupKind.Battery, _cabins[i].GlobalPosition + Vector3.Up * 0.5f));
        AddPickup(Pickup.Create(PickupKind.Battery, Terrain.OnGround(1.4f, 4.6f) + Vector3.Up * 0.03f));
    }

    private void AddPickup(Pickup pickup) => AddChild(pickup);

    // ------------------------------------------------------------------ runtime navigation

    private void BuildNavigation()
    {
        var mesh = new NavigationMesh
        {
            CellSize = 0.25f,
            CellHeight = 0.25f,
            AgentRadius = 0.4f,
            AgentHeight = 2f,
            AgentMaxClimb = 0.5f,
            AgentMaxSlope = 45f,
            GeometryParsedGeometryType = NavigationMesh.ParsedGeometryType.StaticColliders,
            GeometrySourceGeometryMode = NavigationMesh.SourceGeometryMode.RootNodeChildren,
            FilterBakingAabb = new Aabb(new Vector3(-Layout.Half - 2, -15, -Layout.Half - 2),
                new Vector3((Layout.Half + 2) * 2, 40, (Layout.Half + 2) * 2)),
        };

        var lake = new Vector3[48];
        for (int i = 0; i < lake.Length; i++)
        {
            float a = i * Mathf.Tau / lake.Length;
            lake[i] = new Vector3(Layout.LakeCenter.X + Mathf.Cos(a) * (Layout.LakeRadius + 0.8f), 0,
                Layout.LakeCenter.Y + Mathf.Sin(a) * (Layout.LakeRadius + 0.8f));
        }
        Navigation = new NavigationRegion3D { Name = "Navigation", NavigationMesh = mesh };
        AddChild(Navigation);
        var source = new NavigationMeshSourceGeometryData3D();
        NavigationServer3D.ParseSourceGeometryData(mesh, source, this);
        source.AddProjectedObstruction(lake, Layout.WaterLevel - 1f, 8f, true);
        NavigationServer3D.BakeFromSourceGeometryData(mesh, source);
        Navigation.NavigationMesh = mesh;
        foreach (var blocker in _doorBakeColliders) blocker.QueueFree();
        _doorBakeColliders.Clear();
        GD.Print($"Navigation baked: {mesh.GetPolygonCount()} polygons");
    }

    // ------------------------------------------------------------------ creatures and friend

    private void AddCreatures()
    {
        var shore = new List<Vector3>();
        for (int i = 0; i < 12; i++)
        {
            float a = i * Mathf.Tau / 12;
            float x = Layout.LakeCenter.X + Mathf.Cos(a) * 23f;
            float z = Layout.LakeCenter.Y + Mathf.Sin(a) * 23f;
            shore.Add(Terrain.OnGround(x, z));
        }

        AddCreature(new CreatureSpec
        {
            Name = "The Dead Camper",
            Voice = () => SoundSynth.Drone,
            WakeAtKeys = 0,
            Spawn = Ground(-5, -38),
            Route = new[] { Ground(-5, -38), Ground(-24, -24), Ground(4, -20), Ground(20, 4), Ground(-4, 18) },
            Patrol = 1.25f,
            Investigate = 2.2f,
            Chase = 3.65f,
            SpeedPerKey = 0.08f,
            SightRange = 20,
        }, "res://assets/LocalOnly/Zombie/Zombie.fbx", 1.9f, new Color(0.55f, 0.6f, 0.55f), true,
           m => ModelUtil.KeepMeshes(m, "lpMale_zombie_B", "acc_men_hair_brown"));

        AddCreature(new CreatureSpec
        {
            Name = "The Drowned",
            Voice = () => SoundSynth.Gurgle,
            WakeAtKeys = 1,
            WakeMessage = "Something is climbing out of the lake.",
            Spawn = shore[0],
            Route = shore.ToArray(),
            EmergePoints = shore.ToArray(),
            TerritoryCenter = new Vector3(Layout.LakeCenter.X, Layout.WaterLevel, Layout.LakeCenter.Y),
            TerritoryRadius = 31f,
            Rises = true,
            RiseTime = 3.5f,
            Patrol = 1.1f,
            Investigate = 1.9f,
            Chase = 3.2f,
            SpeedPerKey = 0.06f,
            SightRange = 19,
            Step = () => SoundSynth.WetStep,
            StepStride = 1.4f,
        }, CreaturesPath + "MissGalaxy.glb", 1.9f, new Color(0.45f, 0.55f, 0.6f));

        AddCreature(new CreatureSpec
        {
            Name = "The Watcher",
            Voice = () => SoundSynth.Drone,
            WakeAtKeys = 2,
            WakeMessage = "Someone is standing between the trees.",
            Spawn = Ground(25, -23),
            Route = new[] { Ground(25, -23), Ground(30, 2), Ground(12, 30), Ground(-8, 24), Ground(-26, -4) },
            Ambush = true,
            AmbushRange = 7.5f,
            Patrol = 0.8f,
            Investigate = 1.8f,
            Chase = 4.0f,
            SpeedPerKey = 0.08f,
            SightRange = 24,
        }, CreaturesPath + "AnimeGirl.glb", 1.75f, new Color(0.26f, 0.26f, 0.3f));

        AddCreature(new CreatureSpec
        {
            Name = "Antler Hollow",
            WakeAtKeys = 3,
            WakeMessage = "Wood cracks deep in the forest.",
            Spawn = Ground(-26, 40),
            Route = new[] { Ground(-26, 40), Ground(-8, 32), Ground(22, 34), Ground(30, -12), Ground(2, -30) },
            FreezesWhenLit = true,
            Jerky = true,
            EyeHeight = 2.8f,
            Patrol = 1.0f,
            Investigate = 1.8f,
            Chase = 2.7f,
            SpeedPerKey = 0.05f,
            SightRange = 25,
            Step = () => SoundSynth.BoneClick(0),
        }, Generated + "AntlerHollow.glb", 3.2f, Colors.White);
    }

    private void AddCreature(CreatureSpec spec, string modelPath, float height, Color tint, bool allowFallback = false, System.Action<Node3D> prepare = null)
    {
        Node3D visual;
        // The zombie is local-only (licence); without it a simple built-in figure stands in.
        if (ModelUtil.Exists(modelPath)) visual = ModelUtil.Spawn(modelPath, height, Fit.Height, null, prepare);
        else if (allowFallback) visual = FallbackZombie();
        else return;
        if (tint != Colors.White) ModelUtil.Tint(visual, tint);
        if (spec.Name == "The Watcher") LowerArms(visual);

        var creature = new Creature { Name = spec.Name.Replace(" ", ""), Spec = spec, Visual = visual, Position = spec.Spawn };
        creature.AddChild(visual);
        AddChild(creature);
        Creatures.Add(creature);
    }

    private static Node3D FallbackZombie()
    {
        var root = new Node3D { Name = "ZombieFallback" };
        var mat = new StandardMaterial3D { AlbedoColor = new Color(0.12f, 0.16f, 0.12f), Roughness = 1f };
        root.AddChild(new MeshInstance3D { Mesh = new CapsuleMesh { Radius = 0.34f, Height = 1.45f }, MaterialOverride = mat, Position = Vector3.Up * 0.82f });
        root.AddChild(new MeshInstance3D { Mesh = new SphereMesh { Radius = 0.27f, Height = 0.54f }, MaterialOverride = mat, Position = Vector3.Up * 1.67f });
        foreach (int sign in new[] { -1, 1 })
            root.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.16f, 0.85f, 0.16f) }, MaterialOverride = mat, Position = new Vector3(sign * 0.42f, 1.05f, 0.12f), RotationDegrees = new Vector3(25, 0, sign * 8) });
        return root;
    }

    private static void LowerArms(Node3D visual)
    {
        foreach (var skeleton in ModelUtil.FindAll<Skeleton3D>(visual))
        {
            int left = skeleton.FindBone("Left arm");
            int right = skeleton.FindBone("Right arm");
            if (left >= 0) skeleton.SetBonePoseRotation(left, new Quaternion(Vector3.Forward, Mathf.DegToRad(-70)));
            if (right >= 0) skeleton.SetBonePoseRotation(right, new Quaternion(Vector3.Forward, Mathf.DegToRad(70)));
        }
    }

    private void AddCompanion()
    {
        // Alleyana's own model is local-only (licence). Without it the anime girl stands in.
        const string own = "res://assets/LocalOnly/Alleyana/Alleyana.fbx";
        Node3D visual;
        if (ModelUtil.Exists(own)) visual = ModelUtil.Spawn(own, 1.7f, Fit.Height, "AlleyanaModel");
        else
        {
            visual = ModelUtil.Spawn(CreaturesPath + "AnimeGirl.glb", 1.7f, Fit.Height, "AlleyanaModel");
            LowerArms(visual);
        }
        var companion = new Companion { Name = Companion.FriendName, Visual = visual };
        companion.AddChild(visual);
        companion.Position = Ground(2.2f, 54f);
        AddChild(companion);
    }

    private static Vector3 Ground(float x, float z) => Terrain.OnGround(x, z) + Vector3.Up * 0.02f;

    // ------------------------------------------------------------------ trees and sound

    private void BuildTrees()
    {
        string[] pines = { Scenery + "Pine.glb", Generated + "PineA.glb", Generated + "PineB.glb", Generated + "PineC.glb" };
        var trees = new Node3D { Name = "Trees" };
        AddChild(trees);
        ScatterTrees(trees, pines, 230, Layout.Half - 2, 4.5f, inside: true);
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

    private static bool Blocked(Vector2 p)
    {
        if (p.DistanceTo(Layout.LakeCenter) < Layout.LakeRadius + 4) return true;
        if (Mathf.Abs(p.X) < 4.5f) return true;
        if (p.DistanceTo(new Vector2(Layout.Campfire.X, Layout.Campfire.Z)) < 26) return true;
        foreach (var pad in Layout.Pads)
            if (p.DistanceTo(new Vector2(pad.X, pad.Y)) < pad.Z + 3) return true;
        if (p.DistanceTo(new Vector2(Layout.PlayerStart.X, Layout.PlayerStart.Z)) < 8) return true;
        return false;
    }

    private void BuildAudio()
    {
        var wind = new AudioStreamPlayer
        {
            Name = "Wind",
            Stream = SoundSynth.Wind,
            VolumeDb = -14,
            ProcessMode = ProcessModeEnum.Always,
        };
        AddChild(wind);
        wind.Play();
    }

    public override void _Process(double delta)
    {
        if (GameManager.Instance?.State != GameState.Playing || Player == null) return;
        _crackTimer -= (float)delta;
        if (_crackTimer > 0) return;
        _crackTimer = _rng.RandfRange(8, 18);
        float angle = _rng.RandfRange(0, Mathf.Tau);
        var at = Player.GlobalPosition + new Vector3(Mathf.Cos(angle), 0.4f, Mathf.Sin(angle)) * _rng.RandfRange(24, 42);
        Sfx.PlayAt(SoundSynth.Crack(_rng.RandiRange(0, 2)), at, -10, _rng.RandfRange(0.75f, 1.1f), 65);
    }

    // ------------------------------------------------------------------ collision and mesh helpers

    private void AddSolidBox(Vector3 pos, Vector3 size, Basis basis)
    {
        var shape = new CollisionShape3D { Shape = new BoxShape3D { Size = size } };
        _obstacles.AddChild(shape);
        shape.GlobalTransform = new Transform3D(basis, pos);
    }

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
