using ForestCamp.Audio;
using ForestCamp.Player;
using Godot;

namespace ForestCamp.Game;

/// <summary>Swings the gate open when all keys are collected; walking out through it wins.</summary>
public partial class ExitGate : Node3D
{
    private Node3D _left, _right;
    private float _open; // 0 closed .. 1 open
    private bool _opening;

    public float OpenAmount => _open;
    public bool IsOpen => _open > 0.5f;

    public override void _Ready()
    {
        _left = GetNode<Node3D>("LeafLeft");
        _right = GetNode<Node3D>("LeafRight");
        GameManager.Instance.GateOpened += () =>
        {
            _opening = true;
            Sfx.PlayAt(SoundSynth.GateCreak, GlobalPosition + Vector3.Up, 0);
        };

        // Beyond the gate: reaching this area means you escaped.
        var exit = new Area3D { Name = "ExitArea", Position = new Vector3(0, 1, -4) };
        exit.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(8, 3, 4) } });
        AddChild(exit);
        exit.BodyEntered += b => { if (b is PlayerController && _open > 0.5f) GameManager.Instance.Win(); };
    }

    public override void _Process(double delta)
    {
        if (!_opening || _open >= 1f) return;
        _open = Mathf.Min(1f, _open + (float)delta * 0.4f);
        float angle = Mathf.DegToRad(100) * Mathf.SmoothStep(0, 1, _open);
        // Both leaves swing outwards (north, -Z).
        _left.Rotation = new Vector3(0, angle, 0);
        _right.Rotation = new Vector3(0, -angle, 0);
    }
}
