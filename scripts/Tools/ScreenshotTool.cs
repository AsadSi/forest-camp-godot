using System.Collections.Generic;
using System.Linq;
using ForestCamp.Creatures;
using ForestCamp.Game;
using ForestCamp.Level;
using ForestCamp.UI;
using Godot;

namespace ForestCamp.Tools;

/// <summary>
/// Dev helper: run with "-- --screenshot=path.png" to save one frame and quit.
/// Optional: --shot-delay=60, --cam=x,y,z,tx,ty,tz, --shot-keys=N,
/// --shot-mode=title|cabin|tower|companion|dock|win|lost, or --shot-focus=creature-name.
/// </summary>
public partial class ScreenshotTool : Node
{
    private string _path;
    private int _framesLeft = 30;
    private int _modeAt;
    private float[] _cam;
    private string _mode = "";
    private string _focus = "";
    private int _keys;
    private Vector3 _cabinCameraAt;
    private Vector3 _cabinCameraTarget;

    public override void _Ready()
    {
        ProcessMode = ProcessModeEnum.Always; // title and pause screens must not stop the capture timer
        foreach (var arg in OS.GetCmdlineUserArgs())
        {
            if (arg.StartsWith("--screenshot=")) _path = arg["--screenshot=".Length..];
            else if (arg.StartsWith("--shot-delay=")) _framesLeft = arg["--shot-delay=".Length..].ToInt();
            else if (arg.StartsWith("--cam=")) _cam = arg["--cam=".Length..].SplitFloats(",");
            else if (arg.StartsWith("--shot-mode=")) _mode = arg["--shot-mode=".Length..];
            else if (arg.StartsWith("--shot-focus=")) _focus = arg["--shot-focus=".Length..];
            else if (arg.StartsWith("--shot-keys=")) _keys = arg["--shot-keys=".Length..].ToInt();
        }
        if (_path == null) QueueFree();
        _modeAt = _mode == "cabin" ? System.Math.Min(20, _framesLeft) : System.Math.Max(1, _framesLeft - 10);
    }

    public override void _Process(double delta)
    {
        if (_framesLeft == _modeAt) SetupMode();
        if (_framesLeft == 5) SetupCamera();
        if (--_framesLeft > 0) return;
        var img = GetViewport().GetTexture().GetImage();
        var err = img.SavePng(_path);
        var ui = GetTree().CurrentScene.GetNodeOrNull<GameUI>("GameUI");
        GD.Print($"Screenshot saved to {_path} ({err}); state={GameManager.Instance?.State}, endVisible={ui?.EndScreenVisible}");
        GetTree().Quit();
    }

    private void SetupMode()
    {
        var gm = GameManager.Instance;
        if (gm == null) return;
        if (gm.State != GameState.Playing && _mode != "title") gm.StartGame();
        for (int i = 0; i < _keys; i++) gm.CollectKey();

        var level = GetTree().CurrentScene as LevelBuilder;
        switch (_mode)
        {
            case "title":
                gm.ShowTitle();
                break;
            case "cabin":
                var door = GetTree().GetNodesInGroup("doors").OfType<Door>().FirstOrDefault();
                if (door != null)
                {
                    _cabinCameraTarget = door.DoorCenter;
                    var outward = _cabinCameraTarget - door.GetParent<Node3D>().GlobalPosition;
                    outward.Y = 0;
                    outward = outward.Normalized();
                    var side = new Vector3(-outward.Z, 0, outward.X);
                    _cabinCameraAt = _cabinCameraTarget + outward * 3.5f + side * 2.5f + Vector3.Up * 0.9f;
                    door.Toggle();
                }
                break;
            case "tower":
                break; // SetupCamera places a low interior camera below the roof.
            case "lineup":
                Lineup(level);
                break;
            case "win":
                gm.Win();
                break;
            case "lost":
                var creature = level?.Creatures.FirstOrDefault();
                if (creature != null) gm.Lose(creature.Spec.Name, creature);
                break;
        }
    }

