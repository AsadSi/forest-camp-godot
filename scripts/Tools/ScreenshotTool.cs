using Godot;

namespace ForestCamp.Tools;

/// <summary>
/// Dev helper: run the game with "-- --screenshot=path.png" and it saves one frame and quits.
/// Optional "--shot-delay=frames" waits that many frames first (default 30).
/// Optional "--cam=x,y,z,tx,ty,tz" views from (x,y,z) towards (tx,ty,tz) instead of the game camera.
/// </summary>
public partial class ScreenshotTool : Node
{
    private string _path;
    private int _framesLeft = 30;
    private float[] _cam;

    public override void _Ready()
    {
        foreach (var arg in OS.GetCmdlineUserArgs())
        {
            if (arg.StartsWith("--screenshot=")) _path = arg["--screenshot=".Length..];
            else if (arg.StartsWith("--shot-delay=")) _framesLeft = arg["--shot-delay=".Length..].ToInt();
            else if (arg.StartsWith("--cam=")) _cam = arg["--cam=".Length..].SplitFloats(",");
        }
        if (_path == null) QueueFree();
    }

    public override void _Process(double delta)
    {
        if (_cam is { Length: 6 } && _framesLeft == 5)
        {
            var cam = new Camera3D { Fov = 70, Far = 400 };
            GetTree().CurrentScene.AddChild(cam);
            cam.LookAtFromPosition(new Vector3(_cam[0], _cam[1], _cam[2]), new Vector3(_cam[3], _cam[4], _cam[5]));
            cam.MakeCurrent();
        }
        if (--_framesLeft > 0) return;
        var img = GetViewport().GetTexture().GetImage();
        var err = img.SavePng(_path);
        GD.Print($"Screenshot saved to {_path} ({err})");
        GetTree().Quit();
    }
}
