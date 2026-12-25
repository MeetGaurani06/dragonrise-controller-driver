// Settings.cs: rumble strength window for the native driver. The driver does the work and stores the
// setting itself, so this only needs to be opened to change something.
using System;
using System.ComponentModel;
using System.Drawing;
using System.Windows.Forms;
using Microsoft.Win32.SafeHandles;

class Settings : Form {
    static readonly Guid Itf = new Guid("7B0C5F0E-3C0B-4B7A-9A55-6E1D2F3A8C41");
    const uint GET = 0x226000, SET = 0x22A004, TEST = 0x22A008;
    const int Max = 300;
    readonly Label status = new Label(), power = new Label();
    readonly TrackBar slider = new TrackBar();
    readonly Button strong = new Button(), weak = new Button();
    readonly Timer timer = new Timer();
    bool loading, connected;

    Settings() {
        Text = "DragonRise controller settings"; ClientSize = new Size(440, 190);
        FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false;
        BackColor = Color.FromArgb(28, 30, 36); ForeColor = Color.White; Font = new Font("Segoe UI", 10);
        status.SetBounds(16, 14, 408, 42);
        power.SetBounds(16, 66, 190, 24);
        slider.SetBounds(206, 60, 224, 45); slider.Maximum = Max; slider.TickFrequency = 50; slider.SmallChange = 5; slider.LargeChange = 25;
        slider.Value = 100; slider.AccessibleName = "Rumble strength";
        slider.ValueChanged += delegate { ShowPower(); if (!loading) Send(SET, BitConverter.GetBytes(slider.Value)); };
        Btn(strong, "Test strong rumble", 16, 255, 0); Btn(weak, "Test weak rumble", 226, 0, 255);
        Controls.Add(status); Controls.Add(power); Controls.Add(slider);
        ShowPower(); Poll();
        timer.Interval = 1000; timer.Tick += delegate { Poll(); }; timer.Start();
    }

    void Btn(Button b, string text, int x, byte s, byte w) {
        b.Text = text; b.SetBounds(x, 130, 198, 40); b.FlatStyle = FlatStyle.Flat;
        b.Click += delegate { Send(TEST, new[] { s, w }); };
        Controls.Add(b);
    }

    void ShowPower() { int v = slider.Value; power.Text = "Rumble strength:  " + (v == 0 ? "Off" : v == Max ? "MAX" : v + "%"); }

    // Returns 0, a Win32 error, or -1 if the driver is not there.
    static int Call(uint code, byte[] buf, bool output) {
        string p = Native.FindInterface(Itf, null);
        if (p == null) return -1;
        try { using (SafeFileHandle h = Native.Open(p)) return Native.Ioctl(h, code, buf, output); }
        catch (Win32Exception e) { return e.NativeErrorCode; }
    }

    void Send(uint code, byte[] data) {
        int err = Call(code, data, false);
        if (err != 0) Say(err < 0 ? "Controller not found." : "The driver refused that (error " + err + ").", false);
    }

    void Say(string t, bool ok) { status.Text = t; status.ForeColor = ok ? Color.LightGreen : Color.Salmon; }

    void Poll() {
        var s = new byte[24]; // Percent, VhfStatus, SubmitStatus, RumbleStatus, Reports, HasOutPipe
        int err = Call(GET, s, true);
        bool ok = err == 0;
        slider.Enabled = strong.Enabled = weak.Enabled = ok;
        if (!ok) { connected = false; Say(err < 0 ? "Controller not found. Plug it in, or install the native driver." : "Could not talk to the driver (error " + err + ").", false); return; }
        if (!connected) { // first contact: show what the driver has stored
            loading = true; slider.Value = Math.Min(Max, (int)BitConverter.ToUInt32(s, 0)); loading = false; connected = true;
        }
        uint vhf = BitConverter.ToUInt32(s, 4), submit = BitConverter.ToUInt32(s, 8);
        if (vhf != 0) Say("Driver loaded, but the Xbox type pad could not start (0x" + vhf.ToString("X8") + ").", false);
        else if (submit != 0 && BitConverter.ToUInt32(s, 16) > 0) Say("Driver loaded, but input is not getting through (0x" + submit.ToString("X8") + ").", false);
        else Say("Controller connected. You can close this window.", true);
    }

    [STAThread] static void Main() { Application.EnableVisualStyles(); Application.Run(new Settings()); }
}
