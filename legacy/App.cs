// App.cs: window with live view, rumble test and button setup. Minimises to the tray.
using System;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;

class App : Form {
    static readonly string MapFile = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "mapping.txt");
    static readonly string RumbleFile = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "rumble.txt");
    static readonly string[,] Steps = {
        {"A", "Press the BOTTOM face button (3)"}, {"B", "Press the RIGHT face button (2)"},
        {"X", "Press the LEFT face button (4)"}, {"Y", "Press the TOP face button (1)"},
        {"LB", "Press the UPPER LEFT shoulder button"}, {"RB", "Press the UPPER RIGHT shoulder button"},
        {"LT", "Press the LOWER LEFT shoulder button"}, {"RT", "Press the LOWER RIGHT shoulder button"},
        {"Back", "Press SELECT"}, {"Start", "Press START"},
        {"LS", "Click the LEFT stick in"}, {"RS", "Click the RIGHT stick in"},
        {"LX", "Push the LEFT stick fully RIGHT"}, {"LY", "Push the LEFT stick fully UP"},
        {"RX", "Push the RIGHT stick fully RIGHT"}, {"RY", "Push the RIGHT stick fully UP"} };

    readonly RealPad pad = new RealPad();
    VirtualPad virt;
    Mapping map = Mapping.Load(MapFile);
    volatile byte[] raw = new byte[] { 0, 128, 128, 0, 128, 128, 0x0F, 0, 0 };
    XState state;
    byte bigMotor, smallMotor;

    int step = -1;            // current setup step, -1 = not in setup
    bool waitRelease;
    Mapping pending;

    readonly Label status = new Label(), prompt = new Label(), power = new Label();
    readonly TrackBar slider = new TrackBar();
    readonly Button strongBtn = new Button(), weakBtn = new Button(), setupBtn = new Button(), skipBtn = new Button();
    readonly NotifyIcon tray = new NotifyIcon();
    readonly System.Windows.Forms.Timer ui = new System.Windows.Forms.Timer();

    App() {
        Text = "UCOM controller driver"; ClientSize = new Size(560, 456);
        FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false; DoubleBuffered = true;
        BackColor = Color.FromArgb(28, 30, 36); ForeColor = Color.White; Font = new Font("Segoe UI", 10);
        status.SetBounds(16, 12, 528, 24);
        prompt.SetBounds(16, 292, 528, 44); prompt.Font = new Font("Segoe UI", 12, FontStyle.Bold); prompt.ForeColor = Color.Gold;
        Place(strongBtn, "Test strong rumble", 16); Place(weakBtn, "Test weak rumble", 152);
        Place(setupBtn, "Set up buttons", 288); Place(skipBtn, "Skip", 424); skipBtn.Enabled = false;
        strongBtn.Click += delegate { TestRumble(255, 0); };
        weakBtn.Click += delegate { TestRumble(0, 255); };
        setupBtn.Click += delegate { if (step >= 0) EndSetup(false); else BeginSetup(); };
        skipBtn.Click += delegate { NextStep(); };
        Controls.Add(status); Controls.Add(prompt);

        power.SetBounds(16, 404, 190, 24);
        slider.SetBounds(206, 398, 340, 45); slider.TabStop = false; slider.AccessibleName = "Rumble strength";
        slider.Minimum = 0; slider.Maximum = RealPad.MaxPercent; slider.TickFrequency = 50; slider.SmallChange = 5; slider.LargeChange = 25;
        int saved; slider.Value = File.Exists(RumbleFile) && int.TryParse(File.ReadAllText(RumbleFile).Trim(), out saved)
            ? Math.Max(0, Math.Min(RealPad.MaxPercent, saved)) : 100;
        ShowPower();
        slider.ValueChanged += delegate { ShowPower(); File.WriteAllText(RumbleFile, slider.Value.ToString()); };
        Controls.Add(power); Controls.Add(slider);

        tray.Icon = SystemIcons.Application; tray.Text = Text; tray.Visible = true;
        var menu = new ContextMenuStrip();
        menu.Items.Add("Open", null, delegate { Restore(); }); menu.Items.Add("Exit", null, delegate { Close(); });
        tray.ContextMenuStrip = menu; tray.DoubleClick += delegate { Restore(); };
        Resize += delegate { if (WindowState == FormWindowState.Minimized) Hide(); };

        virt = new VirtualPad();
        virt.Rumble += delegate(byte big, byte small) { bigMotor = big; smallMotor = small; pad.SetRumble(big, small); };
        pad.Report += OnReport;
        pad.ConnectionChanged += delegate(bool on) { if (!on) { state = new XState(); virt.Submit(state); } };
        pad.Start();
        ui.Interval = 16; ui.Tick += OnTick; ui.Start();
        FormClosed += delegate { ui.Stop(); tray.Visible = false; pad.Dispose(); virt.Dispose(); };
        if (!File.Exists(MapFile)) prompt.Text = "First time: turn on the red ANALOG light, then click \"Set up buttons\".";
    }

    void Place(Button b, string text, int x) {
        b.Text = text; b.SetBounds(x, 346, 128, 38); b.FlatStyle = FlatStyle.Flat; b.Font = new Font("Segoe UI", 9);
        b.TabStop = false; Controls.Add(b);
    }

    void ShowPower() {
        int v = slider.Value; pad.Percent = v;
        power.Text = "Rumble strength:  " + (v == 0 ? "Off" : v == RealPad.MaxPercent ? "MAX" : v + "%");
    }

    void Restore() { Show(); WindowState = FormWindowState.Normal; Activate(); }

    void OnReport(byte[] r) {
        raw = r;
        // During setup games should not see the presses.
        state = step >= 0 ? new XState() : map.Convert_(r);
        virt.Submit(state);
    }

    void TestRumble(byte big, byte small) {
        ThreadPool.QueueUserWorkItem(delegate {
            bigMotor = big; smallMotor = small; bool ok = pad.SetRumble(big, small);
            Thread.Sleep(1000);
            bigMotor = 0; smallMotor = 0; pad.SetRumble(0, 0);
            if (!ok) BeginInvoke((Action)delegate { prompt.Text = "The controller did not accept the rumble command."; });
        });
    }

    void BeginSetup() {
        if (!pad.Connected) { prompt.Text = "Plug the controller in first."; return; }
        pending = new Mapping(); step = 0; waitRelease = true;
        setupBtn.Text = "Cancel setup"; skipBtn.Enabled = true; ShowStep();
    }

    void ShowStep() { prompt.Text = (step + 1) + "/" + Steps.GetLength(0) + "  " + Steps[step, 1]; }

    void NextStep() {
        if (step < 0) return;
        waitRelease = true;
        if (++step >= Steps.GetLength(0)) EndSetup(true); else ShowStep();
    }

    void EndSetup(bool save) {
        if (save) { map = pending; map.Save(MapFile); }
        step = -1; setupBtn.Text = "Set up buttons"; skipBtn.Enabled = false;
        prompt.Text = save ? "Saved. Move everything to check it above." : "Setup cancelled. Nothing changed.";
    }

    static bool AtRest(byte[] r) {
        foreach (int i in new[] { 1, 2, 4, 5 }) if (Math.Abs(r[i] - 128) > 40) return false;
        return (r[6] & 0xF0) == 0 && r[7] == 0;
    }

    void Detect(byte[] r) {
        if (waitRelease) { if (AtRest(r)) waitRelease = false; return; }
        string key = Steps[step, 0];
        if (Array.IndexOf(Mapping.Axes, key) >= 0) {
            int best = 0, dev = 90;
            foreach (int i in new[] { 1, 2, 4, 5 }) if (Math.Abs(r[i] - 128) > dev) { best = i; dev = Math.Abs(r[i] - 128); }
            if (best == 0) return;
            pending.Set(key, best + (r[best] > 128 ? ":+" : ":-"));
        } else {
            int b = (r[6] & 0xF0) != 0 ? 6 : 7, bits = b == 6 ? r[6] & 0xF0 : r[7];
            if (bits == 0) return;
            pending.Set(key, b + ":" + (bits & -bits).ToString("X2"));
        }
        NextStep();
    }

    void OnTick(object o, EventArgs e) {
        status.Text = pad.Connected ? "Controller connected.  Games see: Xbox 360 Controller" : "Controller not found. Plug it in.";
        status.ForeColor = pad.Connected ? Color.LightGreen : Color.Salmon;
        if (step >= 0) Detect(raw);
        if (Visible) Invalidate(new Rectangle(0, 40, 560, 250));
    }

    void Dot(Graphics g, string t, int x, int y, int w, bool on) {
        using (var b = new SolidBrush(on ? Color.LimeGreen : Color.FromArgb(58, 62, 72))) g.FillRectangle(b, x, y, w, 30);
        TextRenderer.DrawText(g, t, Font, new Rectangle(x, y, w, 30), Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }

    void Stick(Graphics g, string t, int x, int y, short sx, short sy, bool click) {
        using (var b = new SolidBrush(click ? Color.DarkGreen : Color.FromArgb(44, 47, 56))) g.FillEllipse(b, x, y, 100, 100);
        g.FillEllipse(Brushes.DeepSkyBlue, x + 42 + sx * 42 / 32768, y + 42 - sy * 42 / 32768, 16, 16);
        TextRenderer.DrawText(g, t, Font, new Point(x + 16, y + 104), Color.Silver);
    }

    protected override void OnPaint(PaintEventArgs e) {
        base.OnPaint(e);
        var g = e.Graphics; g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        var s = state; int b = s.Buttons;
        Dot(g, "LT", 16, 48, 60, s.LT > 0); Dot(g, "LB", 82, 48, 60, (b & 0x100) != 0);
        Dot(g, "Back", 206, 48, 70, (b & 0x20) != 0); Dot(g, "Start", 284, 48, 70, (b & 0x10) != 0);
        Dot(g, "RB", 418, 48, 60, (b & 0x200) != 0); Dot(g, "RT", 484, 48, 60, s.RT > 0);
        Dot(g, "Up", 56, 96, 44, (b & 1) != 0); Dot(g, "Left", 10, 130, 44, (b & 4) != 0);
        Dot(g, "Right", 102, 130, 44, (b & 8) != 0); Dot(g, "Down", 56, 164, 44, (b & 2) != 0);
        Dot(g, "Y", 460, 96, 36, (b & 0x8000) != 0); Dot(g, "X", 420, 130, 36, (b & 0x4000) != 0);
        Dot(g, "B", 500, 130, 36, (b & 0x2000) != 0); Dot(g, "A", 460, 164, 36, (b & 0x1000) != 0);
        Stick(g, "Left stick", 168, 100, s.LX, s.LY, (b & 0x40) != 0);
        Stick(g, "Right stick", 292, 100, s.RX, s.RY, (b & 0x80) != 0);
        TextRenderer.DrawText(g, "Rumble  strong " + bigMotor + "  weak " + smallMotor, Font, new Point(16, 236), Color.Silver);
        TextRenderer.DrawText(g, "Raw  " + BitConverter.ToString(raw, 1), new Font("Consolas", 9), new Point(16, 262), Color.Gray);
    }

    [STAThread]
    static void Main() {
        bool first;
        using (new Mutex(true, "UcomControllerDriver", out first)) {
            if (!first) { MessageBox.Show("The driver is already running. Look for it in the system tray."); return; }
            Application.EnableVisualStyles();
            try { Application.Run(new App()); }
            catch (Exception ex) { MessageBox.Show(ex.Message, "UCOM controller driver"); }
        }
    }
}
