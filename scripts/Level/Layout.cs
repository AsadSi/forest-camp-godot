using Godot;

namespace ForestCamp.Level;

/// <summary>Where everything in the camp is. North is -Z.</summary>
public static class Layout
{
    public const float Half = 70f;            // the fence is a square from -Half to +Half
    public const float WorldHalf = 130f;      // terrain extends past the fence for the outer forest
    public const float GateWidth = 5f;
    public static readonly Vector3 Gate = new(0, 0, -Half);

    public static readonly Vector2 LakeCenter = new(-38, 22);
    public const float LakeRadius = 20f;
    public const float WaterLevel = -0.8f;

    public static readonly Vector3 PlayerStart = new(0, 0, 52);
    public static readonly Vector3 Campfire = new(0, 0, 4);

    // Flat pads under buildings: x, z, radius. Each is levelled to the ground height at its centre.
    public static readonly Vector3[] Pads =
    {
        new(-14, -10, 7), // cabin 1 (key on the porch)
        new(14, -10, 7),  // cabin 2
        new(16, 16, 7),   // cabin 3
        new(38, 18, 8),   // bus
        new(36, -38, 6),  // watchtower
    };

    public static readonly Vector3 Cabin1 = new(-14, 0, -10);
    public static readonly Vector3 Cabin2 = new(14, 0, -10);
    public static readonly Vector3 Cabin3 = new(16, 0, 16);
    public static readonly Vector3 Bus = new(38, 0, 18);
    public static readonly Vector3 Watchtower = new(36, 0, -38);
}
