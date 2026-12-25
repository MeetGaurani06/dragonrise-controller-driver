// Setup.cs: single-file installer. The signed driver, its certificate and the settings window are embedded.
// Command line: /install or /uninstall, with optional /quiet and /log <file>.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

static class Installer {
    const string AppName = "DragonRise Controller Driver", Version = "1.1.0";
    const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\DragonRiseController";
    const string Catalog = "ucomxpad.cat"; // name that identifies our package in the driver store
    static readonly string Programs = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
    public static readonly string Dir = Path.Combine(Programs, "DragonRise Controller");
    static readonly string SetupCopy = Path.Combine(Dir, "DragonRiseSetup.exe");
    public static readonly string SettingsExe = Path.Combine(Dir, "ControllerSettings.exe");
    static readonly string Shortcut = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), "DragonRise Controller Settings.lnk");
    static readonly string System32 = Environment.GetFolderPath(Environment.SpecialFolder.System);

    static byte[] Embedded(string name) {
        using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name)) {
            if (s == null) throw new Exception("This setup file is damaged (" + name + " is missing).");
            var m = new MemoryStream(); s.CopyTo(m); return m.ToArray();
        }
    }

    static int Run(string exe, string args, Action<string> log) {
        var i = new ProcessStartInfo(Path.Combine(System32, exe), args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
        using (var p = Process.Start(i)) {
            string line; while ((line = p.StandardOutput.ReadLine()) != null) if (line.Trim() != "") log("  " + line.Trim());
            p.WaitForExit(); return p.ExitCode;
        }
    }

    // Our driver packages in Windows' driver store (oemNN.inf).
    public static List<string> Packages() {
        var l = new List<string>();
        string inf = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "INF");
        foreach (string f in Directory.GetFiles(inf, "oem*.inf"))
            try { if (File.ReadAllText(f).IndexOf(Catalog, StringComparison.OrdinalIgnoreCase) >= 0) l.Add(Path.GetFileName(f)); } catch (IOException) { }
        return l;
    }

    // Adds or removes our certificate in the machine's trust lists. Returns the stores that changed.
    static List<StoreName> Trust(X509Certificate2 cert, bool add, IEnumerable<StoreName> stores) {
        var changed = new List<StoreName>();
        foreach (var n in stores) {
            var s = new X509Store(n, StoreLocation.LocalMachine); s.Open(OpenFlags.ReadWrite);
            try {
                bool there = s.Certificates.Find(X509FindType.FindByThumbprint, cert.Thumbprint, false).Count > 0;
                if (add && !there) { s.Add(cert); changed.Add(n); }
                if (!add && there) { s.Remove(cert); changed.Add(n); }
            } finally { s.Close(); }
        }
        return changed;
    }
    static readonly StoreName[] Stores = { StoreName.Root, StoreName.TrustedPublisher };

    static void CloseSettings() {
        foreach (string n in new[] { "ControllerSettings" })
            foreach (var p in Process.GetProcessesByName(n)) try { if (!p.CloseMainWindow() || !p.WaitForExit(2000)) p.Kill(); p.WaitForExit(2000); } catch (Exception) { }
    }

    static void CheckWindows() {
        string arch = (string)Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Session Manager\Environment", "PROCESSOR_ARCHITECTURE", "");
        int build; int.TryParse((string)Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion", "CurrentBuildNumber", "0"), out build);
        if (arch != "AMD64" || build < 19041) throw new Exception("This driver needs 64-bit (x64) Windows 11, or Windows 10 version 2004 or later.");
        foreach (string f in new[] { @"drivers\vhf.sys", @"drivers\xinputhid.sys", @"drivers\WUDFRd.sys", "vhfum.dll" })
            if (!File.Exists(Path.Combine(System32, f))) throw new Exception("This copy of Windows is missing a part the driver needs: " + Path.GetFileName(f));
    }

    public static void Install(Action<string> log) {
        CheckWindows();
        var cert = new X509Certificate2(Embedded("driver.cer"));
        bool hadDriver = Packages().Count > 0, reboot = false;
        var trusted = new List<StoreName>();
        string pkg = Path.Combine(Dir, "package"); // under Program Files, so only administrators can touch it
        try {
            CloseSettings();
            Directory.CreateDirectory(pkg);
            foreach (string f in new[] { "ucomxpad.inf", "ucomxpad.cat", "ucomxpad.dll" }) File.WriteAllBytes(Path.Combine(pkg, f), Embedded(f));
            log("Trusting the driver's certificate...");
            trusted = Trust(cert, true, Stores);
            log("Installing the driver...");
            int code = Run("pnputil.exe", "/add-driver \"" + Path.Combine(pkg, "ucomxpad.inf") + "\" /install", log);
            reboot = code == 3010; // 259 = fine, but no controller plugged in or already up to date
            if (code != 0 && code != 259 && code != 3010) throw new Exception("Windows refused the driver (code " + code + ").");
            if (Packages().Count == 0) throw new Exception("Windows did not keep the driver.");
            log("Adding the settings window...");
            File.WriteAllBytes(SettingsExe, Embedded("settings.exe"));
            string self = Assembly.GetExecutingAssembly().Location;
            if (!string.Equals(self, SetupCopy, StringComparison.OrdinalIgnoreCase)) File.Copy(self, SetupCopy, true);
            MakeShortcut();
            using (var k = Registry.LocalMachine.CreateSubKey(UninstallKey)) {
                k.SetValue("DisplayName", AppName); k.SetValue("DisplayVersion", Version); k.SetValue("Publisher", "DragonRise Controller Project");
                k.SetValue("DisplayIcon", SettingsExe); k.SetValue("InstallLocation", Dir);
                k.SetValue("UninstallString", "\"" + SetupCopy + "\" /uninstall"); k.SetValue("QuietUninstallString", "\"" + SetupCopy + "\" /uninstall /quiet");
                k.SetValue("NoModify", 1); k.SetValue("NoRepair", 1);
            }
        } catch (Exception) {
            log("Something went wrong. Undoing...");
            if (!hadDriver) {
                foreach (string p in Packages()) Run("pnputil.exe", "/delete-driver " + p + " /uninstall /force", log);
                Trust(cert, false, trusted);
                RemoveFiles();
            }
            throw;
        } finally { try { Directory.Delete(pkg, true); } catch (Exception) { } }
        Finish(reboot, "Installed. Plug the controller in and turn on its ANALOG light.", log);
    }

    // `pending`: Windows postponed the switch because another program was using the controller.
    static void Finish(bool pending, string done, Action<string> log) {
        if (pending && UsbPort.Pads().Count > 0) {
            log("Another program is using the controller. Restarting its USB port...");
            if (!UsbPort.RestartPads()) { log(done); log("LAST STEP: unplug the controller and plug it back in."); return; }
        }
        log(done);
    }

    static void MakeShortcut() {
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
        dynamic l = shell.CreateShortcut(Shortcut);
        l.TargetPath = SettingsExe; l.WorkingDirectory = Dir; l.Description = "Rumble strength and rumble test"; l.Save();
    }

    static void RemoveFiles() {
        try { File.Delete(Shortcut); } catch (Exception) { }
        Registry.LocalMachine.DeleteSubKeyTree(UninstallKey, false);
        foreach (string f in new[] { SettingsExe, SetupCopy }) try { File.Delete(f); } catch (Exception) { }
        try { Directory.Delete(Dir); } catch (Exception) { }
        // Uninstalling from the installed copy: it cannot delete itself while running, so finish just after it exits.
        if (File.Exists(SetupCopy))
            Process.Start(new ProcessStartInfo(Path.Combine(System32, "cmd.exe"), "/c ping -n 4 127.0.0.1 >nul & del /f /q \"" + SetupCopy + "\" & rmdir \"" + Dir + "\"")
                { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = System32 });
    }

    public static void Uninstall(Action<string> log) {
        CloseSettings();
        log("Removing the driver...");
        int bad = 0; bool pending = false;
        foreach (string p in Packages()) { int c = Run("pnputil.exe", "/delete-driver " + p + " /uninstall /force", log); if (c == 3010) pending = true; else if (c != 0) bad = c; }
        if (bad != 0) throw new Exception("Windows could not remove the driver (code " + bad + "). Unplug the controller and try again.");
        log("Removing the certificate...");
        Trust(new X509Certificate2(Embedded("driver.cer")), false, Stores);
        Run("pnputil.exe", "/scan-devices", log);
        RemoveFiles();
        Finish(pending, "Removed. The controller is back on Windows' standard driver.", log);
    }
}