    /// <summary>
    /// Stands every creature, Alleyana and a 1.75 m player marker in a row at the start clearing,
    /// facing the camera, and prints each one's height (top of its highest bone or mesh).
    /// Use with --cam=0,1.2,52,0,1.2,40 to see them.
    /// </summary>
    private void Lineup(LevelBuilder level)
    {
        if (level == null) return;
        var cast = new List<Node3D>();
        var marker = new Node3D { Name = "PlayerMarker" };
        marker.AddChild(new MeshInstance3D { Mesh = new CapsuleMesh { Radius = 0.3f, Height = 1.75f }, Position = Vector3.Up * 0.875f,
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.3f, 0.6f, 1f), EmissionEnabled = true, Emission = new Color(0.1f, 0.2f, 0.4f) } });
        level.AddChild(marker);
        cast.Add(marker);
        if (level.GetNodeOrNull<Node3D>(Creatures.Companion.FriendName) is { } friend) cast.Add(friend);
        cast.AddRange(level.Creatures);
        if (level.Player != null) level.Player.Visible = false;
        float x = -(cast.Count - 1) * 1.6f / 2;
        foreach (var n in cast)
        {
            n.SetPhysicsProcess(false);
            n.Visible = true;
            if (n is Creatures.Creature c) c.TestReset(Terrain.OnGround(x, 44), Creatures.CreatureState.Rooted);
            n.GlobalPosition = Terrain.OnGround(x, 44);
            n.Rotation = Vector3.Zero; // models face +Z, towards the camera at z 52
            if (n is Creatures.Creature cr && cr.Visual != null) { cr.Visual.Position = Vector3.Zero; cr.Visual.Rotation = Vector3.Zero; }
            x += 1.6f;
        }
        CallDeferred(MethodName.ReportHeights, new Godot.Collections.Array<Node3D>(cast));
    }

    private void ReportHeights(Godot.Collections.Array<Node3D> cast)
    {
        foreach (var n in cast)
        {
            float top = 0;
            foreach (var mi in ModelUtil.FindAll<MeshInstance3D>(n))
            {
                if (mi.Skin != null && mi.GetParent() is Skeleton3D sk)
                    for (int i = 0; i < sk.GetBoneCount(); i++)
                    {
                        string bn = sk.GetBoneName(i).ToString().ToLowerInvariant();
                        if (bn.Contains("effect") || bn.Contains("ponytail") || bn.Contains("hair")) continue;
                        top = Mathf.Max(top, (sk.GlobalTransform * sk.GetBoneGlobalPose(i)).Origin.Y - n.GlobalPosition.Y);
                    }
                else top = Mathf.Max(top, (mi.GlobalTransform * mi.Mesh.GetAabb()).End.Y - n.GlobalPosition.Y);
            }
            GD.Print($"LINEUP {n.Name}: {top:F2} m");
            foreach (var ap in ModelUtil.FindAll<AnimationPlayer>(n))
            {
                var cur = ap.CurrentAnimation;
                GD.Print($"  anim '{cur}' of [{string.Join(", ", ap.GetAnimationList())}] speed={ap.SpeedScale:F2}");
                if (cur != "")
                {
                    var anim = ap.GetAnimation(cur);
                    int scaleTracks = 0, posTracks = 0;
                    for (int t = 0; t < anim.GetTrackCount(); t++)
                    {
                        if (anim.TrackGetType(t) == Animation.TrackType.Scale3D) scaleTracks++;
                        if (anim.TrackGetType(t) == Animation.TrackType.Position3D) posTracks++;
                    }
                    GD.Print($"  tracks={anim.GetTrackCount()} scale={scaleTracks} position={posTracks} first={anim.TrackGetPath(0)}");
                }
            }
            foreach (var sk in ModelUtil.FindAll<Skeleton3D>(n))
                GD.Print($"  skeleton {sk.GetPath()} bone0 pose scale={sk.GetBonePoseScale(0)} pos={sk.GetBonePosePosition(0)} rest={sk.GetBoneRest(0).Origin} globalScale={sk.GlobalTransform.Basis.Scale}");
        }
    }

    private void SetupCamera()
    {
        if (!string.IsNullOrEmpty(_focus))
        {
            var creature = GetTree().GetNodesInGroup("creatures").OfType<Creature>()
                .FirstOrDefault(c => c.Spec.Name.Equals(_focus, System.StringComparison.OrdinalIgnoreCase));
            if (creature != null)
            {
                if (GetTree().CurrentScene.GetNodeOrNull<Companion>(Companion.FriendName) is { } companionToHide)
                    companionToHide.Visible = false;
                // Use the guaranteed clear player-start area for an unobstructed model portrait.
                creature.SetPhysicsProcess(false);
                creature.GlobalPosition = Terrain.OnGround(Layout.PlayerStart.X, Layout.PlayerStart.Z);
                creature.Rotation = Vector3.Zero;
                float targetHeight = creature.Spec.EyeHeight * 0.65f;
                var target = creature.GlobalPosition + Vector3.Up * targetHeight;
                var cam = MakeCamera(target + new Vector3(2.4f, 0.9f, 4f), target, 52);
                cam.AddChild(new OmniLight3D { LightEnergy = 2.2f, OmniRange = 9f, LightColor = new Color(0.85f, 0.9f, 1f) });
                return;
            }
            GD.PushWarning($"Screenshot creature not found: {_focus}");
        }

        if (_mode == "companion" && GetTree().CurrentScene is LevelBuilder companionLevel &&
            companionLevel.GetNodeOrNull<Companion>(Companion.FriendName) is { } friend)
        {
            friend.SetPhysicsProcess(false);
            var target = friend.GlobalPosition + Vector3.Up * 0.9f;
            var cam = MakeCamera(target + new Vector3(2.2f, 0.4f, 3.2f), target, 52);
            cam.AddChild(new OmniLight3D { LightEnergy = 2.2f, OmniRange = 8f });
            return;
        }

        if (_mode == "dock" && GetTree().CurrentScene is LevelBuilder dockLevel)
        {
            var pier = dockLevel.GetNode<Node3D>("Pier");
            var target = pier.GlobalPosition + Vector3.Up * 0.4f;
            var cam = MakeCamera(target + new Vector3(-9, 3.5f, 7), target, 58);
            cam.AddChild(new OmniLight3D { LightEnergy = 1.4f, OmniRange = 18f });
            return;
        }

        if (_mode == "tower" && GetTree().CurrentScene is LevelBuilder { TowerLadder: not null } level)
        {
            var top = level.TowerLadder.TopExit;
            MakeCamera(top + new Vector3(0, 0.75f, 0.4f), top + new Vector3(0, -0.45f, -0.9f), 70);
            return;
        }

        if (_mode == "cabin")
        {
            MakeCamera(_cabinCameraAt, _cabinCameraTarget, 62);
            return;
        }

        if (_cam is { Length: 6 })
            MakeCamera(new Vector3(_cam[0], _cam[1], _cam[2]), new Vector3(_cam[3], _cam[4], _cam[5]), 70);
    }

    private Camera3D MakeCamera(Vector3 at, Vector3 target, float fov)
    {
        var cam = new Camera3D { Fov = fov, Far = 400 };
        GetTree().CurrentScene.AddChild(cam);
        cam.LookAtFromPosition(at, target);
        cam.MakeCurrent();
        return cam;
    }
}
