using System.Drawing;
using System.Windows.Forms;

namespace SnowyDay;

internal sealed class SettingsForm : Form
{
    private readonly AppConfig _config;
    private readonly Action _onClearSnow;
    private readonly Action _onConfigChanged;

    private TrackBar _tbFlakes = null!;
    private TrackBar _tbSpeed = null!;
    private TrackBar _tbWind = null!;
    private TrackBar _tbWindowSnow = null!;
    private TrackBar _tbGroundSnow = null!;
    private TrackBar _tbBrightness = null!;

    private Label _lblFlakesVal = null!;
    private Label _lblSpeedVal = null!;
    private Label _lblWindVal = null!;
    private Label _lblWindowSnowVal = null!;
    private Label _lblGroundSnowVal = null!;
    private Label _lblBrightnessVal = null!;

    private ComboBox _cmbLights = null!;
    private CheckBox _chkWindowStack = null!;
    private CheckBox _chkDesktopStack = null!;
    private CheckBox _chkHideFullscreen = null!;
    private CheckBox _chkMouseBreeze = null!;
    private CheckBox _chkFrost = null!;
    private CheckBox _chkCrystals = null!;
    private CheckBox _chkPersist = null!;
    private CheckBox _chkAutoStart = null!;

    private bool _suppressEvents;
    private static bool Tr => AppConfig.IsTurkish;

    public SettingsForm(AppConfig config, Action onClearSnow, Action onConfigChanged)
    {
        _config = config;
        _onClearSnow = onClearSnow;
        _onConfigChanged = onConfigChanged;

        Text = Tr ? "SnowyDay — Kar & Yılbaşı Ayarları" : "SnowyDay — Settings";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = true;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(460, 650);
        BackColor = Color.FromArgb(18, 25, 40);
        ForeColor = Color.FromArgb(240, 245, 255);
        Font = new Font("Segoe UI", 9.5f);

        BuildUi();
        LoadValues();
    }

