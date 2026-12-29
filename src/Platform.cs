// Everything that talks to Windows itself: shortcuts, the screen, the registry,
// running processes, elevation, the mouse setting and robocopy. Each call is
// defensive: if Windows won't answer, we fall back to a safe "don't know".
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32;

namespace TvCheckup
{
    public sealed class ShortcutInfo
    {
        public string Path, Target, Arguments, WorkDir = "";
        public bool RunAsAdmin;     // the shortcut's Advanced > "Run as administrator" box
    }

    public static class Platform
    {
        // ------------------------------------------------------------ shortcuts
        static object NewShell()
        {
            Type t = Type.GetTypeFromProgID("WScript.Shell");
            return t == null ? null : Activator.CreateInstance(t);
        }
        static object Call(object o, string name, params object[] args) { return o.GetType().InvokeMember(name, BindingFlags.InvokeMethod, null, o, args); }
        static object GetProp(object o, string name) { return o.GetType().InvokeMember(name, BindingFlags.GetProperty, null, o, null); }
        static void SetProp(object o, string name, object v) { o.GetType().InvokeMember(name, BindingFlags.SetProperty, null, o, new[] { v }); }

        public static List<ShortcutInfo> GetGameShortcuts(string exeName, string skipFolderName)
        {
            var found = new List<ShortcutInfo>();
            object shell;
            try { shell = NewShell(); } catch { return found; }
            if (shell == null) return found;
            var places = new[] { Environment.SpecialFolder.Desktop, Environment.SpecialFolder.CommonDesktopDirectory, Environment.SpecialFolder.StartMenu, Environment.SpecialFolder.CommonStartMenu };
            foreach (var place in places)
            {
                string dir = Environment.GetFolderPath(place);
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) continue;
                foreach (string lnk in SafeFiles(dir, "*.lnk"))
                {
                    if (lnk.IndexOf("\\" + skipFolderName + "\\", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    try
                    {
                        object s = Call(shell, "CreateShortcut", lnk);
                        string target = (string)GetProp(s, "TargetPath");
                        if (!string.IsNullOrEmpty(target) && target.EndsWith(exeName, StringComparison.OrdinalIgnoreCase))
                            found.Add(new ShortcutInfo
                            {
                                Path = lnk, Target = FixProgramFiles(target), Arguments = (string)GetProp(s, "Arguments") ?? "",
                                WorkDir = FixProgramFiles((string)GetProp(s, "WorkingDirectory") ?? ""), RunAsAdmin = GetRunAs(lnk)
                            });
                    }
                    catch { }
                }
            }
            return found;
        }

        // Recursive file listing that skips folders Windows won't let us read.
        public static IEnumerable<string> SafeFiles(string root, string pattern)
        {
            var stack = new Stack<string>(); stack.Push(root);
            while (stack.Count > 0)
            {
                string d = stack.Pop();
                string[] files = new string[0], dirs = new string[0];
                try { files = Directory.GetFiles(d, pattern); } catch { }
                try { dirs = Directory.GetDirectories(d); } catch { }
                foreach (string f in files) yield return f;
                foreach (string s in dirs) stack.Push(s);
            }
        }

        // Some shortcuts made by 32-bit installers name "Program Files" when the game is
        // really in "Program Files (x86)" (or the other way round). If the path as given
        // doesn't exist and the other one does, use the one that's really there.
        public static string FixProgramFiles(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || File.Exists(path) || Directory.Exists(path)) return path;
                string pf = Environment.GetEnvironmentVariable("ProgramW6432") ?? Environment.GetEnvironmentVariable("ProgramFiles");
                string x86 = Environment.GetEnvironmentVariable("ProgramFiles(x86)");
                if (string.IsNullOrEmpty(pf) || string.IsNullOrEmpty(x86)) return path;
                pf = pf.TrimEnd('\\') + "\\"; x86 = x86.TrimEnd('\\') + "\\";
                string other = null;
                if (path.StartsWith(x86, StringComparison.OrdinalIgnoreCase)) other = pf + path.Substring(x86.Length);
                else if (path.StartsWith(pf, StringComparison.OrdinalIgnoreCase)) other = x86 + path.Substring(pf.Length);
                if (other != null && (File.Exists(other) || Directory.Exists(other))) return other;
            }
            catch { }
            return path;
        }

