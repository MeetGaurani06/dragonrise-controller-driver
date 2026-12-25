// UCOM / DragonRise (USB 0079:0006) gamepad -> virtual Xbox 360 controller.
// Core.cs: talks to the real pad over HID and to the ViGEmBus driver over IOCTLs.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

// State of the emulated Xbox pad, same layout as XInput's XINPUT_GAMEPAD.
struct XState {
    public ushort Buttons; public byte LT, RT; public short LX, LY, RX, RY;
}

// A virtual Xbox 360 pad on ViGEmBus. Closing the handle unplugs it.
class VirtualPad : IDisposable {
    static readonly Guid BusGuid = new Guid("96E42B22-F5E9-42F8-B043-ED0F932F014F");
    static uint Code(uint fn, uint access) { return (0x2Au << 16) | (access << 14) | (fn << 2); }
    static readonly uint PLUGIN = Code(0x801, 2), UNPLUG = Code(0x802, 2), VERSION = Code(0x803, 2),
                         READY = Code(0x804, 2), NOTIFY = Code(0xA01, 3), SUBMIT = Code(0xA02, 2);
    readonly SafeFileHandle h;
    readonly byte[] report = new byte[20];
    int serial;
    volatile bool closed;
    public event Action<byte, byte> Rumble; // strong (left) motor, weak (right) motor

    static byte[] Msg(int size, int second) {
        var b = new byte[size];
        BitConverter.GetBytes(size).CopyTo(b, 0); BitConverter.GetBytes(second).CopyTo(b, 4);
        return b;
    }

    public VirtualPad() {
        string p = Native.FindInterface(BusGuid, null);
        if (p == null) throw new Exception("The ViGEmBus driver is not installed.");
        h = Native.Open(p);
        int err = Native.Ioctl(h, VERSION, Msg(8, 1), false);
        if (err != 0) { h.Close(); throw new Exception("ViGEmBus version mismatch (error " + err + ")."); }
        for (int s = 1; s <= 64; s++) {
            var m = Msg(16, s); // TargetType 0 = Xbox 360 wired
            BitConverter.GetBytes((ushort)0x045E).CopyTo(m, 12); BitConverter.GetBytes((ushort)0x028E).CopyTo(m, 14);
            err = Native.Ioctl(h, PLUGIN, m, false);
            if (err == 0) { serial = s; break; }
        }
        if (serial == 0) { h.Close(); throw new Exception("Could not create the virtual Xbox pad (error " + err + ")."); }
        Native.Ioctl(h, READY, Msg(8, serial), false);
        // The bus starts the pad with random stick values and drops reports equal to its last one
        // (initially all zero), so send a non-zero report first or the sticks drift until first input.
        var nudge = new XState(); nudge.LX = 1;
        Submit(nudge); Submit(new XState());
        var t = new Thread(NotifyLoop); t.IsBackground = true; t.Start();
    }

    void NotifyLoop() {
        while (!closed) {
            var m = Msg(12, serial);
            int err;
            try { err = Native.Ioctl(h, NOTIFY, m, true); } catch (ObjectDisposedException) { return; }
            if (closed) return;
            if (err != 0) { Thread.Sleep(100); continue; }
            var r = Rumble; if (r != null) r(m[8], m[9]);
        }
    }

    public int Submit(XState s) {
        Msg(20, serial).CopyTo(report, 0);
        BitConverter.GetBytes(s.Buttons).CopyTo(report, 8);
        report[10] = s.LT; report[11] = s.RT;
        BitConverter.GetBytes(s.LX).CopyTo(report, 12); BitConverter.GetBytes(s.LY).CopyTo(report, 14);
        BitConverter.GetBytes(s.RX).CopyTo(report, 16); BitConverter.GetBytes(s.RY).CopyTo(report, 18);
        return Native.Ioctl(h, SUBMIT, report, false);
    }

    public void Dispose() {
        if (closed) return;
        closed = true;
        Native.Ioctl(h, UNPLUG, Msg(8, serial), false);
        h.Close();
    }
}