    private void BuildUi()
    {
        var header = new Panel
        {
            Dock = DockStyle.Top,
            Height = 72,
            BackColor = Color.FromArgb(24, 34, 54),
            Padding = new Padding(18, 12, 18, 10)
        };
        header.Paint += (_, e) =>
        {
            using var pen = new Pen(Color.FromArgb(55, 255, 209, 102), 1);
            e.Graphics.DrawLine(pen, 0, header.Height - 1, header.Width, header.Height - 1);
        };

        var title = new Label
        {
            Text = Tr ? "❄  SnowyDay — Canlı Kar & Christmas Vibes" : "❄  SnowyDay — Live Snow & Christmas Vibes",
            Font = new Font("Segoe UI Semibold", 13.5f),
            ForeColor = Color.FromArgb(255, 223, 130),
            AutoSize = true,
            Location = new Point(18, 12)
        };
        var sub = new Label
        {
            Text = Tr
                ? "Pencerelerin üstüne yağar, pencere kapanınca masaüstüne dökülür"
                : "Accumulates on windowed apps and cascades down when closed",
            Font = new Font("Segoe UI", 8.5f),
            ForeColor = Color.FromArgb(165, 186, 215),
            AutoSize = true,
            Location = new Point(20, 42)
        };
        header.Controls.Add(title);
        header.Controls.Add(sub);
        Controls.Add(header);

        int y = 86;

        var presetPanel = new FlowLayoutPanel
        {
            Location = new Point(18, y),
            Size = new Size(424, 36),
            BackColor = Color.Transparent
        };
        presetPanel.Controls.Add(MakeButton(Tr ? "Hafif Kar" : "Light", Color.FromArgb(40, 62, 92), () => ApplyPreset(120, 0.8f, 0.7f, 22, 24)));
        presetPanel.Controls.Add(MakeButton(Tr ? "Tatlı Yılbaşı" : "Cozy", Color.FromArgb(35, 92, 68), () => ApplyPreset(220, 1.0f, 1.0f, 30, 28)));
        presetPanel.Controls.Add(MakeButton(Tr ? "Kar Fırtınası" : "Blizzard", Color.FromArgb(135, 42, 56), () => ApplyPreset(480, 1.45f, 1.9f, 40, 36)));
        presetPanel.Controls.Add(MakeButton(Tr ? "Karları Temizle" : "Clear Snow", Color.FromArgb(56, 65, 84), () => _onClearSnow()));
        Controls.Add(presetPanel);
        y += 46;

        (_tbFlakes, _lblFlakesVal) = AddSlider(Tr ? "Kar Tanecik Sayısı" : "Snowflake Count", 40, 750, ref y);
        _tbFlakes.ValueChanged += (_, _) =>
        {
            if (_suppressEvents) return;
            _config.FlakeCount = _tbFlakes.Value;
            _lblFlakesVal.Text = _tbFlakes.Value.ToString();
            NotifyChanged();
        };

        (_tbSpeed, _lblSpeedVal) = AddSlider(Tr ? "Yağış Hızı" : "Fall Speed", 4, 20, ref y);
        _tbSpeed.ValueChanged += (_, _) =>
        {
            if (_suppressEvents) return;
            _config.SnowSpeed = _tbSpeed.Value / 10f;
            _lblSpeedVal.Text = $"{_config.SnowSpeed:0.0}x";
            NotifyChanged();
        };

        (_tbWind, _lblWindVal) = AddSlider(Tr ? "Rüzgar Gücü" : "Wind Strength", 0, 25, ref y);
        _tbWind.ValueChanged += (_, _) =>
        {
            if (_suppressEvents) return;
            _config.WindStrength = _tbWind.Value / 10f;
            _lblWindVal.Text = $"{_config.WindStrength:0.0}x";
            NotifyChanged();
        };

        (_tbWindowSnow, _lblWindowSnowVal) = AddSlider(Tr ? "Pencere Üstü Max Kar (px)" : "Max Window Snow (px)", 8, 50, ref y);
        _tbWindowSnow.ValueChanged += (_, _) =>
        {
            if (_suppressEvents) return;
            _config.MaxWindowSnow = _tbWindowSnow.Value;
            _lblWindowSnowVal.Text = $"{_tbWindowSnow.Value} px";
            NotifyChanged();
        };

        (_tbGroundSnow, _lblGroundSnowVal) = AddSlider(Tr ? "Görev Çubuğu Üstü Max Kar (px)" : "Max Taskbar Snow (px)", 8, 60, ref y);
        _tbGroundSnow.ValueChanged += (_, _) =>
        {
            if (_suppressEvents) return;
            _config.MaxGroundSnow = _tbGroundSnow.Value;
            _lblGroundSnowVal.Text = $"{_tbGroundSnow.Value} px";
            NotifyChanged();
        };

        (_tbBrightness, _lblBrightnessVal) = AddSlider(Tr ? "Yılbaşı Işıkları Parlaklığı" : "Lights Brightness", 2, 15, ref y);
        _tbBrightness.ValueChanged += (_, _) =>
        {
            if (_suppressEvents) return;
            _config.LightsBrightness = _tbBrightness.Value / 10f;
            _lblBrightnessVal.Text = $"{(int)(_config.LightsBrightness * 100)}%";
            NotifyChanged();
        };

        var lblTheme = new Label
        {
            Text = Tr ? "Yılbaşı Işık Teması:" : "Lights Theme:",
            Location = new Point(20, y + 5),
            AutoSize = true,
            ForeColor = Color.FromArgb(205, 220, 240)
        };
        _cmbLights = new ComboBox
        {
            Location = new Point(195, y + 2),
            Width = 242,
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = Color.FromArgb(30, 41, 64),
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat
        };
        _cmbLights.Items.AddRange(Tr
            ? new object[]
            {
                "Klasik Yılbaşı (Kırmızı, Altın, Yeşil, Mavi)",
                "Sıcak Mum Altını",
                "Buz Mavisi & Kış",
                "Işıklar Kapalı"
            }
            : new object[]
            {
                "Classic Festive (Red, Gold, Green, Blue)",
                "Warm Candle Gold",
                "Frosty Winter Ice",
                "Lights Off"
            });
        _cmbLights.SelectedIndexChanged += (_, _) =>
        {
            if (_suppressEvents) return;
            _config.LightsTheme = (LightTheme)_cmbLights.SelectedIndex;
            NotifyChanged();
        };
        Controls.Add(lblTheme);
        Controls.Add(_cmbLights);
        y += 38;

        _chkWindowStack = AddCheck(Tr ? "Pencerelerin üstünde kar biriksin" : "Stack snow on windows", 20, y, v => _config.StackOnWindows = v);
        _chkDesktopStack = AddCheck(Tr ? "Görev çubuğu üstünde kar biriksin" : "Stack snow on taskbar", 240, y, v => _config.StackOnDesktop = v);
        y += 28;
        _chkHideFullscreen = AddCheck(Tr ? "Tam ekran uygulama/oyunda gizle" : "Hide in fullscreen apps/games", 20, y, v => _config.HideInFullscreen = v);
        _chkMouseBreeze = AddCheck(Tr ? "Fare esintisi (hover rüzgarı)" : "Mouse cursor breeze", 240, y, v => _config.MouseBreeze = v);
        y += 28;
        _chkFrost = AddCheck(Tr ? "Köşelerde hafif buzlanma efekti" : "Subtle corner frost glow", 20, y, v => _config.FrostVignette = v);
        _chkCrystals = AddCheck(Tr ? "6 köşeli kristal kar taneleri" : "6-pointed crystal flakes", 240, y, v => _config.CrystalFlakes = v);
        y += 28;
        _chkPersist = AddCheck(Tr ? "Ayarları diske kaydet" : "Save settings to disk", 20, y, v =>
        {
            _config.PersistSettings = v;
            if (!v) AppConfig.CleanAllTraces();
        });
        _chkAutoStart = AddCheck(Tr ? "Windows açılışında başlat" : "Run at Windows startup", 240, y, AppConfig.SetAutoStart);
    }

