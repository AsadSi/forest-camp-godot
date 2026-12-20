using Godot;

namespace ForestCamp.Audio;

/// <summary>Fire-and-forget sound playback (like Unity's PlayOneShot).</summary>
public static class Sfx
{
    private static Node Root => (Engine.GetMainLoop() as SceneTree)?.CurrentScene;

    /// <summary>A non-positional sound (UI, the player's own sounds).</summary>
    public static void Play(AudioStream stream, float volumeDb = 0, float pitch = 1)
    {
        if (Root == null) return;
        var p = new AudioStreamPlayer { Stream = stream, VolumeDb = volumeDb, PitchScale = pitch, ProcessMode = Node.ProcessModeEnum.Always };
        Root.AddChild(p);
        p.Finished += p.QueueFree;
        p.Play();
    }

    /// <summary>A sound in the world that gets quieter with distance.</summary>
    public static void PlayAt(AudioStream stream, Vector3 position, float volumeDb = 0, float pitch = 1, float range = 40)
    {
        if (Root == null) return;
        var p = new AudioStreamPlayer3D { Stream = stream, VolumeDb = volumeDb, PitchScale = pitch, MaxDistance = range, UnitSize = 6 };
        Root.AddChild(p);
        p.GlobalPosition = position;
        p.Finished += p.QueueFree;
        p.Play();
    }
}
