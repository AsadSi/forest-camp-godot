using ForestCamp.Audio;
using ForestCamp.Creatures;
using ForestCamp.Game;
using ForestCamp.Player;
using Godot;

namespace ForestCamp.UI;

/// <summary>Title screen, HUD, pause menu, end screen and the tension screen effect.</summary>
public partial class GameUI : CanvasLayer
{
    private PlayerController _player;
    private Label _keys, _message, _hint;
    private ProgressBar _stamina, _battery;
    private Control _hud, _title, _pause, _end;
    private Label _endTitle, _endText;
    private ColorRect _fx;
    private ShaderMaterial _fxMat;
    private float _messageTime, _tension, _beatTimer, _endFade;
    private ulong _lastSting;

    public float Tension => _tension;
    public bool EndScreenVisible => _end != null && _end.Visible;

    public override void _Ready()
    {
        ProcessMode = ProcessModeEnum.Always;
        Layer = 10;
        _player = GetTree().GetFirstNodeInGroup("player") as PlayerController;

        BuildFx();
        BuildHud();
        _title = BuildTitle();
        _pause = BuildPause();
        _end = BuildEnd();

        var gm = GameManager.Instance;
        gm.StateChanged += OnState;
        gm.Message += (speaker, text) =>
        {
            _message.Text = speaker == null ? text : $"{speaker}: \"{text}\"";
            _message.Modulate = speaker == null ? Colors.White : new Color(0.75f, 0.9f, 1f);
            _messageTime = 5f;
        };
        gm.KeyCollected += k => _keys.Text = $"Keys {k}/{GameManager.KeysNeeded}";
        // A hard sting when the stalker starts a chase (at most every 10 seconds).
        foreach (var n in GetTree().GetNodesInGroup("creatures"))
            if (n is Creature c)
                c.StateChanged += (_, state) =>
                {
                    if (state != CreatureState.Chase || Time.GetTicksMsec() - _lastSting < 10000) return;
                    _lastSting = Time.GetTicksMsec();
                    Sfx.Play(SoundSynth.ChaseStinger, -5);
                };
        OnState(gm.State);
    }

    private void OnState(GameState s)
    {
        _title.Visible = s == GameState.Title;
        _pause.Visible = s == GameState.Paused;
        _hud.Visible = s is GameState.Playing or GameState.Paused;
        _end.Visible = false;
        _endFade = 0;
        if (s is GameState.Won or GameState.Lost)
        {
            var gm = GameManager.Instance;
            _endTitle.Text = s == GameState.Won ? "YOU ESCAPED" : "CAUGHT";
            _endTitle.Modulate = s == GameState.Won ? new Color(0.8f, 1f, 0.8f) : new Color(1f, 0.3f, 0.25f);
            _endText.Text = s == GameState.Won
                ? $"You got out of the camp with all {GameManager.KeysNeeded} keys."
                : $"{gm.CaughtBy} got you.\nKeys collected: {gm.Keys}/{GameManager.KeysNeeded}";
        }
    }

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        var gm = GameManager.Instance;
        if (_player != null)
        {
            _stamina.Value = _player.Stamina;
            _battery.Value = _player.Flashlight.Battery;
            _hint.Text = HintText();
        }
        if (_messageTime > 0)
        {
            _messageTime -= dt;
            _message.SelfModulate = new Color(1, 1, 1, Mathf.Clamp(_messageTime, 0, 1));
        }

