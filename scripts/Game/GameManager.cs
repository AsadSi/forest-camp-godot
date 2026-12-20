using System;
using Godot;

namespace ForestCamp.Game;

public enum GameState { Title, Playing, Paused, Won, Lost }

/// <summary>Keeps the score (keys) and the game state; everything else listens to its events.</summary>
public partial class GameManager : Node
{
    public const int KeysNeeded = 4;

    public static GameManager Instance { get; private set; }

    /// <summary>Skip the title screen (set by the self-test and screenshot tools).</summary>
    public static bool SkipTitle;
    private static bool _restarted;

    public GameState State { get; private set; } = GameState.Title;
    public int Keys { get; private set; }
    public string CaughtBy { get; private set; }
    public Node3D Killer { get; private set; }

    public event Action<int> KeyCollected;
    public event Action GateOpened;
    public event Action<GameState> StateChanged;
    /// <summary>A line of text for the HUD: speaker (or null) and message.</summary>
    public event Action<string, string> Message;

    public override void _EnterTree()
    {
        Instance = this;
        ProcessMode = ProcessModeEnum.Always;
        Player.Controls.EnsureActions();
    }

    public override void _ExitTree()
    {
        if (Instance == this) Instance = null;
    }

    public override void _Ready()
    {
        // A restart goes straight back into the game; only the first launch shows the title.
        if (SkipTitle || _restarted) CallDeferred(MethodName.StartGame);
        else SetState(GameState.Title);
    }

    public void StartGame()
    {
        SetState(GameState.Playing);
        Say(null, "Find the four keys: on a cabin porch, at the end of the pier, by the old bus and up the watchtower.");
        // A moment later, the warning about what else is out here.
        GetTree().CreateTimer(6.0).Timeout += () =>
        {
            if (State == GameState.Playing && Keys == 0)
                Say(null, "Something with antlers walks these woods. It can't move while your light is on it.");
        };
    }

    /// <summary>Used by the screenshot tool; normal play only enters the title at launch.</summary>
    public void ShowTitle() => SetState(GameState.Title);

    /// <summary>Collect a key. <paramref name="stillOutThere"/> names where the remaining keys are.</summary>
    public void CollectKey(string stillOutThere = null)
    {
        if (State != GameState.Playing) return;
        Keys++;
        KeyCollected?.Invoke(Keys);
        if (Keys >= KeysNeeded)
        {
            GateOpened?.Invoke();
            Say(null, "The gate is open. Get out!");
        }
        else Say(null, string.IsNullOrEmpty(stillOutThere) ? $"Key {Keys} of {KeysNeeded}." : $"Key {Keys} of {KeysNeeded}. Still out there: {stillOutThere}.");
    }

    public void Lose(string creature, Node3D killer)
    {
        if (State != GameState.Playing) return;
        CaughtBy = creature;
        Killer = killer;
        SetState(GameState.Lost);
    }

    public void Win()
    {
        if (State == GameState.Playing) SetState(GameState.Won);
    }

    public void TogglePause()
    {
        if (State == GameState.Playing) SetState(GameState.Paused);
        else if (State == GameState.Paused) SetState(GameState.Playing);
    }

    public void Restart()
    {
        _restarted = true;
        GetTree().Paused = false;
        GetTree().ReloadCurrentScene();
    }

    public void Say(string speaker, string text) => Message?.Invoke(speaker, text);

    private void SetState(GameState s)
    {
        State = s;
        GetTree().Paused = s is GameState.Title or GameState.Paused;
        Input.MouseMode = s == GameState.Playing ? Input.MouseModeEnum.Captured : Input.MouseModeEnum.Visible;
        StateChanged?.Invoke(s);
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e.IsActionPressed("pause")) { TogglePause(); GetViewport().SetInputAsHandled(); }
        else if (e.IsActionPressed("restart") && State is GameState.Won or GameState.Lost) Restart();
    }
}