        // The "Run as administrator" tick on a shortcut is bit 0x2000 (RunAsUser) of the
        // LinkFlags at byte 20 of the .lnk file (Microsoft's MS-SHLLINK format).
        const int LinkFlagsAt = 20, RunAsUserBit = 0x2000, LinkHeaderSize = 0x4C;
        public static bool GetRunAs(string lnkPath)
        {
            try
            {
                byte[] b = File.ReadAllBytes(lnkPath);
                return b.Length >= LinkHeaderSize && BitConverter.ToInt32(b, 0) == LinkHeaderSize && (BitConverter.ToInt32(b, LinkFlagsAt) & RunAsUserBit) != 0;
            }
            catch { return false; }
        }
        public static void SetRunAs(string lnkPath)
        {
            byte[] b = File.ReadAllBytes(lnkPath);
            if (b.Length < LinkHeaderSize || BitConverter.ToInt32(b, 0) != LinkHeaderSize) throw new IOException("not a shortcut file");
            int flags = BitConverter.ToInt32(b, LinkFlagsAt) | RunAsUserBit;
            Array.Copy(BitConverter.GetBytes(flags), 0, b, LinkFlagsAt, 4);
            File.WriteAllBytes(lnkPath, b);
        }

        public static void CreateShortcut(string lnkPath, string target, string workDir, string arguments)
        {
            object shell = null;
            try { shell = NewShell(); } catch { }
            if (shell == null) throw new InvalidOperationException("Windows Script Host is turned off on this PC, so the shortcut couldn't be made. Add -console -norunaway to your own shortcut by hand.");
            object s = Call(shell, "CreateShortcut", lnkPath);
            SetProp(s, "TargetPath", target);
            SetProp(s, "WorkingDirectory", workDir);
            SetProp(s, "Arguments", arguments);
            Call(s, "Save");
        }