        if (gm.State is GameState.Won or GameState.Lost)
        {
            _endFade += dt;
            _end.Visible = _endFade > (gm.State == GameState.Lost ? 1.6f : 0.8f);
            _hud.Visible = false;
        }
        UpdateTension(dt, gm);
    }

    private string HintText()
    {
        if (GameManager.Instance.State != GameState.Playing) return "";
        if (_player.NearLadder != null && !_player.IsClimbing)
            return _player.NearLadder.AtBottom(_player.GlobalPosition) ? "Hold W to climb" : "Hold S at the hatch to climb down";
        if (_player.NearestDoor() is { } door) return door.IsOpen ? "E  close door" : "E  open door";
        return "";
    }

    // ------------------------------------------------------------ tension

    private void UpdateTension(float dt, GameManager gm)
    {
        float target = 0;
        if (gm.State == GameState.Playing && _player != null)
        {
            float nearest = float.MaxValue;
            bool chased = false;
            foreach (var n in GetTree().GetNodesInGroup("creatures"))
            {
                if (n is not Creature c) continue;
                nearest = Mathf.Min(nearest, c.DistanceToPlayer);
                chased |= c.State == CreatureState.Chase;
            }
            target = 1f - Mathf.Clamp((nearest - 4f) / 28f, 0, 1);
            target = target * target * (3 - 2 * target);
            if (chased) target = Mathf.Max(target, 0.55f);
        }
        else if (gm.State == GameState.Lost) target = 1;
        _tension = Mathf.MoveToward(_tension, target, dt * (target > _tension ? 1.5f : 0.4f));

        if (gm.State == GameState.Playing && _tension > 0.03f && (_beatTimer -= dt) <= 0)
        {
            _beatTimer = Mathf.Lerp(1.3f, 0.38f, _tension);
            Sfx.Play(SoundSynth.Heartbeat, Mathf.LinearToDb(Mathf.Lerp(0.15f, 1f, _tension)), Mathf.Lerp(0.9f, 1.15f, _tension));
        }
        float pulse = 1f + Mathf.Sin(Time.GetTicksMsec() / 1000f * Mathf.Lerp(4, 16, _tension)) * 0.08f * _tension;
        _fxMat.SetShaderParameter("vignette", Mathf.Lerp(0.25f, 0.75f, _tension) * pulse);
        _fxMat.SetShaderParameter("grain", Mathf.Lerp(0.04f, 0.16f, _tension));
        _fxMat.SetShaderParameter("aberration", Mathf.Lerp(0f, 4f, _tension));
        _fxMat.SetShaderParameter("red", gm.State == GameState.Lost ? Mathf.Clamp(_endFade * 0.6f, 0, 0.8f) : 0f);
    }

    private void BuildFx()
    {
        var shader = new Shader
        {
            Code = @"shader_type canvas_item;
uniform sampler2D screen : hint_screen_texture, filter_linear;
uniform float vignette = 0.3;
uniform float grain = 0.05;
uniform float aberration = 0.0;
uniform float red = 0.0;
float hash(vec2 p) { return fract(sin(dot(p, vec2(12.9898, 78.233))) * 43758.5453); }
void fragment() {
    vec2 uv = SCREEN_UV;
    vec2 off = (uv - 0.5) * aberration * SCREEN_PIXEL_SIZE * 2.0;
    vec3 c = vec3(texture(screen, uv + off).r, texture(screen, uv).g, texture(screen, uv - off).b);
    float d = distance(uv, vec2(0.5));
    c *= 1.0 - smoothstep(0.35, 0.95, d) * vignette;
    c += (hash(uv * 1000.0 + TIME) - 0.5) * grain;
    c = mix(c, vec3(0.35, 0.0, 0.0), red);
    COLOR = vec4(c, 1.0);
}"
        };
        _fxMat = new ShaderMaterial { Shader = shader };
        _fx = new ColorRect { Material = _fxMat, MouseFilter = Control.MouseFilterEnum.Ignore };
        _fx.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(_fx);
    }

    // ------------------------------------------------------------ widgets

    private void BuildHud()
    {
        _hud = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
        _hud.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(_hud);

        _keys = MakeLabel($"Keys 0/{GameManager.KeysNeeded}", 26);
        _keys.Position = new Vector2(28, 20);
        _hud.AddChild(_keys);

        _message = MakeLabel("", 22);
        _message.HorizontalAlignment = HorizontalAlignment.Center;
        _message.SetAnchorsPreset(Control.LayoutPreset.CenterBottom);
        _message.OffsetLeft = -500; _message.OffsetRight = 500; _message.OffsetTop = -150; _message.OffsetBottom = -110;
        _hud.AddChild(_message);

        _hint = MakeLabel("", 18);
        _hint.HorizontalAlignment = HorizontalAlignment.Center;
        _hint.SetAnchorsPreset(Control.LayoutPreset.Center);
        _hint.OffsetLeft = -200; _hint.OffsetRight = 200; _hint.OffsetTop = 40; _hint.OffsetBottom = 70;
        _hud.AddChild(_hint);

        var crosshair = new ColorRect { Color = new Color(1, 1, 1, 0.35f), Size = new Vector2(4, 4), MouseFilter = Control.MouseFilterEnum.Ignore };
        crosshair.SetAnchorsPreset(Control.LayoutPreset.Center);
        crosshair.OffsetLeft = -2; crosshair.OffsetTop = -2; crosshair.OffsetRight = 2; crosshair.OffsetBottom = 2;
        _hud.AddChild(crosshair);

        _stamina = Bar(new Vector2(28, -84), "STAMINA", new Color(0.85f, 0.85f, 0.8f));
        _battery = Bar(new Vector2(28, -54), "BATTERY", new Color(0.95f, 0.85f, 0.45f));
    }

    private ProgressBar Bar(Vector2 offset, string label, Color color)
    {
        var l = MakeLabel(label, 14);
        l.SetAnchorsPreset(Control.LayoutPreset.BottomLeft);
        l.OffsetLeft = offset.X; l.OffsetTop = offset.Y; l.OffsetBottom = offset.Y + 20;
        _hud.AddChild(l);
        var bar = new ProgressBar { MinValue = 0, MaxValue = 1, ShowPercentage = false, MouseFilter = Control.MouseFilterEnum.Ignore };
        bar.SetAnchorsPreset(Control.LayoutPreset.BottomLeft);
        bar.OffsetLeft = offset.X + 90; bar.OffsetRight = offset.X + 270; bar.OffsetTop = offset.Y + 3; bar.OffsetBottom = offset.Y + 15;
        bar.AddThemeStyleboxOverride("fill", new StyleBoxFlat { BgColor = color });
        bar.AddThemeStyleboxOverride("background", new StyleBoxFlat { BgColor = new Color(1, 1, 1, 0.12f) });
        _hud.AddChild(bar);
        return bar;
    }

    private Control Panel(float dim)
    {
        var bg = new ColorRect { Color = new Color(0, 0, 0, dim) };
        bg.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(bg);
        return bg;
    }

    private VBoxContainer Column(Control parent)
    {
        var box = new VBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        box.AddThemeConstantOverride("separation", 14);
        box.SetAnchorsPreset(Control.LayoutPreset.Center);
        box.OffsetLeft = -260; box.OffsetRight = 260; box.OffsetTop = -220; box.OffsetBottom = 220;
        parent.AddChild(box);
        return box;
    }

    private Control BuildTitle()
    {
        var panel = Panel(0.55f);
        var col = Column(panel);
        col.AddChild(Centered(MakeLabel("FOREST CAMP", 64)));
        col.AddChild(Centered(MakeLabel("Find the four keys. Open the gate. Don't get caught.", 18)));
        col.AddChild(Spacer(10));
        col.AddChild(Button("Play", () => GameManager.Instance.StartGame()));
        AddSensitivity(col);
        col.AddChild(Centered(MakeLabel("WASD move · Shift sprint · Ctrl/C crouch · F flashlight · E doors · Esc pause", 14)));
        col.AddChild(Button("Quit", () => GetTree().Quit()));
        return panel;
    }

    private Control BuildPause()
    {
        var panel = Panel(0.6f);
        var col = Column(panel);
        col.AddChild(Centered(MakeLabel("PAUSED", 48)));
        col.AddChild(Button("Resume", () => GameManager.Instance.TogglePause()));
        col.AddChild(Button("Restart", () => GameManager.Instance.Restart()));
        AddSensitivity(col);
        col.AddChild(Button("Quit", () => GetTree().Quit()));
        return panel;
    }

    private Control BuildEnd()
    {
        var panel = Panel(0.5f);
        var col = Column(panel);
        _endTitle = Centered(MakeLabel("", 60));
        col.AddChild(_endTitle);
        _endText = Centered(MakeLabel("", 20));
        col.AddChild(_endText);
        col.AddChild(Spacer(10));
        col.AddChild(Button("Play again (R)", () => GameManager.Instance.Restart()));
        col.AddChild(Button("Quit", () => GetTree().Quit()));
        panel.Visible = false;
        return panel;
    }

    private void AddSensitivity(VBoxContainer col)
    {
        col.AddChild(Centered(MakeLabel("Mouse sensitivity", 16)));
        var slider = new HSlider { MinValue = 0.0005, MaxValue = 0.006, Step = 0.0001, Value = PlayerController.MouseSensitivity, CustomMinimumSize = new Vector2(300, 24) };
        slider.ValueChanged += v => PlayerController.MouseSensitivity = (float)v;
        col.AddChild(slider);
    }

    private static Label MakeLabel(string text, int size)
    {
        var l = new Label { Text = text, MouseFilter = Control.MouseFilterEnum.Ignore };
        l.AddThemeFontSizeOverride("font_size", size);
        l.AddThemeColorOverride("font_shadow_color", new Color(0, 0, 0, 0.8f));
        l.AddThemeConstantOverride("shadow_offset_x", 2);
        l.AddThemeConstantOverride("shadow_offset_y", 2);
        return l;
    }

    private static Label Centered(Label l)
    {
        l.HorizontalAlignment = HorizontalAlignment.Center;
        return l;
    }

    private static Control Spacer(int h) => new Control { CustomMinimumSize = new Vector2(0, h) };

    private static Button Button(string text, System.Action action)
    {
        var b = new Button { Text = text, CustomMinimumSize = new Vector2(260, 44) };
        b.AddThemeFontSizeOverride("font_size", 22);
        b.Pressed += action;
        return b;
    }
}
