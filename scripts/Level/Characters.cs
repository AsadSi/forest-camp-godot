using Godot;

namespace ForestCamp.Level;

/// <summary>Builds the stalker's look in one place, so the camp and the test field show the same thing.</summary>
public static class Characters
{
    public const string AntlerHollow = "Antler Hollow";

    /// <summary>Antler Hollow: a gaunt figure with a deer skull, built by tools/blender/build_monsters.py.</summary>
    public static Node3D MakeStalker() =>
        ModelUtil.Spawn("res://assets/models/generated/AntlerHollow.glb", 3.2f, Fit.Height, "AntlerHollow");
}