        // ------------------------------------------------------------ Windows version, rights
        public static bool IsWin10Plus()
        {
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                {
                    object v = k == null ? null : k.GetValue("CurrentMajorVersionNumber");
                    if (v is int) return (int)v >= 10;
                }
            }
            catch { }
            return Environment.OSVersion.Version.Major >= 10 || Environment.OSVersion.Version.Major == 6 && Environment.OSVersion.Version.Minor >= 2;
        }

        public static bool IsElevated()
        {
            try { return new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator); }
            catch { return false; }
        }

        // Starts this program again as administrator with the given arguments.
        // Returns the new process, or null if the person said no to the Windows prompt.
        public static Process RelaunchElevated(string arguments)
        {
            var psi = new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName, arguments) { UseShellExecute = true, Verb = "runas" };
            try { return Process.Start(psi); }
            catch (System.ComponentModel.Win32Exception) { return null; }   // cancelled
        }

        // ------------------------------------------------------------ screen
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct DEVMODE
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
            public short dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra;
            public int dmFields, dmPositionX, dmPositionY, dmDisplayOrientation, dmDisplayFixedOutput;
            public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
            public short dmLogPixels;
            public int dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
            public int dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
        }
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettings(string device, int mode, ref DEVMODE dm);

        // The main screen's saved desktop size (the current mode is wrong while a game runs full screen).
        public static int[] GetScreenSize()
        {
            try
            {
                var dm = new DEVMODE(); dm.dmSize = (short)Marshal.SizeOf(typeof(DEVMODE));
                if (EnumDisplaySettings(null, -2, ref dm) && dm.dmPelsWidth > 0) return new[] { dm.dmPelsWidth, dm.dmPelsHeight };
            }
            catch { }
            return new[] { 0, 0 };
        }

        public static bool ScreenHasMode(int w, int h)
        {
            try
            {
                for (int i = 0; i < 5000; i++)
                {
                    var dm = new DEVMODE(); dm.dmSize = (short)Marshal.SizeOf(typeof(DEVMODE));
                    if (!EnumDisplaySettings(null, i, ref dm)) return false;
                    if (dm.dmPelsWidth == w && dm.dmPelsHeight == h) return true;
                }
            }
            catch { }
            return false;
        }

        // Windows display scaling in percent, such as 150.
        public static int GetScalingPercent(int overridePercent)
        {
            if (overridePercent > 0) return overridePercent;
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop\WindowMetrics"))
                {
                    object v = k == null ? null : k.GetValue("AppliedDPI");
                    if (v is int && (int)v > 0) return (int)Math.Round((int)v * 100.0 / 96.0);
                }
            }
            catch { }
            return 100;
        }

        // ------------------------------------------------------------ processes
        // True if this copy of the game is running. Other copies (a server elsewhere) don't count.
        // If Windows won't say where a running copy is, assume it's this one.
        public static bool IsGameRunning(string exeFullPath)
        {
            string name = System.IO.Path.GetFileNameWithoutExtension(exeFullPath);
            foreach (Process p in Process.GetProcessesByName(name))
            {
                try { if (string.Equals(p.MainModule.FileName, exeFullPath, StringComparison.OrdinalIgnoreCase)) return true; }
                catch { return true; }
            }
            return false;
        }

        // ------------------------------------------------------------ compatibility layers
        const string LayersKey = @"Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers";
        public static string GetCompatMode(string exe) { return GetCompatMode(exe, false); }
        // allUsers: the "Change settings for all users" copy (HKLM), read-only for us.
        public static string GetCompatMode(string exe, bool allUsers)
        {
            try
            {
                using (var k = (allUsers ? Registry.LocalMachine : Registry.CurrentUser).OpenSubKey(LayersKey))
                    return k == null ? "" : (k.GetValue(exe) as string ?? "");
            }
            catch { return ""; }
        }
        public static void SetCompatMode(string exe, string flags)
        {
            using (var k = Registry.CurrentUser.CreateSubKey(LayersKey))
            {
                if (string.IsNullOrEmpty(flags)) { if (k.GetValue(exe) != null) k.DeleteValue(exe, false); }
                else k.SetValue(exe, flags, RegistryValueKind.String);
            }
        }

        // ------------------------------------------------------------ mouse acceleration
        const string MouseKey = @"Control Panel\Mouse";
        [DllImport("user32.dll", SetLastError = true)] static extern bool SystemParametersInfo(uint action, uint param, int[] vparam, uint winini);

        // Returns {speed, threshold1, threshold2} as stored, or null if unreadable.
        public static string[] GetMouseAccel()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(MouseKey))
                {
                    if (k == null) return null;
                    string s = k.GetValue("MouseSpeed") as string, t1 = k.GetValue("MouseThreshold1") as string, t2 = k.GetValue("MouseThreshold2") as string;
                    if (s == null && t1 == null && t2 == null) return null;
                    return new[] { s ?? "", t1 ?? "", t2 ?? "" };
                }
            }
            catch { return null; }
        }

        public static void SetMouseAccel(string speed, string t1, string t2)
        {
            using (var k = Registry.CurrentUser.CreateSubKey(MouseKey))
            {
                k.SetValue("MouseSpeed", speed, RegistryValueKind.String);
                k.SetValue("MouseThreshold1", t1, RegistryValueKind.String);
                k.SetValue("MouseThreshold2", t2, RegistryValueKind.String);
            }
            int ns, n1, n2;
            int.TryParse(speed, out ns); int.TryParse(t1, out n1); int.TryParse(t2, out n2);
            // SPI_SETMOUSE (4) with {threshold1, threshold2, acceleration}; apply now and keep (3).
            try { SystemParametersInfo(4, 0, new[] { n1, n2, ns }, 3); } catch { }
        }

        // ------------------------------------------------------------ hosts file, master server
        public static string HostsPath()
        {
            return System.IO.Path.Combine(Environment.SystemDirectory, @"drivers\etc\hosts");
        }

        // True if something accepts a TCP connection there within the time limit.
        // (Windows takes about 2 s to refuse a closed port on 127.0.0.1, which is
        // exactly the server browser freeze, so a short limit counts that as dead.)
        public static bool Answers(System.Net.IPAddress ip, int port, int timeoutMs)
        {
            try
            {
                using (var c = new System.Net.Sockets.TcpClient(ip.AddressFamily))
                {
                    var t = c.ConnectAsync(ip, port);
                    return t.Wait(timeoutMs) && c.Connected;
                }
            }
            catch { return false; }
        }

        // True if we may write this file now (opens it for writing, changes nothing).
        public static bool CanWriteFile(string path)
        {
            try { using (new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite)) return true; }
            catch { return false; }
        }

        // So the game sees a hosts-file change at once. Best effort.
        public static void FlushDns()
        {
            try
            {
                var psi = new ProcessStartInfo("ipconfig.exe", "/flushdns") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
                using (var p = Process.Start(psi)) { p.StandardOutput.ReadToEnd(); p.WaitForExit(10000); }
            }
            catch { }
        }

        // ------------------------------------------------------------ copying
        // Copies a whole folder keeping file dates (the game resets its settings if
        // Default.ini ends up newer than TV_CD_DVD.ini), clearing read-only marks.
        public static void CopyFolder(string from, string to, string excludeDir)
        {
            string args = Q(from) + " " + Q(to) + " /E /COPY:DAT /DCOPY:T /A-:R /R:1 /W:1 /NFL /NDL /NJH /NJS /NC /NS /NP";
            if (!string.IsNullOrEmpty(excludeDir)) args += " /XD " + Q(excludeDir);
            var psi = new ProcessStartInfo("robocopy.exe", args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
            using (var p = Process.Start(psi))
            {
                string output = p.StandardOutput.ReadToEnd();
                p.WaitForExit();
                if (p.ExitCode >= 8)
                {
                    // robocopy's own last lines say which file failed and why.
                    var lines = output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(l => l.Trim()).Where(l => l != "").ToList();
                    string why = lines.Count > 0 ? "\r\n\r\n" + string.Join("\r\n", lines.Skip(Math.Max(0, lines.Count - 4))) : "";
                    throw new IOException("The copy did not finish (robocopy code " + p.ExitCode + ")." + why +
                        "\r\n\r\nNothing in " + from + " was changed. The half-finished copy in " + to + " can be deleted.");
                }
            }
        }
        static string Q(string p) { return "\"" + p.TrimEnd('\\') + "\""; }
    }
}