// The physical pad. Report: [0]=id [1]=axis0 [2]=axis1 [3]=unused [4]=axis3 [5]=axis4
// [6]=hat (low nibble) + buttons 1-4 (high nibble) [7]=buttons 5-12 [8]=vendor byte.
class RealPad : IDisposable {
    readonly object wlock = new object();
    SafeFileHandle wh;
    FileStream writer;
    volatile bool closed;
    byte strong, weak;
    Timer keepAlive;
    public volatile bool Connected;
    public event Action<byte[]> Report;
    public event Action<bool> ConnectionChanged;

    public void Start() {
        keepAlive = new Timer(delegate { lock (wlock) if (strong != 0 || weak != 0) Send(); }, null, 1000, 1000);
        var t = new Thread(ReadLoop); t.IsBackground = true; t.Priority = ThreadPriority.AboveNormal; t.Start();
    }

    void ReadLoop() {
        Guid g; Native.HidD_GetHidGuid(out g);
        while (!closed) {
            try {
                string p = Native.FindInterface(g, "vid_0079&pid_0006");
                if (p != null) {
                    using (var fs = new FileStream(Native.Open(p), FileAccess.ReadWrite, 9, true)) {
                        lock (wlock) { wh = Native.Open(p); writer = new FileStream(wh, FileAccess.ReadWrite, 8, true); }
                        SetConnected(true);
                        var buf = new byte[9];
                        while (!closed) {
                            if (fs.Read(buf, 0, 9) < 8) break;
                            var r = Report; if (r != null) r((byte[])buf.Clone());
                        }
                    }
                }
            } catch (IOException) { } catch (Win32Exception) { } catch (UnauthorizedAccessException) { }
            lock (wlock) { if (writer != null) { try { writer.Dispose(); } catch (IOException) { } writer = null; wh = null; } }
            SetConnected(false);
            if (!closed) Thread.Sleep(1000); // unplugged: retry until it comes back
        }
    }

    void SetConnected(bool c) {
        if (Connected == c) return;
        Connected = c;
        var e = ConnectionChanged; if (e != null) e(c);
    }

    public bool SetRumble(byte strongMotor, byte weakMotor) {
        lock (wlock) { strong = strongMotor; weak = weakMotor; return Send(); }
    }

    public const int MaxPercent = 300;
    int percent = 100;
    // User's rumble strength: 0 = off, 100 = normal, MaxPercent = strongest. Applies at once, even mid-rumble.
    public int Percent {
        get { return percent; }
        set { lock (wlock) { percent = Math.Max(0, Math.Min(MaxPercent, value)); if (strong != 0 || weak != 0) Send(); } }
    }

    // Turns a game's two motor levels into this pad's {main, boost} bytes. Measured by feel on the real pad:
    // boost alone = nothing, main 0x0F = nothing, main 0x7F = barely felt, main 0xFF = close to full power
    // even without boost. So main speed carries the difference: it ramps 0x7F..0xFF over the whole range,
    // and boost only joins in over the top half.
    public static byte[] Motors(byte strongMotor, byte weakMotor, int percent) {
        int level = Level(strongMotor, weakMotor, percent);
        if (level == 0) return new byte[] { 0, 0 };
        return new byte[] { (byte)(127 + level * 128 / 255), (byte)(level <= 127 ? 0 : (level - 127) * 255 / 128) };
    }

    // Overall rumble level 0..255. The slider is applied and capped per motor BEFORE halving the weak one,
    // so weak rumble is always 50% of what strong rumble would be at the same slider setting.
    public static int Level(byte strongMotor, byte weakMotor, int percent) {
        if (percent <= 0 || strongMotor + weakMotor / 2 < 8) return 0; // switched off, or too faint to matter
        int s = Math.Min(255, strongMotor * percent / 100), w = Math.Min(255, weakMotor * percent / 100);
        return Math.Max(1, Math.Min(255, s + w / 2));
    }

    // Command bytes as used by the Linux hid-dr driver for this chip.
    bool Send() {
        var m = Motors(strong, weak, percent);
        if (m[0] == 0) return Write(0xF3, 0, 0, 0, 0);
        return Write(0x51, 0, m[1], 0, m[0]) && Write(0xFA, 0xFE, 0, 0, 0);
    }

