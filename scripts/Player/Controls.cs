using Godot;

namespace ForestCamp.Player;

/// <summary>Creates the input actions in code, so they live next to the game logic.</summary>
public static class Controls
{
    public static void EnsureActions()
    {
        Add("move_forward", Key.W, Key.Up);
        Add("move_back", Key.S, Key.Down);
        Add("move_left", Key.A, Key.Left);
        Add("move_right", Key.D, Key.Right);
        Add("sprint", Key.Shift);
        Add("crouch", Key.Ctrl, Key.C);
        Add("flashlight", Key.F);
        Add("pause", Key.Escape);
        Add("restart", Key.R);
        Add("interact", Key.E);
    }

    private static void Add(string action, params Key[] keys)
    {
        if (InputMap.HasAction(action)) return;
        InputMap.AddAction(action);
        foreach (var k in keys)
            InputMap.ActionAddEvent(action, new InputEventKey { PhysicalKeycode = k });
    }
}
