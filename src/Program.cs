// Tribes Vengeance Checkup: entry point and the version info Windows shows in
// the file's Properties > Details.
//
// Command line (used by the program itself when it restarts with admin rights):
//   --game "<folder>"     check this install instead of searching
//   --apply id,id,...     apply these fixes right after the check (no second confirm)
//   --undo                undo the last fix right after the check
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("Tribes Vengeance Checkup")]
[assembly: AssemblyDescription("Checks a Tribes: Vengeance install for the community's settings and fixes what you tick, with backup and undo.")]
[assembly: AssemblyProduct("Tribes Vengeance Checkup")]
[assembly: AssemblyCompany("Tribes: Vengeance community")]
[assembly: AssemblyCopyright("Free and open source. Source code is included.")]
[assembly: AssemblyVersion("1.8.0.0")]
[assembly: AssemblyFileVersion("1.8.0.0")]
[assembly: AssemblyInformationalVersion("1.8")]

namespace TvCheckup
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (s, e) => ShowCrash(e.Exception);
            AppDomain.CurrentDomain.UnhandledException += (s, e) => ShowCrash(e.ExceptionObject as Exception);

            string game = null; List<string> apply = null; bool undo = false;
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i].ToLowerInvariant();
                if (a == "--game" && i + 1 < args.Length) game = args[++i];
                else if (a == "--apply" && i + 1 < args.Length) apply = args[++i].Split(',').Select(x => x.Trim()).Where(x => x != "").ToList();
                else if (a == "--undo") undo = true;
            }
            Application.Run(new MainForm(game, apply, undo));
        }

        static int crashing;
        public static void ShowCrash(Exception e)
        {
            if (Interlocked.Exchange(ref crashing, 1) == 1) return;
            try
            {
                MessageBox.Show("Something went wrong:\r\n\r\n" + (e != null ? e.GetType().Name + ": " + e.Message : "unknown error") +
                    "\r\n\r\nAnything already changed has a backup in the tv-checkup-backup folder inside the game, and Undo last fix puts it back." +
                    "\r\nIf you ask for help on Discord, include this message (Ctrl+C copies it).",
                    AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            catch { }
            finally { Interlocked.Exchange(ref crashing, 0); }
        }
    }
}
