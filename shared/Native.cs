// Native.cs: small Win32 helpers shared by the settings window, the tests and the legacy app:
// find a device interface, open it, and send it a control request.
using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

static class Native {
    [StructLayout(LayoutKind.Sequential)]
    public struct IfData { public int cb; public Guid g; public int flags; public IntPtr r; }

    [DllImport("hid.dll")] public static extern void HidD_GetHidGuid(out Guid g);
    [DllImport("hid.dll", SetLastError = true)] public static extern bool HidD_SetOutputReport(SafeFileHandle h, byte[] b, int n);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] static extern IntPtr SetupDiGetClassDevsW(ref Guid g, IntPtr e, IntPtr h, int f);
    [DllImport("setupapi.dll")] static extern bool SetupDiEnumDeviceInterfaces(IntPtr s, IntPtr d, ref Guid g, int i, ref IfData o);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] static extern bool SetupDiGetDeviceInterfaceDetailW(IntPtr s, ref IfData i, IntPtr d, int n, out int req, IntPtr x);
    [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr s);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern SafeFileHandle CreateFileW(string p, uint access, uint share, IntPtr sec, uint disp, uint flags, IntPtr t);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool DeviceIoControl(SafeFileHandle h, uint code, IntPtr i, int ni, IntPtr o, int no, IntPtr ret, IntPtr ov);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GetOverlappedResult(SafeFileHandle h, IntPtr ov, out int n, bool wait);

    // Device path of the first present interface whose path contains `match` (null = any).
    public static string FindInterface(Guid g, string match) {
        IntPtr set = SetupDiGetClassDevsW(ref g, IntPtr.Zero, IntPtr.Zero, 0x12); // PRESENT | DEVICEINTERFACE
        try {
            for (int i = 0; ; i++) {
                var d = new IfData(); d.cb = Marshal.SizeOf(typeof(IfData));
                if (!SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref g, i, ref d)) return null;
                int n; SetupDiGetDeviceInterfaceDetailW(set, ref d, IntPtr.Zero, 0, out n, IntPtr.Zero);
                IntPtr m = Marshal.AllocHGlobal(n);
                try {
                    Marshal.WriteInt32(m, IntPtr.Size == 8 ? 8 : 6);
                    if (!SetupDiGetDeviceInterfaceDetailW(set, ref d, m, n, out n, IntPtr.Zero)) continue;
                    string p = Marshal.PtrToStringUni(new IntPtr(m.ToInt64() + 4));
                    if (match == null || p.ToLowerInvariant().Contains(match)) return p;
                } finally { Marshal.FreeHGlobal(m); }
            }
        } finally { SetupDiDestroyDeviceInfoList(set); }
    }

    public static SafeFileHandle Open(string path) {
        var h = CreateFileW(path, 0xC0000000, 3, IntPtr.Zero, 3, 0x40000000, IntPtr.Zero); // RW, shared, overlapped
        if (h.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error());
        return h;
    }

    // Waits for the IOCTL to finish. Returns 0 or the Win32 error code; `buf` receives any output.
    public static int Ioctl(SafeFileHandle h, uint code, byte[] buf, bool wantOutput) {
        IntPtr mem = Marshal.AllocHGlobal(buf.Length);
        IntPtr ov = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(NativeOverlapped)));
        using (var ev = new ManualResetEvent(false)) {
            try {
                Marshal.Copy(buf, 0, mem, buf.Length);
                var o = new NativeOverlapped(); o.EventHandle = ev.SafeWaitHandle.DangerousGetHandle();
                Marshal.StructureToPtr(o, ov, false);
                bool ok = DeviceIoControl(h, code, mem, buf.Length, wantOutput ? mem : IntPtr.Zero, wantOutput ? buf.Length : 0, IntPtr.Zero, ov);
                int err = ok ? 0 : Marshal.GetLastWin32Error();
                if (err == 997) { // ERROR_IO_PENDING
                    int n;
                    err = GetOverlappedResult(h, ov, out n, true) ? 0 : Marshal.GetLastWin32Error();
                }
                if (err == 0 && wantOutput) Marshal.Copy(mem, buf, 0, buf.Length);
                return err;
            } finally { Marshal.FreeHGlobal(mem); Marshal.FreeHGlobal(ov); }
        }
    }
}
