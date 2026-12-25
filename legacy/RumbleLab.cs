// RumbleLab.cs: plays candidate rumble commands so the user can rate how each one feels.
using System;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;

class RumbleLab : Form {
    // Bytes 0-6 of the start command. All but the last are followed by the usual FA FE "go" command.
    static readonly byte[][] Tests = {
        new byte[] { 0x51, 0, 0x00, 0, 0xFF, 0, 0 },          // current "strong"
        new byte[] { 0x51, 0, 0x0A, 0, 0xFF, 0, 0 },          // special value + strong
        new byte[] { 0x51, 0, 0x0A, 0, 0x00, 0, 0 },          // special value alone
        new byte[] { 0x51, 0, 0xFF, 0, 0xFF, 0, 0 },          // both full
        new byte[] { 0x51, 0, 0x0F, 0, 0x00, 0, 0 },          // weak motor, 4-bit range
        new byte[] { 0x51, 0, 0x01, 0, 0x00, 0, 0 },          // weak motor, on/off
        new byte[] { 0x51, 0, 0x0F, 0, 0x0F, 0, 0 },          // both, 4-bit range
        new byte[] { 0x51, 0, 0x00, 0, 0x7F, 0, 0 },          // strong at half
        new byte[] { 0x51, 0xFF, 0x00, 0, 0x00, 0, 0 },       // unused byte 1
        new byte[] { 0x51, 0, 0x00, 0xFF, 0x00, 0, 0 },       // unused byte 3
        new byte[] { 0x51, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF }, // everything on
        new byte[] { 0x51, 0, 0x0A, 0, 0xFF, 0, 0 } };        // special value + strong, no "go"
    static readonly string[] Ratings = { "Nothing", "Weak", "Medium", "Strong" };
    static readonly string OutFile = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "rumble-results.txt");

    readonly RealPad pad = new RealPad();
    readonly string[] result = new string[Tests.Length];
    readonly Button[] play = new Button[Tests.Length];
    readonly Label info = new Label();

    RumbleLab() {
        Text = "UCOM rumble tester"; ClientSize = new Size(560, 70 + Tests.Length * 36);
        FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false; Font = new Font("Segoe UI", 10);
        info.SetBounds(12, 8, 536, 46);
        info.Text = "Hold the controller. Press Play on each row (2 seconds), then pick how it felt. Answers save automatically.";
        Controls.Add(info);
        for (int i = 0; i < Tests.Length; i++) {
            int n = i;
            var row = new Panel(); row.SetBounds(12, 60 + i * 36, 536, 34);
            var b = play[i] = new Button(); b.Text = "Play " + (i + 1); b.SetBounds(0, 1, 100, 30);
            b.Click += delegate { Play(n); };
            row.Controls.Add(b);
            for (int k = 0; k < Ratings.Length; k++) {
                string rating = Ratings[k];
                var r = new RadioButton(); r.Text = rating; r.AutoCheck = true; r.TabStop = false; r.SetBounds(120 + k * 102, 3, 98, 26);
                r.CheckedChanged += delegate { if (r.Checked) { result[n] = rating; Save(); } };
                row.Controls.Add(r);
            }
            Controls.Add(row);
        }
        pad.Start();
        FormClosed += delegate { pad.Dispose(); };
    }

    void Play(int n) {
        foreach (var b in play) b.Enabled = false;
        ThreadPool.QueueUserWorkItem(delegate {
            bool ok = pad.Write(Tests[n]);
            if (n != Tests.Length - 1) ok &= pad.Write(0xFA, 0xFE);
            Thread.Sleep(2000);
            pad.Write(0xF3);
            Thread.Sleep(300);
            if (IsDisposed) return;
            BeginInvoke((Action)delegate {
                foreach (var b in play) b.Enabled = true;
                if (!ok) info.Text = "The controller did not accept test " + (n + 1) + ". Is it plugged in?";
            });
        });
    }

    void Save() {
        var l = new string[Tests.Length];
        for (int i = 0; i < l.Length; i++) l[i] = (i + 1) + "  " + BitConverter.ToString(Tests[i]) + "  " + (result[i] ?? "-");
        File.WriteAllLines(OutFile, l);
    }

    [STAThread] static void Main() { Application.EnableVisualStyles(); Application.Run(new RumbleLab()); }
}
