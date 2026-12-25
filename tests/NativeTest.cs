// NativeTest.cs: checks the native driver's logic against the app the user already tuned (Core.cs).
using System;
using System.Runtime.InteropServices;

class NativeTest {
    const string D = "padtest.dll"; const CallingConvention C = CallingConvention.Cdecl;
    [DllImport(D, CallingConvention = C)] static extern int Level(int s, int w, int p);
    [DllImport(D, CallingConvention = C)] static extern void Motors(int s, int w, int p, out byte m, out byte b);
    [DllImport(D, CallingConvention = C)] static extern void Translate(byte[] raw, byte[] o);
    [DllImport(D, CallingConvention = C)] static extern int Rumble(byte[] r, int n, out byte s, out byte w, out uint ms);
    [DllImport(D, CallingConvention = C)] static extern int Descriptor(out IntPtr d);
    static int fails;
    static void Check(string n, bool ok, string x) { Console.WriteLine((ok ? "PASS  " : "FAIL  ") + n + "  " + x); if (!ok) fails++; }

    static int Main() {
        int bad = 0, count = 0;
        for (int s = 0; s < 256; s++) for (int w = 0; w < 256; w++) for (int p = 0; p <= 300; p += 4) {
            byte m, b; Motors(s, w, p, out m, out b); var a = RealPad.Motors((byte)s, (byte)w, p);
            count++; if (m != a[0] || b != a[1]) bad++;
        }
        Check("rumble identical to the app", bad == 0, count + " combinations, " + bad + " differ");
        bad = 0; for (int p = 2; p <= 300; p++) if (Level(0, 255, p) != Math.Max(1, Level(255, 0, p) / 2)) bad++;
        Check("weak is 50% of strong at every slider setting", bad == 0, "");

        // Every button/hat pattern plus random sticks, against the app's default mapping.
        var map = new Mapping(); var rnd = new Random(1); string first = ""; bad = count = 0;
        for (int hi = 0; hi < 256; hi++) for (int lo = 0; lo < 256; lo++) {
            var raw = new byte[8]; rnd.NextBytes(raw); raw[5] = (byte)hi; raw[6] = (byte)lo;
            var app = new byte[9]; raw.CopyTo(app, 1); XState x = map.Convert_(app);
            var o = new byte[17]; Translate(raw, o); count++;
            ushort want = 0; int[] bits = { 0x1000, 0x2000, 0x4000, 0x8000, 0x100, 0x200, 0x20, 0x10, 0x40, 0x80 }; int btn = o[12] | o[13] << 8;
            for (int i = 0; i < 10; i++) if ((btn >> i & 1) != 0) want |= (ushort)bits[i];
            int[] hats = { 0, 1, 9, 8, 10, 2, 6, 4, 5 }; want |= (ushort)hats[o[14]];
            bool ok = want == x.Buttons && (o[8] | o[9] << 8) == (x.LT > 0 ? 1023 : 0) && (o[10] | o[11] << 8) == (x.RT > 0 ? 1023 : 0);
            short[] ax = { x.LX, (short)-x.LY, x.RX, (short)-x.RY }; // HID sticks run downwards, XInput upwards
            for (int i = 0; i < 4; i++) if (Math.Abs((o[i * 2] | o[i * 2 + 1] << 8) - 32768 - ax[i]) > 260) ok = false;
            if (!ok) { bad++; if (first == "") first = BitConverter.ToString(raw) + " -> " + BitConverter.ToString(o); }
        }
        Check("buttons, D-pad, sticks, triggers identical to the app", bad == 0, count + " reports, " + bad + " differ " + first);

        byte rs, rw; uint ms;
        Check("rumble request, full strong", Rumble(new byte[] { 15, 0, 0, 100, 0, 255, 0, 0 }, 8, out rs, out rw, out ms) == 1 && rs == 255 && rw == 0 && ms == 2550, rs + "/" + rw + " " + ms + " ms");
        Check("rumble request, with leading ID byte", Rumble(new byte[] { 0, 15, 0, 0, 0, 100, 10, 0, 1 }, 9, out rs, out rw, out ms) == 1 && rs == 0 && rw == 255 && ms == 200, rs + "/" + rw + " " + ms + " ms");
        Check("rumble request, no duration is capped", Rumble(new byte[] { 15, 0, 0, 50, 0, 0, 0, 0 }, 8, out rs, out rw, out ms) == 1 && ms == 5000, ms + " ms");
        Check("rumble request, too short is refused", Rumble(new byte[4], 4, out rs, out rw, out ms) == 0, "");

        // Walk the HID descriptor: report sizes must match what the driver sends and parses.
        IntPtr dp; int n = Descriptor(out dp); var d = new byte[n]; Marshal.Copy(dp, d, 0, n);
        int inBits = 0, outBits = 0, size = 0, cnt = 0, depth = 0, i2 = 0; bool ids = false;
        while (i2 < n) {
            int t = d[i2] & 0xFC, len = d[i2] & 3; if (len == 3) len = 4; int v = 0;
            for (int k = 0; k < len; k++) v |= d[i2 + 1 + k] << (8 * k);
            if (t == 0x74) size = v; else if (t == 0x94) cnt = v; else if (t == 0x84) ids = true;
            else if (t == 0x80) inBits += size * cnt; else if (t == 0x90) outBits += size * cnt;
            else if (t == 0xA0) depth++; else if (t == 0xC0) depth--;
            i2 += 1 + len;
        }
        Check("HID descriptor well formed", i2 == n && depth == 0 && !ids && inBits == 17 * 8 && outBits == 8 * 8, n + " bytes, input " + inBits / 8.0 + ", output " + outBits / 8.0);
        Console.WriteLine(fails == 0 ? "ALL PASSED" : fails + " FAILED");
        return fails;
    }
}