class SetupForm : Form {
    readonly Label title = new Label(), info = new Label(), state = new Label();
    readonly Button install = new Button(), remove = new Button(), settings = new Button();
    readonly TextBox box = new TextBox();

    SetupForm() {
        Text = "DragonRise Controller Driver Setup"; ClientSize = new Size(520, 400);
        FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false; StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(28, 30, 36); ForeColor = Color.White; Font = new Font("Segoe UI", 10);
        title.Text = "DragonRise USB controller (0079:0006)"; title.Font = new Font("Segoe UI", 14, FontStyle.Bold); title.SetBounds(16, 12, 488, 30);
        info.Text = "Makes the controller work as an Xbox pad, with rumble. Nothing else is needed.\r\n\r\n" +
            "This is a home-made driver. Installing it adds its own certificate to this PC's trusted list; uninstalling removes it again.";
        info.SetBounds(16, 48, 488, 84);
        state.SetBounds(16, 136, 488, 24);
        Btn(install, "Install", 16, delegate { Work(Installer.Install); });
        Btn(remove, "Uninstall", 182, delegate { Work(Installer.Uninstall); });
        // Started through Explorer so the settings window does not run as administrator.
        Btn(settings, "Open settings", 348, delegate { Process.Start("explorer.exe", "\"" + Installer.SettingsExe + "\""); });
        box.Multiline = true; box.ReadOnly = true; box.ScrollBars = ScrollBars.Vertical; box.SetBounds(16, 224, 488, 160);
        box.BackColor = Color.FromArgb(20, 21, 26); box.ForeColor = Color.Gainsboro; box.BorderStyle = BorderStyle.FixedSingle; box.Font = new Font("Consolas", 9);
        Controls.AddRange(new Control[] { title, info, state, box });
        ShowState();
    }

