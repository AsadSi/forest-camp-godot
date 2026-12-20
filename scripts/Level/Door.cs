using ForestCamp.Audio;
using Godot;

namespace ForestCamp.Level;

/// <summary>A hinged door. Press E near it to open or close. Creatures can't open doors.</summary>
public partial class Door : Node3D
{
    public bool IsOpen { get; private set; }
    public float OpenAngle = -100f;

    private float _angle, _target;
    private Vector3 _centerLocal;

    /// <summary>Middle of the door leaf (it moves when the door swings).</summary>
    public Vector3 DoorCenter => ToGlobal(_centerLocal);
    private AnimatableBody3D _body;

    /// <summary>
    /// Turns the door meshes of a model into a door: they are moved under a pivot at the hinge
    /// (the edge opposite the handle) with a collider that swings with them.
    /// </summary>
    public static Door FromMeshes(Node3D parent, MeshInstance3D door, MeshInstance3D handle)
    {
        var box = ModelUtil.WorldBounds(door);
        var handleCenter = handle != null ? ModelUtil.WorldBounds(handle).GetCenter() : box.End;
        // Hinge on the far side from the handle, along the door's longer horizontal axis.
        bool alongX = box.Size.X >= box.Size.Z;
        var center = box.GetCenter();
        Vector3 hinge;
        if (alongX) hinge = new Vector3(handleCenter.X > center.X ? box.Position.X : box.End.X, box.Position.Y, center.Z);
        else hinge = new Vector3(center.X, box.Position.Y, handleCenter.Z > center.Z ? box.Position.Z : box.End.Z);

        var d = new Door { Name = "Door" };
        parent.AddChild(d);
        d.GlobalPosition = hinge;
        foreach (var mi in new[] { door, handle })
        {
            if (mi == null) continue;
            var xf = mi.GlobalTransform;
            mi.GetParent().RemoveChild(mi);
            d.AddChild(mi);
            mi.GlobalTransform = xf;
        }
        d._body = new AnimatableBody3D { SyncToPhysics = true };
        d.AddChild(d._body);
        var cs = new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(Mathf.Max(box.Size.X, 0.08f), box.Size.Y, Mathf.Max(box.Size.Z, 0.08f)) } };
        d._body.AddChild(cs);
        cs.GlobalPosition = center;
        d._centerLocal = d.ToLocal(center);
        d.AddToGroup("doors");
        return d;
    }

    public void Toggle()
    {
        IsOpen = !IsOpen;
        _target = IsOpen ? OpenAngle : 0;
        Sfx.PlayAt(SoundSynth.GateCreak, GlobalPosition + Vector3.Up, -10, 1.8f, 20);
    }

    public override void _PhysicsProcess(double delta)
    {
        if (Mathf.IsEqualApprox(_angle, _target)) return;
        _angle = Mathf.MoveToward(_angle, _target, 160f * (float)delta);
        RotationDegrees = new Vector3(0, _angle, 0);
    }
}