    private Button MakeButton(string text, Color bg, Action onClick)
    {
        var btn = new Button
        {
            Text = text,
            AutoSize = true,
            Height = 29,
            FlatStyle = FlatStyle.Flat,
            BackColor = bg,
            ForeColor = Color.White,
            Font = new Font("Segoe UI Semibold", 8.5f),
            Margin = new Padding(0, 0, 7, 0),
            Padding = new Padding(6, 0, 6, 0),
            Cursor = Cursors.Hand
        };
        btn.FlatAppearance.BorderSize = 0;
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private (TrackBar, Label) AddSlider(string label, int min, int max, ref int y)
    {
        var lbl = new Label
        {
            Text = label,
            Location = new Point(20, y),
            AutoSize = true,
            ForeColor = Color.FromArgb(205, 220, 240)
        };
        var valLbl = new Label
        {
            Text = "",
            Location = new Point(365, y),
            Size = new Size(74, 20),
            TextAlign = ContentAlignment.MiddleRight,
            ForeColor = Color.FromArgb(255, 223, 130),
            Font = new Font("Segoe UI Semibold", 9f)
        };
        var tb = new TrackBar
        {
            Location = new Point(16, y + 20),
            Size = new Size(426, 30),
            Minimum = min,
            Maximum = max,
            TickStyle = TickStyle.None,
            BackColor = BackColor
        };
        Controls.Add(lbl);
        Controls.Add(valLbl);
        Controls.Add(tb);
        y += 54;
        return (tb, valLbl);
    }

    private CheckBox AddCheck(string text, int x, int y, Action<bool> onToggle)
    {
        var chk = new CheckBox
        {
            Text = text,
            Location = new Point(x, y),
            Size = new Size(216, 24),
            ForeColor = Color.FromArgb(220, 232, 248),
            Cursor = Cursors.Hand
        };
        chk.CheckedChanged += (_, _) =>
        {
            if (_suppressEvents) return;
            onToggle(chk.Checked);
            NotifyChanged();
        };
        Controls.Add(chk);
        return chk;
    }

    public void LoadValues()
    {
        _suppressEvents = true;
        _tbFlakes.Value = Math.Clamp(_config.FlakeCount, _tbFlakes.Minimum, _tbFlakes.Maximum);
        _lblFlakesVal.Text = _tbFlakes.Value.ToString();

        _tbSpeed.Value = Math.Clamp((int)MathF.Round(_config.SnowSpeed * 10f), _tbSpeed.Minimum, _tbSpeed.Maximum);
        _lblSpeedVal.Text = $"{_config.SnowSpeed:0.0}x";

        _tbWind.Value = Math.Clamp((int)MathF.Round(_config.WindStrength * 10f), _tbWind.Minimum, _tbWind.Maximum);
        _lblWindVal.Text = $"{_config.WindStrength:0.0}x";

        _tbWindowSnow.Value = Math.Clamp((int)_config.MaxWindowSnow, _tbWindowSnow.Minimum, _tbWindowSnow.Maximum);
        _lblWindowSnowVal.Text = $"{_tbWindowSnow.Value} px";

        _tbGroundSnow.Value = Math.Clamp((int)_config.MaxGroundSnow, _tbGroundSnow.Minimum, _tbGroundSnow.Maximum);
        _lblGroundSnowVal.Text = $"{_tbGroundSnow.Value} px";

        _tbBrightness.Value = Math.Clamp((int)MathF.Round(_config.LightsBrightness * 10f), _tbBrightness.Minimum, _tbBrightness.Maximum);
        _lblBrightnessVal.Text = $"{(int)(_config.LightsBrightness * 100)}%";

        _cmbLights.SelectedIndex = Math.Clamp((int)_config.LightsTheme, 0, 3);
        _chkWindowStack.Checked = _config.StackOnWindows;
        _chkDesktopStack.Checked = _config.StackOnDesktop;
        _chkHideFullscreen.Checked = _config.HideInFullscreen;
        _chkMouseBreeze.Checked = _config.MouseBreeze;
        _chkFrost.Checked = _config.FrostVignette;
        _chkCrystals.Checked = _config.CrystalFlakes;
        _chkPersist.Checked = _config.PersistSettings;
        _chkAutoStart.Checked = AppConfig.IsAutoStartEnabled();
        _suppressEvents = false;
    }

    private void ApplyPreset(int flakes, float speed, float wind, float winMax, float groundMax)
    {
        _config.FlakeCount = flakes;
        _config.SnowSpeed = speed;
        _config.WindStrength = wind;
        _config.MaxWindowSnow = winMax;
        _config.MaxGroundSnow = groundMax;
        LoadValues();
        NotifyChanged();
    }

    private void NotifyChanged()
    {
        _config.Save();
        _onConfigChanged();
    }
}
