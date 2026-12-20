using System.Linq;
using ForestCamp.Game;
using ForestCamp.Player;
using Godot;

namespace ForestCamp.Level;

/// <summary>
/// A flat test field: the stalker stands next to a 1.75 m person marker on a 1 m grid,
/// with height labels. Walk around them as the normal player.
/// Run: godot-mono --path . res://scenes/TestField.tscn
/// Tab switches between bright light and the game's night lighting. F is the flashlight.
/// </summary>
public partial class TestField : Node3D
{
    private WorldEnvironment _world;
    private Environment _bright, _night;
    private DirectionalLight3D _sun, _moon;
    private Label _info;
    private bool _isNight;

    public override void _Ready()
    {
        GameManager.SkipTitle = true;
        AddChild(new GameManager { Name = "GameManager" });

        _bright = new Environment
        {
            BackgroundMode = Environment.BGMode.Color,
            BackgroundColor = new Color(0.32f, 0.36f, 0.42f),
            AmbientLightSource = Environment.AmbientSource.Color,
            AmbientLightColor = new Color(0.75f, 0.78f, 0.85f),
            AmbientLightEnergy = 0.8f,
            TonemapMode = Environment.ToneMapper.Filmic,
        };
        _night = LevelBuilder.NightEnvironment();
        _world = new WorldEnvironment { Environment = _bright };
        AddChild(_world);
        _sun = new DirectionalLight3D { LightEnergy = 1.4f, ShadowEnabled = true, RotationDegrees = new Vector3(-45, 30, 0) };
        AddChild(_sun);
        _moon = LevelBuilder.NightMoon();
        _moon.Visible = false;
        AddChild(_moon);

        BuildGround();

        // The stalker, with a 1.75 m person marker beside it for scale.
        var stalker = new Node3D { Name = "AntlerHollow", Position = new Vector3(1.5f, 0, -6) };
        AddChild(stalker);
        var visual = Characters.MakeStalker();
        stalker.AddChild(visual);
        PlayLoop(visual);
        AddLabel(stalker, $"{Characters.AntlerHollow}\n{MeasuredHeight(visual):F2} m", 3.7f);

        var person = new Node3D { Name = "PersonMarker", Position = new Vector3(-1.5f, 0, -6) };
        AddChild(person);
        person.AddChild(new MeshInstance3D
        {
            Mesh = new CapsuleMesh { Radius = 0.25f, Height = 1.75f },
            Position = Vector3.Up * 0.875f,
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.3f, 0.55f, 0.9f) },
        });
        AddLabel(person, "a person\n1.75 m", 2.2f);

        var player = new PlayerController { Name = "Player" };
        AddChild(player);
        player.GlobalPosition = new Vector3(0, 0.05f, 4);
        player.LookTowards(new Vector3(0, 0, -6));

        var ui = new CanvasLayer();
        AddChild(ui);
        _info = new Label { Position = new Vector2(20, 16) };
        _info.AddThemeFontSizeOverride("font_size", 18);
        _info.AddThemeColorOverride("font_shadow_color", Colors.Black);
        ui.AddChild(_info);
        UpdateInfo();
    }

    private void AddLabel(Node3D on, string text, float height) =>
        on.AddChild(new Label3D
        {
            Text = text,
            Position = Vector3.Up * height,
            FontSize = 48,
            PixelSize = 0.004f,
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
            Modulate = new Color(1, 0.95f, 0.8f),
            OutlineSize = 8,
        });

    private void BuildGround()
    {
        var body = new StaticBody3D { Name = "Ground" };
        AddChild(body);
        body.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(100, 1, 100) }, Position = Vector3.Down * 0.5f });
        // A 1 m grid painted on the ground to judge sizes.
        var grid = new Shader
        {
            Code = @"shader_type spatial;
render_mode cull_disabled;
void fragment() {
    vec3 w = (INV_VIEW_MATRIX * vec4(VERTEX, 1.0)).xyz;
    vec2 f = abs(fract(w.xz + 0.5) - 0.5) / fwidth(w.xz);
    float line = 1.0 - clamp(min(f.x, f.y), 0.0, 1.0);
    ALBEDO = mix(vec3(0.20, 0.24, 0.18), vec3(0.55, 0.6, 0.5), line);
    ROUGHNESS = 1.0;
}"
        };
        body.AddChild(new MeshInstance3D { Mesh = new PlaneMesh { Size = new Vector2(100, 100) }, MaterialOverride = new ShaderMaterial { Shader = grid } });
    }

    /// <summary>Plays the animation that drives the most of this model's bones, on a loop.</summary>
    private static void PlayLoop(Node3D visual)
    {
        foreach (var ap in ModelUtil.FindAll<AnimationPlayer>(visual))
        {
            var root = ap.GetNodeOrNull(ap.RootNode);
            string best = null;
            int bestLive = 0;
            foreach (var name in ap.GetAnimationList().Where(a => a != "RESET"))
            {
                var anim = ap.GetAnimation(name);
                int live = Enumerable.Range(0, anim.GetTrackCount())
                    .Count(t => root?.GetNodeOrNull(new NodePath(anim.TrackGetPath(t).GetConcatenatedNames())) != null);
                if (live > bestLive) { bestLive = live; best = name; }
            }
            if (best == null) continue;
            ap.GetAnimation(best).LoopMode = Animation.LoopModeEnum.Linear;
            ap.Play(best);
        }
    }

    /// <summary>Height to the top of the head (ignoring hair and helper bones), or of the mesh for rigid models.</summary>
    private static float MeasuredHeight(Node3D visual)
    {
        float baseY = visual.GetParent<Node3D>().GlobalPosition.Y, top = 0;
        foreach (var mi in ModelUtil.FindAll<MeshInstance3D>(visual))
        {
            if (mi.Skin != null && mi.GetParent() is Skeleton3D sk)
                for (int i = 0; i < sk.GetBoneCount(); i++)
                {
                    string bn = sk.GetBoneName(i).ToString().ToLowerInvariant();
                    if (bn.Contains("effect") || bn.Contains("ponytail") || bn.Contains("hair") || bn.Contains("tail") || bn.Contains("horn")) continue;
                    top = Mathf.Max(top, (sk.GlobalTransform * sk.GetBoneGlobalRest(i)).Origin.Y - baseY);
                }
            else top = Mathf.Max(top, (mi.GlobalTransform * mi.Mesh.GetAabb()).End.Y - baseY);
        }
        return top;
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is InputEventKey { Pressed: true, Echo: false, PhysicalKeycode: Key.Tab })
        {
            _isNight = !_isNight;
            _world.Environment = _isNight ? _night : _bright;
            _sun.Visible = !_isNight;
            _moon.Visible = _isNight;
            UpdateInfo();
        }
    }

    private void UpdateInfo() =>
        _info.Text = $"TEST FIELD ({(_isNight ? "night lighting" : "bright light")})   WASD move · Shift sprint · C crouch · F flashlight · Tab light · Esc pause · Cmd+Q quit\n" +
                     "Grid lines are 1 m apart. Your eyes are at 1.65 m.";
}
