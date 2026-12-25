// UsbPort.cs: restarts the controller's USB port, the same as unplugging it and plugging it back in.
// Needed when another program holds the controller open, because Windows then postpones a driver change.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

static class UsbPort {
    const string PadId = @"USB\VID_0079&PID_0006";
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Get_Device_ID_List_SizeW(out int len, string filter, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Get_Device_ID_ListW(string filter, [Out] char[] buf, int len, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Locate_DevNodeW(out uint node, string id, uint flags);
    [DllImport("cfgmgr32.dll")] static extern int CM_Get_Parent(out uint parent, uint node, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Get_Device_IDW(uint node, StringBuilder id, int len, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Get_DevNode_Registry_PropertyW(uint node, uint prop, IntPtr type, out uint value, ref int len, uint flags);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern SafeFileHandle CreateFileW(string p, uint access, uint share, IntPtr sec, uint disp, uint flags, IntPtr t);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool DeviceIoControl(SafeFileHandle h, uint code, uint[] i, int ni, [Out] uint[] o, int no, out int ret, IntPtr ov);

    public static List<string> Pads() {
        var l = new List<string>(); int n; const uint flags = 0x101; // by enumerator + present only
        if (CM_Get_Device_ID_List_SizeW(out n, PadId, flags) != 0 || n < 2) return l;
        var b = new char[n];
        if (CM_Get_Device_ID_ListW(PadId, b, n, flags) != 0) return l;
        foreach (string s in new string(b).Split('\0')) if (s != "") l.Add(s);
        return l;
    }

    // True if every connected controller was restarted and came back.
    public static bool RestartPads() {
        var pads = Pads();
        foreach (string id in pads) {
            uint node, hub, port; int len = 4; var hubId = new StringBuilder(400);
            if (CM_Locate_DevNodeW(out node, id, 0) != 0 || CM_Get_Parent(out hub, node, 0) != 0 || CM_Get_Device_IDW(hub, hubId, 400, 0) != 0) return false;
            if (CM_Get_DevNode_Registry_PropertyW(node, 0x1D, IntPtr.Zero, out port, ref len, 0) != 0) return false; // address = port number
            string path = @"\\?\" + hubId.ToString().Replace('\\', '#') + "#{f18a0e88-c30c-11d0-8815-00a0c906bed8}";
            using (var h = CreateFileW(path, 0x40000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero)) {
                if (h.IsInvalid) return false;
                var io = new uint[] { port, 0 }; int ret;
                if (!DeviceIoControl(h, 0x220444, io, 8, io, 8, out ret, IntPtr.Zero) || io[1] != 0) return false; // IOCTL_USB_HUB_CYCLE_PORT
            }
        }
        Thread.Sleep(1500);
        for (int i = 0; i < 20 && Pads().Count < pads.Count; i++) Thread.Sleep(500);
        Thread.Sleep(1500); // let the new driver settle
        return Pads().Count >= pads.Count;
    }
}