    void Btn(Button b, string t, int x, EventHandler click) {
        b.Text = t; b.SetBounds(x, 168, 156, 42); b.FlatStyle = FlatStyle.Flat; b.Click += click; Controls.Add(b);
    }

    void ShowState() {
        bool on = Installer.Packages().Count > 0;
        state.Text = on ? "Status: installed" : "Status: not installed"; state.ForeColor = on ? Color.LightGreen : Color.Gold;
        install.Text = on ? "Reinstall" : "Install"; install.Enabled = true; remove.Enabled = on; settings.Enabled = File.Exists(Installer.SettingsExe);
    }

    void Log(string s) { BeginInvoke((Action)delegate { box.AppendText(s + "\r\n"); }); }

    void Work(Action<Action<string>> job) {
        install.Enabled = remove.Enabled = settings.Enabled = false; box.Clear(); state.Text = "Working..."; state.ForeColor = Color.White;
        ThreadPool.QueueUserWorkItem(delegate {
            try { job(Log); } catch (Exception e) { Log("FAILED: " + e.Message); }
            BeginInvoke((Action)ShowState);
        });
    }

    [STAThread]
    static int Main(string[] a) {
        bool inst = Array.IndexOf(a, "/install") >= 0, un = Array.IndexOf(a, "/uninstall") >= 0, quiet = Array.IndexOf(a, "/quiet") >= 0;
        int li = Array.IndexOf(a, "/log"); string file = li >= 0 && li + 1 < a.Length ? a[li + 1] : null;
        bool first;
        using (new Mutex(true, "DragonRiseControllerSetup", out first)) {
            if (!first) return 2;
            if (quiet && (inst || un)) {
                Action<string> log = delegate(string s) { if (file != null) File.AppendAllText(file, s + "\r\n"); };
                try { if (un) Installer.Uninstall(log); else Installer.Install(log); return 0; }
                catch (Exception e) { log("FAILED: " + e.Message); return 1; }
            }
            Application.EnableVisualStyles();
            var f = new SetupForm();
            if (un) f.Shown += delegate {
                if (MessageBox.Show(f, "Remove the DragonRise controller driver?", f.Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes) f.Work(Installer.Uninstall);
            };
            Application.Run(f);
            return 0;
        }
    }
}
