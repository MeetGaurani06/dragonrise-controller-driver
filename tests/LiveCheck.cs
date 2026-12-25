// LiveCheck.cs: checks the installed native driver through XInput, the API games use.
using System;
using System.Runtime.InteropServices;
using System.Threading;

class LiveCheck {
    [StructLayout(LayoutKind.Sequential)] struct XI { public uint packet; public XState pad; }
    [StructLayout(LayoutKind.Sequential)] struct Vib { public ushort left, right; }
    [DllImport("xinput1_4.dll")] static extern int XInputGetState(int i, out XI s);
    [DllImport("xinput1_4.dll")] static extern int XInputSetState(int i, ref Vib v);
    [DllImport("xinput9_1_0.dll", EntryPoint = "XInputGetState")] static extern int OldGetState(int i, out XI s);
    static readonly Guid Itf = new Guid("7B0C5F0E-3C0B-4B7A-9A55-6E1D2F3A8C41");
    static uint[] State() {
        var b = new byte[24]; string p = Native.FindInterface(Itf, null); if (p == null) return null;
        using (var h = Native.Open(p)) if (Native.Ioctl(h, 0x226000, b, true) != 0) return null;
        var u = new uint[6]; Buffer.BlockCopy(b, 0, u, 0, 24); return u;
    }
    static int Set(uint pc) { using (var h = Native.Open(Native.FindInterface(Itf, null))) return Native.Ioctl(h, 0x22A004, BitConverter.GetBytes(pc), false); }
    static int fails;
    static void Check(string n, bool ok, string x) { Console.WriteLine((ok ? "PASS  " : "FAIL  ") + n + "  " + x); if (!ok) fails++; }

    static int Main(string[] args) {
        if (args.Length == 2 && args[0] == "--percent") return Set(uint.Parse(args[1])); // just set the slider
        var a = State(); Check("driver answers without admin rights", a != null, ""); if (a == null) return 1;
        Thread.Sleep(1000); var b = State();
        Check("virtual Xbox pad started", b[1] == 0, "0x" + b[1].ToString("X8"));
        Check("pad data flowing", b[4] - a[4] > 50 && b[2] == 0, (b[4] - a[4]) + " reports/s, status 0x" + b[2].ToString("X8") + ", out endpoint " + b[5]);
        int slot = -1, n = 0; XI s = new XI(), t;
        for (int i = 0; i < 4; i++) if (XInputGetState(i, out t) == 0) { n++; slot = i; s = t; }
        Check("games see exactly one Xbox pad", n == 1, "slot " + slot); if (slot < 0) return 1;
        Check("older games' XInput sees it too", OldGetState(slot, out t) == 0, "");
        Check("at rest: no buttons, no drift", s.pad.Buttons == 0 && s.pad.LT == 0 && s.pad.RT == 0 && Math.Abs((int)s.pad.LX) < 300 && Math.Abs((int)s.pad.LY) < 300 && Math.Abs((int)s.pad.RX) < 300 && Math.Abs((int)s.pad.RY) < 300,
            s.pad.Buttons + " / " + s.pad.LX + "," + s.pad.LY + "," + s.pad.RX + "," + s.pad.RY);
        foreach (var v in new[] { new[] { 65535, 0 }, new[] { 0, 0 }, new[] { 0, 65535 }, new[] { 0, 0 } }) {
            var x = new Vib(); x.left = (ushort)v[0]; x.right = (ushort)v[1];
            int r = XInputSetState(slot, ref x); Thread.Sleep(v[0] + v[1] > 0 ? 1200 : 700); var q = State();
            Check("game rumble " + (v[0] > 0 ? "strong" : v[1] > 0 ? "weak" : "stop"), r == 0 && q[3] == 0, "sent " + r + ", pad 0x" + q[3].ToString("X8"));
        }
        uint old = b[0]; int e1 = Set(150); uint got = State()[0]; int e2 = Set(old);
        Check("slider setting saves", e1 == 0 && got == 150 && e2 == 0 && State()[0] == old, "codes " + e1 + "/" + e2 + ", now " + old + "%");
        Console.WriteLine(fails == 0 ? "ALL PASSED" : fails + " FAILED"); return fails;
    }
}
