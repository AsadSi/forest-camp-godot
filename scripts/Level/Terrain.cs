using Godot;

namespace ForestCamp.Level;

/// <summary>
/// Height-field terrain: gentle hills, a bowl for the lake, flat pads under buildings and
/// rising ground outside the fence. <see cref="SampleHeight"/> returns exactly the height of
/// the rendered triangles, so anything placed with it sits on the ground.
/// </summary>
public partial class Terrain : StaticBody3D
{
    public const float Step = 2f;
    public static readonly int Count = (int)(Layout.WorldHalf * 2 / Step) + 1;

    private static float[] _grid;

    private static float RawHeight(float x, float z, FastNoiseLite noise)
    {
        float h = noise.GetNoise2D(x, z) * 1.6f + noise.GetNoise2D(x * 3.1f, z * 3.1f) * 0.3f;

        // Outside the fence the ground rises into a ridge that closes the view.
        float edge = Mathf.Max(Mathf.Abs(x), Mathf.Abs(z)) - (Layout.Half + 8);
        if (edge > 0) h += Mathf.Min(edge * 0.18f, 9f);

        // Lake bowl.
        float d = new Vector2(x, z).DistanceTo(Layout.LakeCenter);
        if (d < Layout.LakeRadius + 6)
        {
            float t = Mathf.Clamp(d / (Layout.LakeRadius + 6), 0, 1);
            float bowl = Mathf.Lerp(-4.5f, h, Mathf.SmoothStep(0.55f, 1f, t));
            h = Mathf.Min(h, bowl);
        }
        return h;
    }

    private static void BuildGrid()
    {
        var noise = new FastNoiseLite { Seed = 7, Frequency = 0.018f };
        _grid = new float[Count * Count];
        for (int iz = 0; iz < Count; iz++)
        for (int ix = 0; ix < Count; ix++)
        {
            float x = -Layout.WorldHalf + ix * Step, z = -Layout.WorldHalf + iz * Step;
            _grid[iz * Count + ix] = RawHeight(x, z, noise);
        }

        // Level the pads: blend each one towards the height at its centre.
        foreach (var pad in Layout.Pads)
        {
            float target = RawHeight(pad.X, pad.Y, noise);
            for (int iz = 0; iz < Count; iz++)
            for (int ix = 0; ix < Count; ix++)
            {
                float x = -Layout.WorldHalf + ix * Step, z = -Layout.WorldHalf + iz * Step;
                float d = new Vector2(x, z).DistanceTo(new Vector2(pad.X, pad.Y));
                float w = 1f - Mathf.SmoothStep(pad.Z, pad.Z + 6, d);
                if (w > 0) _grid[iz * Count + ix] = Mathf.Lerp(_grid[iz * Count + ix], target, w);
            }
        }
    }

    private static float At(int ix, int iz) =>
        _grid[Mathf.Clamp(iz, 0, Count - 1) * Count + Mathf.Clamp(ix, 0, Count - 1)];

    /// <summary>Ground height at (x, z), matching the mesh triangles (split along the a-d diagonal).</summary>
    public static float SampleHeight(float x, float z)
    {
        if (_grid == null) BuildGrid();
        float gx = (x + Layout.WorldHalf) / Step, gz = (z + Layout.WorldHalf) / Step;
        int ix = Mathf.Clamp(Mathf.FloorToInt(gx), 0, Count - 2), iz = Mathf.Clamp(Mathf.FloorToInt(gz), 0, Count - 2);
        float fx = Mathf.Clamp(gx - ix, 0, 1), fz = Mathf.Clamp(gz - iz, 0, 1);
        float a = At(ix, iz), b = At(ix + 1, iz), c = At(ix, iz + 1), d = At(ix + 1, iz + 1);
        return fx >= fz
            ? a + (b - a) * fx + (d - b) * fz      // triangle a, b, d
            : a + (d - c) * fx + (c - a) * fz;     // triangle a, d, c
    }

    public static Vector3 OnGround(float x, float z) => new(x, SampleHeight(x, z), z);

    public override void _Ready()
    {
        if (_grid == null) BuildGrid();
        Name = "Terrain";

        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        for (int iz = 0; iz < Count; iz++)
        for (int ix = 0; ix < Count; ix++)
        {
            float x = -Layout.WorldHalf + ix * Step, z = -Layout.WorldHalf + iz * Step, h = At(ix, iz);
            st.SetColor(GroundColour(x, z, h));
            st.SetUV(new Vector2(x, z) * 0.25f);
            st.AddVertex(new Vector3(x, h, z));
        }
        for (int iz = 0; iz < Count - 1; iz++)
        for (int ix = 0; ix < Count - 1; ix++)
        {
            int a = iz * Count + ix, b = a + 1, c = a + Count, d = c + 1;
            st.AddIndex(a); st.AddIndex(b); st.AddIndex(d);
            st.AddIndex(a); st.AddIndex(d); st.AddIndex(c);
        }
        st.GenerateNormals();
        var mesh = st.Commit();

        var mat = new StandardMaterial3D
        {
            VertexColorUseAsAlbedo = true,
            VertexColorIsSrgb = true,
            Roughness = 1f,
            AlbedoTexture = NoiseTexture(),
            Uv1Triplanar = false,
        };
        AddChild(new MeshInstance3D { Mesh = mesh, MaterialOverride = mat, Name = "Ground" });

        // Collision: one HeightMapShape3D, heights pre-divided so a uniform scale of Step fits the grid.
        var data = new float[Count * Count];
        for (int i = 0; i < data.Length; i++) data[i] = _grid[i] / Step;
        var shape = new HeightMapShape3D { MapWidth = Count, MapDepth = Count, MapData = data };
        AddChild(new CollisionShape3D { Shape = shape, Scale = Vector3.One * Step });
    }

    private static Color GroundColour(float x, float z, float h)
    {
        var grass = new Color(0.16f, 0.2f, 0.11f);
        var dirt = new Color(0.25f, 0.2f, 0.14f);
        var mud = new Color(0.13f, 0.11f, 0.08f);
        float camp = 1f - Mathf.SmoothStep(14, 26, new Vector2(x, z).DistanceTo(new Vector2(Layout.Campfire.X, Layout.Campfire.Z)));
        float path = 1f - Mathf.SmoothStep(1.2f, 2.6f, Mathf.Abs(x)) ; // north-south path to the gate
        var c = grass.Lerp(dirt, Mathf.Max(camp * 0.8f, path * 0.7f));
        if (h < Layout.WaterLevel + 0.6f) c = c.Lerp(mud, Mathf.Clamp((Layout.WaterLevel + 0.6f - h) * 1.5f, 0, 1));
        return c;
    }

    private static Texture2D NoiseTexture()
    {
        var n = new FastNoiseLite { Seed = 3, Frequency = 0.08f };
        var tex = new NoiseTexture2D { Noise = n, Width = 256, Height = 256, Seamless = true, GenerateMipmaps = true };
        tex.ColorRamp = new Gradient { Colors = new[] { new Color(0.75f, 0.75f, 0.75f), Colors.White } };
        return tex;
    }
}
