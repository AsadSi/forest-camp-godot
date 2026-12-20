using System.Linq;
using ForestCamp.Audio;
using ForestCamp.Player;
using Godot;

namespace ForestCamp.Game;

public enum PickupKind { Key, Battery }

/// <summary>A glowing key or a spare battery. Walk into it to take it.</summary>
public partial class Pickup : Area3D
{
    public PickupKind Kind;
    /// <summary>For keys: where it is, used by the friend's hints ("Cabin", "Pier", "Bus", "Watchtower").</summary>
    public string Landmark = "";

    private Node3D _visual;
    private float _t;
    private bool _collected;

    public static Pickup Create(PickupKind kind, Vector3 at, string landmark = "")
    {
        var p = new Pickup { Kind = kind, Landmark = landmark, Name = kind + landmark };
        p.Position = at;
        return p;
    }

    public override void _Ready()
    {
        AddToGroup(Kind == PickupKind.Key ? "keys" : "batteries");
        Monitoring = true;
        AddChild(new CollisionShape3D { Shape = new SphereShape3D { Radius = 1.1f }, Position = Vector3.Up * 0.6f });
        _visual = Kind == PickupKind.Key ? BuildKey() : BuildBattery();
        AddChild(_visual);
        _visual.Position = Vector3.Up * 0.6f;
        BodyEntered += OnBody;
        _t = (float)GD.RandRange(0, 6);
    }

    public override void _Process(double delta)
    {
        _t += (float)delta;
        _visual.Rotation = new Vector3(0, _t * 1.4f, 0);
        _visual.Position = Vector3.Up * (0.6f + Mathf.Sin(_t * 2) * 0.06f);
    }

    private void OnBody(Node3D body)
    {
        if (_collected || body is not PlayerController player || GameManager.Instance?.State != GameState.Playing) return;
        if (Kind == PickupKind.Battery && (player.Flashlight == null || player.Flashlight.Battery > 0.98f)) return;
        _collected = true;
        SetDeferred(Area3D.PropertyName.Monitoring, false);
        if (Kind == PickupKind.Key)
        {
            Sfx.Play(SoundSynth.KeyChime, -4);
            var left = GetTree().GetNodesInGroup("keys").OfType<Pickup>().Where(k => k != this && !k._collected).Select(k => Where(k.Landmark));
            GameManager.Instance.CollectKey(string.Join(", ", left));
        }
        else
        {
            player.Flashlight.Recharge();
            Sfx.Play(SoundSynth.Click, -6);
            GameManager.Instance.Say(null, "Fresh battery.");
        }
        QueueFree();
    }

    /// <summary>A short "where" for a key's landmark.</summary>
    public static string Where(string landmark) => landmark switch
    {
        "Cabin" => "a cabin porch",
        "Pier" => "the end of the pier",
        "Bus" => "the old bus",
        "Watchtower" => "the top of the watchtower",
        _ => "somewhere close",
    };

    private static Node3D BuildKey()
    {
        var gold = new StandardMaterial3D
        {
            AlbedoColor = new Color(1f, 0.8f, 0.3f),
            Metallic = 0.8f,
            Roughness = 0.3f,
            EmissionEnabled = true,
            Emission = new Color(1f, 0.7f, 0.2f),
            EmissionEnergyMultiplier = 1.6f,
        };
        var key = new Node3D { Name = "KeyMesh" };
        key.AddChild(new MeshInstance3D { Mesh = new TorusMesh { InnerRadius = 0.06f, OuterRadius = 0.14f }, MaterialOverride = gold, RotationDegrees = new Vector3(90, 0, 0), Position = Vector3.Up * 0.2f });
        key.AddChild(new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.03f, BottomRadius = 0.03f, Height = 0.38f }, MaterialOverride = gold, Position = Vector3.Down * 0.08f });
        key.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.1f, 0.05f, 0.04f) }, MaterialOverride = gold, Position = new Vector3(0.05f, -0.2f, 0) });
        key.AddChild(new OmniLight3D { LightColor = new Color(1f, 0.75f, 0.35f), LightEnergy = 1.2f, OmniRange = 3.5f });
        return key;
    }

    private static Node3D BuildBattery()
    {
        var body = new StandardMaterial3D { AlbedoColor = new Color(0.15f, 0.5f, 0.2f), EmissionEnabled = true, Emission = new Color(0.2f, 0.9f, 0.3f), EmissionEnergyMultiplier = 0.5f };
        var cap = new StandardMaterial3D { AlbedoColor = new Color(0.8f, 0.8f, 0.8f), Metallic = 0.9f, Roughness = 0.3f };
        var b = new Node3D { Name = "BatteryMesh" };
        b.AddChild(new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.06f, BottomRadius = 0.06f, Height = 0.22f }, MaterialOverride = body });
        b.AddChild(new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.025f, BottomRadius = 0.025f, Height = 0.03f }, MaterialOverride = cap, Position = Vector3.Up * 0.125f });
        b.AddChild(new OmniLight3D { LightColor = new Color(0.3f, 1f, 0.4f), LightEnergy = 0.5f, OmniRange = 2f });
        return b;
    }
}
