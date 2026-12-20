using System;
using ForestCamp.Audio;
using ForestCamp.Game;
using Godot;

namespace ForestCamp.Player;

/// <summary>Spotlight on the camera. F toggles it; the battery drains while it is on.</summary>
public partial class Flashlight : SpotLight3D
{
    public const float BatterySeconds = 200f;
    public float Battery { get; private set; } = 1f;
    public bool IsOn { get; private set; }
    public float Range => SpotRange;

    public event Action<bool> Toggled;

    public override void _Ready()
    {
        SpotRange = 28f;
        SpotAngle = 26f;
        SpotAngleAttenuation = 0.8f;
        LightEnergy = 3.5f;
        LightColor = new Color(1f, 0.95f, 0.82f);
        ShadowEnabled = true;
        Position = new Vector3(0.15f, -0.15f, 0);
        SetOn(false);
    }

    public void Recharge() => Battery = 1f;

    /// <summary>For tests.</summary>
    public void SetBattery(float value) => Battery = Mathf.Clamp(value, 0, 1);

    public override void _UnhandledInput(InputEvent e)
    {
        if (e.IsActionPressed("flashlight") && GameManager.Instance?.State == GameState.Playing)
        {
            if (!IsOn && Battery <= 0) return;
            SetOn(!IsOn);
            Sfx.Play(SoundSynth.Click, -8);
        }
    }

    public void SetOn(bool on)
    {
        IsOn = on && Battery > 0;
        Visible = IsOn;
        Toggled?.Invoke(IsOn);
    }

    public override void _Process(double delta)
    {
        if (!IsOn) return;
        Battery = Mathf.Max(0, Battery - (float)delta / BatterySeconds);
        // A weak battery flickers and dims.
        float weak = Battery < 0.15f ? Battery / 0.15f : 1f;
        float flicker = Battery < 0.15f && GD.Randf() < 0.08f ? 0.2f : 1f;
        LightEnergy = 3.5f * Mathf.Lerp(0.35f, 1f, weak) * flicker;
        if (Battery <= 0) SetOn(false);
    }

    /// <summary>Is <paramref name="point"/> inside the beam and not hidden behind something?</summary>
    public bool IsIlluminating(Vector3 point, float maxRange, Godot.Collections.Array<Rid> ignore = null)
    {
        if (!IsOn) return false;
        var from = GlobalPosition;
        var to = point - from;
        float dist = to.Length();
        if (dist > maxRange || dist < 0.01f) return false;
        var forward = -GlobalTransform.Basis.Z;
        if (forward.AngleTo(to) > Mathf.DegToRad(SpotAngle)) return false;
        var q = PhysicsRayQueryParameters3D.Create(from, point);
        if (ignore != null) q.Exclude = ignore;
        var hit = GetWorld3D().DirectSpaceState.IntersectRay(q);
        return hit.Count == 0;
    }
}
