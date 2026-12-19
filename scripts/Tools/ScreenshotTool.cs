using Godot;

namespace ForestCamp.Tools;

/// <summary>
/// Dev helper: run the game with "-- --screenshot=path.png" and it saves one frame and quits.
/// Optional "--shot-delay=frames" waits that many frames first (default 30).
/// </summary>
public partial class ScreenshotTool : Node
{
    private string _path;
    private int _framesLeft = 30;

    public override void _Ready()
    {
        foreach (var arg in OS.GetCmdlineUserArgs())
        {
            if (arg.StartsWith("--screenshot=")) _path = arg["--screenshot=".Length..];
            else if (arg.StartsWith("--shot-delay=")) _framesLeft = arg["--shot-delay=".Length..].ToInt();
        }
        if (_path == null) QueueFree();
    }

    public override void _Process(double delta)
    {
        if (--_framesLeft > 0) return;
        var img = GetViewport().GetTexture().GetImage();
        var err = img.SavePng(_path);
        GD.Print($"Screenshot saved to {_path} ({err})");
        GetTree().Quit();
    }
}
