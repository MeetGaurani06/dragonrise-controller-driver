// SelfTest.cs: checks the whole chain through XInput, the API games use.
using System;
using System.Runtime.InteropServices;
using System.Threading;

class SelfTest {
    [StructLayout(LayoutKind.Sequential)] struct XI { public uint packet; public XState pad; }
    [StructLayout(LayoutKind.Sequential)] struct Vib { public ushort left, right; }
    [DllImport("xinput1_4.dll")] static extern int XInputGetState(int i, out XI s);
    [DllImport("xinput1_4.dll")] static extern int XInputSetState(int i, ref Vib v);
    static int fails;
    static void Check(string name, bool ok, string extra) {
        Console.WriteLine((ok ? "PASS  " : "FAIL  ") + name + "  " + extra); if (!ok) fails++;
    }

    static int Main() {
        XI s; var before = new bool[4];
        for (int i = 0; i < 4; i++) before[i] = XInputGetState(i, out s) == 0;
        using (var v = new VirtualPad()) {
            int slot = -1;
            for (int t = 0; t < 50 && slot < 0; t++) { Thread.Sleep(100); for (int i = 0; i < 4; i++) if (!before[i] && XInputGetState(i, out s) == 0) slot = i; }
            Check("virtual Xbox pad visible to XInput", slot >= 0, "slot " + slot);
            if (slot < 0) return 1;

            // Synthetic raw reports through the default mapping, read back through XInput.
            var m = new Mapping();
            var names = new[] { "idle", "face 3 = A", "face 2 = B", "face 4 = X", "face 1 = Y", "d-pad up", "d-pad down-left", "left stick right", "left stick up", "right stick left", "btn 7 = LT", "btn 10 = Start" };
            var raws = new[] { "80 80 00 80 80 0F 00", "80 80 00 80 80 4F 00", "80 80 00 80 80 2F 00", "80 80 00 80 80 8F 00", "80 80 00 80 80 1F 00", "80 80 00 80 80 00 00", "80 80 00 80 80 05 00", "FF 80 00 80 80 0F 00", "80 00 00 80 80 0F 00", "80 80 00 00 80 0F 00", "80 80 00 80 80 0F 04", "80 80 00 80 80 0F 20" };
            var want = new[] { "0 0 0 0 0 0", "1000 0 0 0 0 0", "2000 0 0 0 0 0", "4000 0 0 0 0 0", "8000 0 0 0 0 0", "1 0 0 0 0 0", "6 0 0 0 0 0", "0 0 32767 0 0 0", "0 0 0 32767 0 0", "0 0 0 0 -32767 0", "0 255 0 0 0 0", "10 0 0 0 0 0" };
            for (int k = 0; k < raws.Length; k++) {
                var r = new byte[9]; var p = raws[k].Split(' ');
                for (int i = 0; i < p.Length; i++) r[i + 1] = Convert.ToByte(p[i], 16);
                int err = v.Submit(m.Convert_(r)); Thread.Sleep(40);
                XInputGetState(slot, out s); var q = s.pad;
                string got = q.Buttons.ToString("X") + " " + q.LT + " " + q.LX + " " + q.LY + " " + q.RX + " " + q.RY;
                Check(names[k], err == 0 && got == want[k], got);
            }

            // {strong, weak, slider %} -> {main, boost} bytes sent to the pad.
            var cases = new[] { new[] { 0, 0, 100, 0, 0 }, new[] { 255, 0, 100, 255, 255 }, new[] { 0, 255, 100, 190, 0 }, new[] { 255, 255, 100, 255, 255 },
                new[] { 255, 0, 50, 190, 0 }, new[] { 255, 0, 10, 139, 0 }, new[] { 0, 255, 300, 190, 0 }, new[] { 0, 255, 50, 158, 0 }, new[] { 255, 255, 0, 0, 0 }, new[] { 0, 0, 300, 0, 0 } };
            foreach (var c in cases) {
                var o = RealPad.Motors((byte)c[0], (byte)c[1], c[2]);
                Check("motor map " + c[0] + "/" + c[1] + " at " + c[2] + "%", o[0] == c[3] && o[1] == c[4], "main " + o[0] + " boost " + o[1]);
            }
            bool half = true;
            for (int pc = 2; pc <= RealPad.MaxPercent; pc++)
                if (RealPad.Level(0, 255, pc) != Math.Max(1, RealPad.Level(255, 0, pc) / 2)) half = false;
            Check("weak is 50% of strong at every slider setting", half, "");
            bool rising = true;
            for (int a = 8; a < 256; a++) for (int pc = 1, last = 0; pc <= RealPad.MaxPercent; pc++) {
                var o = RealPad.Motors((byte)a, 0, pc); int sum = o[0] + o[1];
                if (sum < last || o[0] < 127) rising = false; last = sum;
            }
            Check("more slider never means less rumble", rising, "");

            var pad = new RealPad(); int reports = 0;
            pad.Report += delegate { Interlocked.Increment(ref reports); };
            int lastBig = -1, lastSmall = -1; bool wrote = false;
            v.Rumble += delegate(byte a, byte b) { lastBig = a; lastSmall = b; wrote = pad.SetRumble(a, b);
                Console.WriteLine("      {0:HH:mm:ss.fff} rumble message {1}/{2}", DateTime.Now, a, b); };
            pad.Start(); Thread.Sleep(1000);
            Check("real pad streaming", pad.Connected && reports > 0, reports + " reports/s");
            Action<string, ushort, ushort, int, int> rumble = delegate(string n, ushort l, ushort r, int eb, int es) {
                var vib = new Vib(); vib.left = l; vib.right = r; wrote = false;
                Console.WriteLine("      {0:HH:mm:ss.fff} test sends {1}/{2}", DateTime.Now, l >> 8, r >> 8);
                XInputSetState(slot, ref vib); Thread.Sleep(l + r > 0 ? 1200 : 500);
                Check("game rumble -> pad: " + n, lastBig == eb && lastSmall == es && wrote, "motors " + lastBig + "/" + lastSmall + " accepted=" + wrote);
            };
            rumble("strong", 65535, 0, 255, 0); rumble("stop", 0, 0, 0, 0);
            rumble("weak", 0, 65535, 0, 255); rumble("stop", 0, 0, 0, 0);
            // Quick start/stop pairs: a lost "stop" would leave the motor running.
            int stuck = 0;
            for (int i = 0; i < 40; i++) {
                var on = new Vib(); on.left = 65535; var off = new Vib();
                XInputSetState(slot, ref on); if (i % 4 > 0) Thread.Sleep(i % 4 * 4); XInputSetState(slot, ref off);
                Thread.Sleep(120);
                if (lastBig != 0) { stuck++; XInputSetState(slot, ref on); Thread.Sleep(60); XInputSetState(slot, ref off); Thread.Sleep(60); }
            }
            Check("quick start/stop never sticks", stuck == 0, stuck + " of 40 stuck");
            pad.Dispose();
        }
        Console.WriteLine(fails == 0 ? "ALL PASSED" : fails + " FAILED");
        return fails;
    }
}