    public bool Write(params byte[] p) {
        if (writer == null) return false;
        var b = new byte[8]; p.CopyTo(b, 1);
        try { writer.Write(b, 0, 8); writer.Flush(); return true; }
        catch (IOException) { try { return Native.HidD_SetOutputReport(wh, b, 8); } catch (ObjectDisposedException) { return false; } }
    }

    public void Dispose() {
        if (closed) return;
        if (keepAlive != null) keepAlive.Dispose();
        SetRumble(0, 0);
        closed = true;
    }
}

// Which physical input drives which Xbox input. Saved as mapping.txt next to the exe.
// Buttons: "byte:mask" (hex mask). Axes: "byte:+" or "byte:-" (sign = direction of right/up).
class Mapping {
    public static readonly string[] Buttons = { "A", "B", "X", "Y", "LB", "RB", "LT", "RT", "Back", "Start", "LS", "RS" };
    public static readonly string[] Axes = { "LX", "LY", "RX", "RY" };
    static readonly ushort[] Bits = { 0x1000, 0x2000, 0x4000, 0x8000, 0x100, 0x200, 0, 0, 0x20, 0x10, 0x40, 0x80 };
    static readonly ushort[] Hat = { 1, 9, 8, 10, 2, 6, 4, 5 }; // N NE E SE S SW W NW as Up=1 Down=2 Left=4 Right=8
    readonly Dictionary<string, string> map = new Dictionary<string, string>();

    public Mapping() {
        // Printed numbers: 1 top, 2 right, 3 bottom, 4 left.
        string[] d = { "6:40", "6:20", "6:80", "6:10", "7:01", "7:02", "7:04", "7:08", "7:10", "7:20", "7:40", "7:80" };
        for (int i = 0; i < d.Length; i++) map[Buttons[i]] = d[i];
        map["LX"] = "1:+"; map["LY"] = "2:-"; map["RX"] = "4:+"; map["RY"] = "5:-";
    }

    static bool Valid(string key, string v) {
        var p = v.Split(':'); int b, m;
        if (p.Length != 2 || !int.TryParse(p[0], out b)) return false;
        if (Array.IndexOf(Axes, key) >= 0) return b >= 1 && b <= 5 && (p[1] == "+" || p[1] == "-");
        return Array.IndexOf(Buttons, key) >= 0 && (b == 6 || b == 7) &&
               int.TryParse(p[1], System.Globalization.NumberStyles.HexNumber, null, out m) && m >= 0 && m <= 0xFF;
    }

    public void Set(string key, string v) { if (Valid(key, v)) map[key] = v; }

    public static Mapping Load(string file) {
        var m = new Mapping();
        if (File.Exists(file))
            foreach (string line in File.ReadAllLines(file)) {
                int i = line.IndexOf('=');
                if (i > 0) m.Set(line.Substring(0, i).Trim(), line.Substring(i + 1).Trim());
            }
        return m;
    }

    public void Save(string file) {
        var l = new List<string>();
        foreach (var kv in map) l.Add(kv.Key + "=" + kv.Value);
        File.WriteAllLines(file, l.ToArray());
    }

    bool Down(byte[] r, string key) {
        var p = map[key].Split(':');
        return (r[int.Parse(p[0])] & Convert.ToInt32(p[1], 16)) != 0;
    }

    short Axis(byte[] r, string key) {
        var p = map[key].Split(':');
        int d = r[int.Parse(p[0])] - 128;
        if (Math.Abs(d) <= 6) return 0; // absorb jitter around centre
        int v = d > 0 ? d * 32767 / 127 : d * 32767 / 128;
        return (short)(p[1] == "-" ? -v : v);
    }

    public XState Convert_(byte[] r) {
        var s = new XState();
        for (int i = 0; i < Buttons.Length; i++) if (Bits[i] != 0 && Down(r, Buttons[i])) s.Buttons |= Bits[i];
        int hat = r[6] & 0x0F; if (hat < 8) s.Buttons |= Hat[hat];
        s.LT = Down(r, "LT") ? (byte)255 : (byte)0; s.RT = Down(r, "RT") ? (byte)255 : (byte)0; // digital on this pad
        s.LX = Axis(r, "LX"); s.LY = Axis(r, "LY"); s.RX = Axis(r, "RX"); s.RY = Axis(r, "RY");
        return s;
    }
}
