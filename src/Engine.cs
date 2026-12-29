// The Checkup engine: finds the game, checks every fix, applies the chosen ones
// with a backup first, and undoes the last run. Ported from the tested
// tv-checkup.ps1 (v0.3); the behaviour is meant to be identical.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace TvCheckup
{
    public enum FixStatus { Ok, Fix, NotApplicable }

    public sealed class FixResult
    {
        public string Id, Title, Why, Summary = "", Detail = "";
        public FixStatus Status = FixStatus.Ok;
        public bool DefaultOn = true;
    }

    public sealed class Want
    {
        public string Rel, Section, Key, Value; public bool Min;
        public Want(string rel, string section, string key, string value, bool min) { Rel = rel; Section = section; Key = key; Value = value; Min = min; }
    }

    public sealed class Resolution { public int W, H; public string Note = ""; }
    // One hosts-file line that sends a Tribes master-server name somewhere.
    public sealed class HostsLine { public int Index; public string Text, Ip, Hosts; public bool Dead, Ours; }
    public sealed class HiddenFile { public string Rel, Hidden; public bool Exists, Same, Newer; }

    public sealed class Context
    {
        public string Game = "";
        public List<string> Games = new List<string>();
        public List<ShortcutInfo> Shortcuts = new List<ShortcutInfo>();
        public bool Win10, InProgramFiles;
        public string Destination = "";
        public string ExistingCopy = "";        // a copy the Checkup already made of this install
        public BringOver Bring;                 // the other install with the most of the player's stuff missing here
        public Resolution Res = new Resolution();
        public List<HiddenFile> Hidden = new List<HiddenFile>();
        public List<HostsLine> HostsLines;      // null = hosts file couldn't be read
        public bool MasterUp;                   // the server list answers right now
        public string BackupHost = "", BackupIp = "";   // a backup master that answers, if needed
        public bool HasGame { get { return Engine.IsGame(Game); } }
    }

    public sealed class FixDef
    {
        public string Id, Title, Why; public bool DefaultOn = true; public Want[] Wants;
        public bool WritesGame = true;     // false = only touches the user's own Windows settings
    }

    // Player files another install has and this one doesn't.
    public sealed class BringOver
    {
        public string From = "";
        public Dictionary<string, string> Files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);   // rel -> full source path
        public long Bytes;
        public List<string> Differ = new List<string>(), Changed = new List<string>(), CodeLeft = new List<string>(), Others = new List<string>();
        public List<string> Hookups = new List<string>();   // settings lines in the other install that use a pack being brought over
    }

    public sealed class ApplyResult
    {
        public List<string> Log = new List<string>(), Failed = new List<string>();
        public string Game = "", BackupRoot = "", ShortcutMade = "";
        public long CopiedBytes;
    }

    public static class Engine
    {
        public const string ExeName = "TV_CD_DVD.exe";
        public const string BackupFolder = "tv-checkup-backup";
        public const string ShortcutName = "Tribes Vengeance (fixed).lnk";
        public const string MainIni = "Program/Bin/TV_CD_DVD.ini";
        public const string UserIni = "Program/Bin/User.ini";
        const int SafeCache = 256, MaxCache = 512;
        const string GoodNetSpeed = "100000", GoodTickRate = "100", GoodDemoRate = "200";
        const string FrameCapSection = "Engine.LevelInfo";

        // Overrides, for testing only.
        public static int OverrideWidth, OverrideHeight, OverrideScaling;
        public static string OverrideDestination = "", OverrideHiddenRoot = "", OverrideHostsPath = "";
        public static List<ShortcutInfo> OverrideShortcuts;

        // ------------------------------------------------------------ paths
        public static string Sub(string root, string rel)
        {
            return Path.GetFullPath(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
        }
        public static bool IsGame(string path)
        {
            return !string.IsNullOrEmpty(path) && File.Exists(Sub(path, "Program/Bin/" + ExeName));
        }
        static string Norm(string p) { return Path.GetFullPath(p).TrimEnd('\\', '/'); }

        public static bool IsProtected(string path)
        {
            string p = Norm(path) + "\\";
            foreach (string b in new[] { Environment.GetEnvironmentVariable("ProgramFiles(x86)"), Environment.GetEnvironmentVariable("ProgramFiles"), Environment.GetEnvironmentVariable("SystemRoot") })
                if (!string.IsNullOrEmpty(b) && p.StartsWith(b.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        // True if we can create files in that folder right now (no virtualisation: we have a manifest).
        public static bool CanWrite(string dir)
        {
            try
            {
                if (!Directory.Exists(dir)) return true;   // will be created by us
                string t = Path.Combine(dir, ".tv-checkup-write-test");
                File.WriteAllText(t, ""); File.Delete(t); return true;
            }
            catch { return false; }
        }

        // ------------------------------------------------------------ finding the game
        public static List<string> FindGames(List<ShortcutInfo> shortcuts)
        {
            var places = new List<string>();
            foreach (var s in shortcuts)
            {
                try { var d = Directory.GetParent(s.Target); if (d != null && d.Parent != null && d.Parent.Parent != null) places.Add(d.Parent.Parent.FullName); } catch { }
            }
            foreach (string b in new[] { Environment.GetEnvironmentVariable("ProgramFiles(x86)"), Environment.GetEnvironmentVariable("ProgramFiles"), @"C:\Games", @"C:", @"D:\Games", @"D:" })
            {
                if (string.IsNullOrEmpty(b)) continue;
                places.Add(b + @"\VUGames\Tribes Vengeance");
                places.Add(b + @"\Tribes Vengeance");
            }
            // Also "Tribes Vengeance 2", "Tribes Vengeance Community" and the like.
            var parents = new List<string> { @"C:\Games", @"D:\Games", @"C:\", @"D:\" };
            if (!string.IsNullOrEmpty(OverrideDestination)) parents.Add(Path.GetDirectoryName(Norm(OverrideDestination)));
            foreach (string b in parents)
                try { if (Directory.Exists(b)) places.AddRange(Directory.GetDirectories(b, "Tribes Vengeance*")); } catch { }
            var games = new List<string>();
            foreach (string p in places)
            {
                if (!IsGame(p)) continue;
                string n = Norm(p);
                if (!games.Any(g => string.Equals(g, n, StringComparison.OrdinalIgnoreCase))) games.Add(n);
            }
            // The one the player really plays goes first: not one we already copied
            // somewhere better, then one their OWN shortcut starts, then the newest log.
            var superseded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string g in games) { string from = RelocatedFrom(g); if (from != "") superseded.Add(from); }
            // A copy we made counts as started by the shortcut that started its original.
            Func<string, bool> played = g => PlayerShortcut(g, shortcuts, false) != null || (RelocatedFrom(g) != "" && PlayerShortcut(RelocatedFrom(g), shortcuts, false) != null);
            return games.OrderBy(g => superseded.Contains(g) ? 2 : played(g) ? 0 : 1)
                        .ThenByDescending(g => LastRun(g))
                        .ToList();
        }

        // tv-checkup-backup\relocated-from.txt in a copy we made names the install it came from.
        public const string RelocatedMarker = "relocated-from.txt";
        public static string RelocatedFrom(string game)
        {
            try { string f = Path.Combine(Sub(game, BackupFolder), RelocatedMarker); return File.Exists(f) ? Norm(File.ReadAllText(f).Trim()) : ""; }
            catch { return ""; }
        }

        // When the game last ran from this folder: its newest log, here or in VirtualStore.
        public static DateTime LastRun(string game)
        {
            var t = DateTime.MinValue;
            foreach (string dir in new[] { Sub(game, "Program/Bin"), HiddenRoot(game) == "" ? "" : Path.Combine(HiddenRoot(game), "Program", "Bin") })
            {
                try
                {
                    if (dir == "" || !Directory.Exists(dir)) continue;
                    foreach (string f in Directory.GetFiles(dir, "*.log")) { var w = File.GetLastWriteTimeUtc(f); if (w > t) t = w; }
                }
                catch { }
            }
            return t;
        }

        public static Context BuildContext(string preferGame)
        {
            var ctx = new Context();
            ctx.Shortcuts = OverrideShortcuts ?? Platform.GetGameShortcuts(ExeName, BackupFolder);
            ctx.Win10 = Platform.IsWin10Plus();
            ctx.Games = FindGames(ctx.Shortcuts);
            if (!string.IsNullOrEmpty(preferGame) && IsGame(preferGame)) ctx.Game = Norm(preferGame);
            else if (ctx.Games.Count > 0) ctx.Game = ctx.Games[0];
            if (ctx.HasGame)
            {
                ctx.InProgramFiles = IsProtected(ctx.Game);
                ctx.Destination = FreeFolder(Norm(string.IsNullOrEmpty(OverrideDestination) ? @"C:\Games\Tribes Vengeance" : OverrideDestination));
                ctx.Res = ResolveResolution(ctx.Game);
                string hidden = string.IsNullOrEmpty(OverrideHiddenRoot) ? HiddenRoot(ctx.Game) : OverrideHiddenRoot;
                ctx.Hidden = GetHiddenFiles(ctx.Game, hidden);
                if (RelocatedFrom(ctx.Game) == "") ctx.ExistingCopy = FindCopyOf(ctx.Game, ctx.Shortcuts);
                try { FindBringOver(ctx); } catch { ctx.Bring = null; }
                try { ctx.HostsLines = MasterLines(HostsFile(), true); } catch { ctx.HostsLines = null; }
                // Only worth asking when no stale line is muddling the answer and we added none.
                if (ctx.HostsLines != null && !ctx.HostsLines.Any(x => x.Dead || x.Ours))
                {
                    ctx.MasterUp = MasterAnswers(MasterNames[1]) != "";
                    if (!ctx.MasterUp)
                        foreach (string h in BackupMasters())
                        {
                            string ip = MasterAnswers(h);
                            if (ip != "") { ctx.BackupHost = h; ctx.BackupIp = ip; break; }
                        }
                }
            }
            return ctx;
        }

        // A copy the Checkup made of this install earlier (its relocated-from.txt names it).
        public static string FindCopyOf(string game, List<ShortcutInfo> shortcuts)
        {
            var places = new List<string>();
            try
            {
                string want = Norm(string.IsNullOrEmpty(OverrideDestination) ? @"C:\Games\Tribes Vengeance" : OverrideDestination);
                string parent = Path.GetDirectoryName(want);
                if (Directory.Exists(parent)) places.AddRange(Directory.GetDirectories(parent, Path.GetFileName(want) + "*"));
            }
            catch { }
            try { places.AddRange(FindGames(shortcuts)); } catch { }
            foreach (string p in places)
                if (IsGame(p) && SamePath(RelocatedFrom(p), game)) return Norm(p);
            return "";
        }

        // The player's own shortcuts (not ours) that start this copy.
        public static List<ShortcutInfo> OwnShortcutsFor(string game, List<ShortcutInfo> shortcuts)
        {
            return ShortcutsFor(game, shortcuts).Where(s => !IsOurShortcut(s)).ToList();
        }

        // C:\Games\Tribes Vengeance, or "... 2", "... 3" if another copy is already there.
        static string FreeFolder(string want)
        {
            for (int i = 1; i < 20; i++)
            {
                string p = i == 1 ? want : want + " " + i;
                try { if (!Directory.Exists(p) || !Directory.EnumerateFileSystemEntries(p).Any()) return p; } catch { }
            }
            return want;
        }

        // ------------------------------------------------------------ resolution
        static int[] GameResolution(string game)
        {
            string path = Sub(game, MainIni);
            if (!File.Exists(path)) return new[] { 0, 0 };
            var ini = IniFile.Load(path);
            int x, y;
            int.TryParse(ini.Get("WinDrv.WindowsClient", "FullscreenViewportX"), out x);
            int.TryParse(ini.Get("WinDrv.WindowsClient", "FullscreenViewportY"), out y);
            return new[] { x, y };
        }

        // The game draws its HUD at fixed pixels, so on a 4K screen half size keeps it readable.
        static int[] GoodSize(int w, int h)
        {
            if (h >= 2160 && w % 2 == 0 && h % 2 == 0 && Platform.ScreenHasMode(w / 2, h / 2)) return new[] { w / 2, h / 2 };
            return new[] { w, h };
        }

        // The community installer ignores display scaling: 3840x2160 at 250% ends up as 1536x864.
        static bool ScaledDown(int gw, int gh, int sw, int sh)
        {
            int scale = Platform.GetScalingPercent(OverrideScaling);
            if (scale <= 100 || sw <= 0) return false;
            return Math.Abs(gw - sw * 100.0 / scale) <= 1 && Math.Abs(gh - sh * 100.0 / scale) <= 1;
        }

        public static Resolution ResolveResolution(string game)
        {
            if (OverrideWidth > 0 && OverrideHeight > 0) return new Resolution { W = OverrideWidth, H = OverrideHeight };
            int[] scr = Platform.GetScreenSize();
            int[] good = GoodSize(scr[0], scr[1]);
            int[] now = GameResolution(game);
            bool scaled = ScaledDown(now[0], now[1], scr[0], scr[1]);
            if (now[0] >= 1280 && !scaled)
            {
                // Already a modern resolution: keep the player's own choice.
                var r = new Resolution { W = now[0], H = now[1] };
                if (now[1] >= 2160 && good[0] != scr[0]) r.Note = "The game is at " + now[0] + "x" + now[1] + ". If the on-screen display looks too small, try " + good[0] + "x" + good[1] + ".";
                return r;
            }
            var res = new Resolution { W = good[0], H = good[1] };
            if (scaled) res.Note = "The game is at " + now[0] + "x" + now[1] + ", which is your screen after Windows scaling, not its real " + scr[0] + "x" + scr[1] + ".";
            else if (scr[0] > 0 && good[0] != scr[0]) res.Note = "Your screen is " + scr[0] + "x" + scr[1] + "; the display is very small at that size, so " + good[0] + "x" + good[1] + " plays easier.";
            return res;
        }

        // ------------------------------------------------------------ hidden (VirtualStore) files
        public static string HiddenRoot(string game)
        {
            string la = Environment.GetEnvironmentVariable("LOCALAPPDATA");
            if (string.IsNullOrEmpty(la) || game.Length < 4) return "";
            return Path.Combine(Path.Combine(la, "VirtualStore"), game.Substring(3));
        }

        static string Hash(string f) { using (var s = File.OpenRead(f)) using (var h = SHA256.Create()) return Convert.ToBase64String(h.ComputeHash(s)); }

        public static List<HiddenFile> GetHiddenFiles(string game, string hiddenRoot)
        {
            var list = new List<HiddenFile>();
            if (string.IsNullOrEmpty(hiddenRoot) || !Directory.Exists(hiddenRoot)) return list;
            string root = Norm(hiddenRoot);
            foreach (string f in Platform.SafeFiles(root, "*"))
            {
                string rel = f.Substring(root.Length + 1).Replace('\\', '/');
                if (Regex.IsMatch(rel, @"\.(log|tmp|uxx)$", RegexOptions.IgnoreCase)) continue;     // rebuilt by the game
                string real = Sub(game, rel);
                var h = new HiddenFile { Rel = rel, Hidden = f, Exists = File.Exists(real), Newer = true };
                if (h.Exists)
                {
                    var a = new FileInfo(real); var b = new FileInfo(f);
                    h.Same = a.Length == b.Length && Hash(real) == Hash(f);
                    h.Newer = b.LastWriteTimeUtc > a.LastWriteTimeUtc;
                }
                list.Add(h);
            }
            return list;
        }

        // ------------------------------------------------------------ old no-fog hack
        // Striker's old no-fog: Program\Bin\Entry.dll is a d3d9 hook the engine loads with
        // the Entry startup map (no stock install has that file); it turns fog off and draws
        // "anon"/"admin" text and an arrow in the middle of the screen. The two injectors
        // and their DLLs belong to it. Fog is now done by the servers' NoFog mod.
        static readonly string[] HackFiles = { "Entry.dll", "TVinjekkt.exe", "Tribes3dll.exe", "client_nofog.dll", "nofog.dll" };
        static readonly string[] HackPatterns = { "TVinjekkt*.ini", "Tribes3dll*.ini" };
        public const string KnownEntryHash = "BD62740D";   // SHA-256 start of the known Entry.dll (20,992 bytes)

        public static List<string> OldHackFiles(string game)
        {
            var found = new List<string>();
            foreach (string dir in new[] { "Program/Bin", "" })
            {
                string d = dir == "" ? game : Sub(game, dir);
                if (!Directory.Exists(d)) continue;
                var names = HackFiles.Where(n => File.Exists(Path.Combine(d, n))).ToList();
                foreach (string pat in HackPatterns) try { names.AddRange(Directory.GetFiles(d, pat).Select(Path.GetFileName)); } catch { }
                foreach (string n in names.Distinct(StringComparer.OrdinalIgnoreCase))
                    found.Add((dir == "" ? "" : dir + "/") + n);
            }
            return found;
        }

        static string HexHash(string f)
        {
            using (var st = File.OpenRead(f)) using (var h = SHA256.Create())
                return BitConverter.ToString(h.ComputeHash(st)).Replace("-", "");
        }

        // ------------------------------------------------------------ bring stuff over from another install
        // Everything the player collected (maps, demos, sound packs, skins, profiles, HUD and
        // scripts) that the other install has and this one doesn't. Never code: an extra or
        // different .u/.dll is what gets players kicked with "Corrupt Game Files", and the
        // old no-fog hack is a .dll. Nothing that exists here is ever overwritten.
        static readonly Regex NeverBring = new Regex(@"\.(u|dll|exe|int|ucl|uxx|log|tmp|md5|lnk|bat|cmd|ps1|msi)$", RegexOptions.IgnoreCase);
        static readonly Regex CodeFile = new Regex(@"\.(u|dll|int|ucl)$", RegexOptions.IgnoreCase);
        static readonly Regex SettingsFile = new Regex(@"\.ini$", RegexOptions.IgnoreCase);

        static bool SkipFolder(string rel)
        {
            string top = rel.Split('/')[0];
            return top.Equals(BackupFolder, StringComparison.OrdinalIgnoreCase) || top.IndexOf("backup", StringComparison.OrdinalIgnoreCase) >= 0
                || rel.StartsWith("Program/Cache/", StringComparison.OrdinalIgnoreCase);
        }

        static Dictionary<string, string> PlayerFiles(string game)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string root = Norm(game);
            foreach (string f in Platform.SafeFiles(root, "*"))
            {
                string rel = f.Substring(root.Length + 1).Replace('\\', '/');
                if (!SkipFolder(rel)) map[rel] = f;
            }
            // A Program Files install may have newer files (demos, settings) in VirtualStore.
            string vs = IsProtected(game) ? HiddenRoot(game) : "";
            if (vs != "" && Directory.Exists(vs))
            {
                string vroot = Norm(vs);
                foreach (string f in Platform.SafeFiles(vroot, "*"))
                {
                    string rel = f.Substring(vroot.Length + 1).Replace('\\', '/'), have;
                    if (SkipFolder(rel)) continue;
                    if (!map.TryGetValue(rel, out have) || File.GetLastWriteTimeUtc(f) > File.GetLastWriteTimeUtc(have)) map[rel] = f;
                }
            }
            return map;
        }

        public static void FindBringOver(Context ctx)
        {
            var here = PlayerFiles(ctx.Game);
            BringOver best = null;
            var all = new List<BringOver>();
            foreach (string other in ctx.Games.Where(g => !SamePath(g, ctx.Game)))
            {
                var bo = new BringOver { From = other };
                foreach (var kv in PlayerFiles(other))
                {
                    string rel = kv.Key, mine;
                    string name = Path.GetFileName(rel);
                    if (HackFiles.Contains(name, StringComparer.OrdinalIgnoreCase) || HackPatterns.Any(pt => Regex.IsMatch(name, "^" + Regex.Escape(pt).Replace("\\*", ".*") + "$", RegexOptions.IgnoreCase))) continue;
                    if (here.TryGetValue(rel, out mine))
                    {
                        // Same file name in both: never copied. Settings that differ are listed.
                        try
                        {
                            if (SettingsFile.IsMatch(rel)) { if (new FileInfo(mine).Length < 1048576 && Hash(mine) != Hash(kv.Value)) bo.Differ.Add(rel); }
                            else if (new FileInfo(mine).Length != new FileInfo(kv.Value).Length) bo.Changed.Add(rel);   // e.g. a replaced sound or skin pack
                        }
                        catch { }
                        continue;
                    }
                    if (CodeFile.IsMatch(rel)) { bo.CodeLeft.Add(rel); continue; }
                    // The game's own settings (net values, keys, video) are made fresh by each
                    // install; an old copy is listed, not brought over.
                    if (rel.StartsWith("Program/Bin/", StringComparison.OrdinalIgnoreCase) && SettingsFile.IsMatch(rel)) { bo.Differ.Add(rel + "   (only in the other install)"); continue; }
                    if (NeverBring.IsMatch(rel) || name.IndexOf("autosave", StringComparison.OrdinalIgnoreCase) >= 0 || rel.IndexOf("/autosave", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    bo.Files[rel] = kv.Value;
                    try { bo.Bytes += new FileInfo(kv.Value).Length; } catch { }
                }
                all.Add(bo);
                if (bo.Files.Count > 0 && (best == null || bo.Bytes > best.Bytes)) best = bo;
            }
            if (best != null)
            {
                best.Others = all.Where(x => x != best && x.Files.Count > 0).Select(x => x.From + " (" + x.Files.Count + " files)").ToList();
                best.Hookups = FindHookups(best.From, ctx.Game, best.Files.Keys);
            }
            ctx.Bring = best;
        }

        // A sound or skin pack does nothing until a settings line uses it, such as
        //   [Spinfusor_Fired]  FlaggedSounds=(...Sound'TV_sounds_chompo.Spinfusor_FirePlasma'...)
        // in Content\System\SoundEffects.ini. Find every such line in the other install
        // that names a pack being brought over and that this install doesn't already have.
        static List<string> FindHookups(string from, string here, IEnumerable<string> brought)
        {
            var packs = brought.Where(r => Regex.IsMatch(r, @"\.(pkg|utx|uax|usx|ukx)$", RegexOptions.IgnoreCase) && !r.StartsWith("Content/Maps/", StringComparison.OrdinalIgnoreCase))
                               .Select(r => Path.GetFileNameWithoutExtension(r)).ToList();
            // Plus every sound and skin pack the other install has (one may have been copied
            // over earlier, or be a stock pack the player re-pointed or re-tuned).
            foreach (string dir in new[] { "Content/Sounds", "Content/Skins" })
                try { string d = Sub(from, dir); if (Directory.Exists(d)) packs.AddRange(Directory.GetFiles(d, "*.pkg").Select(Path.GetFileNameWithoutExtension)); } catch { }
            packs = packs.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var outp = new List<string>();
            if (packs.Count == 0) return outp;
            var rx = new Regex(@"(?<![A-Za-z0-9_])(" + string.Join("|", packs.Select(Regex.Escape)) + @")\.", RegexOptions.IgnoreCase);
            foreach (string dir in new[] { "Content/System", "Program/Bin" })
            {
                string d = Sub(from, dir);
                if (!Directory.Exists(d)) continue;
                foreach (string f in Directory.GetFiles(d, "*.ini"))
                {
                    try
                    {
                        if (new FileInfo(f).Length > 4194304) continue;
                        string rel = dir + "/" + Path.GetFileName(f), mineP = Sub(here, rel);
                        var mine = File.Exists(mineP) ? new HashSet<string>(IniFile.Load(mineP).Lines.Select(l => l.Trim())) : new HashSet<string>();
                        string section = "";
                        foreach (string line in IniFile.Load(f).Lines)
                        {
                            string t = line.Trim();
                            if (Regex.IsMatch(t, @"^\[.+\]$")) { section = t; continue; }
                            if (t == "" || t.StartsWith(";") || !rx.IsMatch(t) || mine.Contains(t)) continue;
                            outp.Add(rel.Replace('/', '\\') + (section != "" ? "  " + section : "") + "\r\n    " + t);
                            if (outp.Count >= 40) return outp;
                        }
                    }
                    catch { }
                }
            }
            return outp;
        }

        // "181 maps, 114 demos, 1 sound pack, ..." for the row.
        static string BringSummary(BringOver bo)
        {
            var rels = bo.Files.Keys.ToList();
            Func<Func<string, bool>, int> count = f => rels.Count(f);
            var parts = new List<string>();
            int maps = count(r => r.StartsWith("Content/Maps/", StringComparison.OrdinalIgnoreCase) && r.EndsWith(".tvm", StringComparison.OrdinalIgnoreCase));
            int sounds = count(r => r.StartsWith("Content/Sounds/", StringComparison.OrdinalIgnoreCase));
            int skins = count(r => r.StartsWith("Content/Skins/", StringComparison.OrdinalIgnoreCase));
            int demos = count(r => Regex.IsMatch(r, @"(^|/)demos?/|\.(dem|demo\d*|tvd)$", RegexOptions.IgnoreCase));
            int profiles = count(r => r.StartsWith("Content/System/Profiles/", StringComparison.OrdinalIgnoreCase));
            int physics = count(r => r.StartsWith("Content/HavokData/", StringComparison.OrdinalIgnoreCase));
            int classes = count(r => r.StartsWith("Content/Classes/", StringComparison.OrdinalIgnoreCase));
            int ini = count(r => SettingsFile.IsMatch(r) && !r.StartsWith("Content/System/Profiles/", StringComparison.OrdinalIgnoreCase));
            if (maps > 0) parts.Add(maps + " map" + (maps == 1 ? "" : "s"));
            if (demos > 0) parts.Add(demos + " demo" + (demos == 1 ? "" : "s"));
            if (sounds > 0) parts.Add(sounds + " sound file" + (sounds == 1 ? "" : "s"));
            if (skins > 0) parts.Add(skins + " skin file" + (skins == 1 ? "" : "s"));
            if (profiles > 0) parts.Add(profiles + " profile" + (profiles == 1 ? "" : "s"));
            if (physics > 0) parts.Add(physics + " map physics file" + (physics == 1 ? "" : "s"));
            if (classes > 0) parts.Add(classes + " map support pack" + (classes == 1 ? "" : "s") + " (like bot packs)");
            if (ini > 0) parts.Add(ini + " settings/script file" + (ini == 1 ? "" : "s"));
            int other = rels.Count - maps - sounds - skins - demos - profiles - ini - physics - classes;
            if (other > 0) parts.Add(other + " other");
            return string.Join(", ", parts) + string.Format(" ({0:N1} GB)", bo.Bytes / 1073741824.0);
        }

        // ------------------------------------------------------------ hosts file
        // The names the game asks for the server list: tribesv.master / ms<N> / available,
        // under tribesv.org (the community's Engine.dll) or gamespy (the original one).
        // Old test or OpenSpy lines in the hosts file can point them at an address where
        // nothing answers: then every server-list refresh freezes the game while Windows
        // gives up (about 2 s for 127.0.0.1, up to ~21 s for an address that drops it).
        public const int MasterPort = 28910, MasterTimeoutMs = 1500;
        static readonly Regex MasterHostRx = new Regex(@"^tribesv\.(master|ms\d*|available)\.(tribesv\.org|gamespy\.(com|net))\.?$", RegexOptions.IgnoreCase);
        public const string BackupTag = "# Tribes Vengeance Checkup: backup master";
        public static readonly string[] MasterNames = { "tribesv.master.tribesv.org", "tribesv.ms15.tribesv.org", "tribesv.available.tribesv.org",
                                                        "tribesv.master.gamespy.com", "tribesv.ms15.gamespy.com", "tribesv.available.gamespy.com" };
        public static string OverrideBackupFile = "";

        // Backup masters to try, in order: the lines of backup-masters.txt next to the
        // program (so the community can change the list without a new build), then James's.
        public static List<string> BackupMasters()
        {
            var list = new List<string>();
            try
            {
                string f = !string.IsNullOrEmpty(OverrideBackupFile) ? OverrideBackupFile
                         : Path.Combine(Path.GetDirectoryName(System.Reflection.Assembly.GetExecutingAssembly().Location), "backup-masters.txt");
                if (File.Exists(f))
                    foreach (string l in File.ReadAllLines(f))
                    {
                        string h = l.Split('#')[0].Trim();
                        if (h != "" && !list.Contains(h, StringComparer.OrdinalIgnoreCase)) list.Add(h);
                    }
            }
            catch { }
            if (string.IsNullOrEmpty(OverrideBackupFile) && !list.Contains("chompo.asuscomm.com", StringComparer.OrdinalIgnoreCase)) list.Add("chompo.asuscomm.com");
            return list;
        }

        // The IPv4 address of a master that answers on the server-list port, or "".
        public static string MasterAnswers(string host)
        {
            try
            {
                System.Net.IPAddress[] addrs;
                System.Net.IPAddress one;
                if (System.Net.IPAddress.TryParse(host, out one)) addrs = new[] { one };
                else
                {
                    var t = System.Threading.Tasks.Task.Run(() => System.Net.Dns.GetHostAddresses(host));
                    if (!t.Wait(4000)) return "";
                    addrs = t.Result;
                }
                foreach (var a in addrs.Where(x => x.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork))
                    if (Platform.Answers(a, MasterPort, 3000)) return a.ToString();
            }
            catch { }
            return "";
        }

        public static string HostsFile() { return string.IsNullOrEmpty(OverrideHostsPath) ? Platform.HostsPath() : OverrideHostsPath; }

        public static List<HostsLine> MasterLines(string path, bool probe)
        {
            var list = new List<HostsLine>();
            if (!File.Exists(path)) return list;
            var file = IniFile.Load(path);
            for (int i = 0; i < file.Lines.Count; i++)
            {
                string body = file.Lines[i]; int hash = body.IndexOf('#'); if (hash >= 0) body = body.Substring(0, hash);
                string[] parts = body.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                System.Net.IPAddress ip;
                if (parts.Length < 2 || !System.Net.IPAddress.TryParse(parts[0], out ip)) continue;
                var names = parts.Skip(1).Where(h => MasterHostRx.IsMatch(h)).ToList();
                if (names.Count > 0) list.Add(new HostsLine { Index = i, Text = file.Lines[i].Trim(), Ip = parts[0], Hosts = string.Join(" ", names), Ours = file.Lines[i].Contains(BackupTag) });
            }
            if (probe)
            {
                // Each address once, all at the same time, so the check stays quick.
                var answers = list.Select(l => l.Ip).Distinct().ToDictionary(a => a,
                    a => System.Threading.Tasks.Task.Run(() => Platform.Answers(System.Net.IPAddress.Parse(a), MasterPort, MasterTimeoutMs)));
                foreach (var l in list) l.Dead = !answers[l.Ip].Result;
            }
            return list;
        }

        // ------------------------------------------------------------ read-only, compat, shortcut
        public static List<FileInfo> ReadOnlyFiles(string game)
        {
            var list = new List<FileInfo>();
            foreach (string d in new[] { "Program/Bin", "Content/System" })
            {
                string dir = Sub(game, d);
                if (!Directory.Exists(dir)) continue;
                foreach (string f in Platform.SafeFiles(dir, "*"))
                {
                    try { var fi = new FileInfo(f); if (fi.IsReadOnly) list.Add(fi); } catch { }
                }
            }
            return list;
        }

        // Drops "pretend to be Windows XP" style modes and keeps everything else (RUNASADMIN etc).
        public static string RemoveOldWindowsMode(string flags)
        {
            var all = (flags ?? "").Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries).Where(x => x != "~").ToList();
            var keep = all.Where(x => !Regex.IsMatch(x, "^(WIN|VISTA|NT4)")).ToList();
            if (keep.Count == all.Count) return (flags ?? "").Trim();
            if (keep.Count == 0) return "";
            return "~ " + string.Join(" ", keep);
        }

        // On a scaled screen Windows adds HIGHDPIAWARE itself, with a message in the middle of the game.
        public static string AddScalingFlag(string flags)
        {
            if (Platform.GetScalingPercent(OverrideScaling) <= 100 || Regex.IsMatch(flags ?? "", @"(^|\s)HIGHDPIAWARE(\s|$)")) return flags ?? "";
            if (string.IsNullOrEmpty(flags)) return "~ HIGHDPIAWARE";
            return flags + " HIGHDPIAWARE";
        }

        static readonly Regex ExecRx = new Regex("-exec=(\"[^\"]+\"|\\S+)", RegexOptions.IgnoreCase);

        static bool SamePath(string a, string b)
        {
            try { return string.Equals(Norm(a), Norm(b), StringComparison.OrdinalIgnoreCase); } catch { return false; }
        }

        // The shortcut the player uses to start this copy. Their own beats the one we
        // make; one with a startup script (-exec=) beats one without; then the newest.
        // includeOurs=false ignores ours entirely (used to rank installs).
        public static ShortcutInfo PlayerShortcut(string game, List<ShortcutInfo> shortcuts, bool includeOurs)
        {
            string exe = Sub(game, "Program/Bin/" + ExeName), ours = ShortcutPath();
            return shortcuts.Where(s => SamePath(s.Target, exe) && (includeOurs || !SamePath(s.Path, ours)))
                .OrderBy(s => SamePath(s.Path, ours) ? 1 : 0)
                .ThenBy(s => ExecRx.IsMatch(s.Arguments ?? "") ? 0 : 1)
                .ThenByDescending(s => { try { return File.GetLastWriteTimeUtc(s.Path); } catch { return DateTime.MinValue; } })
                .FirstOrDefault();
        }

        // Every shortcut that starts this copy (the player's and ours).
        public static List<ShortcutInfo> ShortcutsFor(string game, List<ShortcutInfo> shortcuts)
        {
            string exe = Sub(game, "Program/Bin/" + ExeName);
            return shortcuts.Where(s => SamePath(s.Target, exe)).ToList();
        }
        public static bool IsOurShortcut(ShortcutInfo s) { return SamePath(s.Path, ShortcutPath()); }

        // Every option the player already uses, plus -console and -norunaway if missing.
        public static string MergeArgs(string existing)
        {
            string a = (existing ?? "").Trim(), add = "";
            if (!Regex.IsMatch(a, @"(^|\s)-console(\s|$)", RegexOptions.IgnoreCase)) add += "-console ";
            if (!Regex.IsMatch(a, @"(^|\s)-norunaway(\s|$)", RegexOptions.IgnoreCase)) add += "-norunaway ";
            return (add + a).Trim();
        }

        // The options for our shortcut: everything from the player's own shortcut for
        // this copy. With no shortcut for it, borrow a startup script from another
        // Tribes shortcut, but only if this copy has that script.
        public static string LaunchArguments(string game, List<ShortcutInfo> shortcuts)
        {
            var own = PlayerShortcut(game, shortcuts, true);
            if (own != null) return MergeArgs(own.Arguments);
            string exec = "";
            foreach (var s in shortcuts)
            {
                Match m = ExecRx.Match(s.Arguments ?? "");
                if (m.Success && File.Exists(Sub(game, "Content/System/" + m.Groups[1].Value.Trim('"')))) { exec = m.Groups[1].Value; break; }
            }
            if (exec == "" && File.Exists(Sub(game, "Content/System/autoexec.ini"))) exec = "autoexec.ini";
            return "-console -norunaway" + (exec != "" ? " -exec=" + exec : "");
        }

        // Shortcuts the player already has keep starting the old install: say which.
        public static string OldShortcutNote(string game, List<ShortcutInfo> shortcuts)
        {
            var old = OwnShortcutsFor(game, shortcuts);
            if (old.Count == 0) return "";
            return "\r\n\r\nThese shortcuts of yours are left as they are, so they still start the OLD copy in Program Files:\r\n" +
                   string.Join("\r\n", old.Select(s => "  " + s.Path)) + "\r\nUse the new shortcut instead, or change or delete these.";
        }

        // The original stays after a move; it can go once the copy is proven.
        public static string OldInstallNote(string game, long bytes)
        {
            if (bytes < 0) { try { bytes = Platform.SafeFiles(game, "*").Sum(f => { try { return new FileInfo(f).Length; } catch { return 0L; } }); } catch { bytes = 0; } }
            return "Your original install is still in:\r\n  " + game + (bytes > 0 ? string.Format(" ({0:N1} GB)", bytes / 1073741824.0) : "") +
                   "\r\nOnce you're sure the copy works well, you can delete that folder to free up the space. Deleting the folder is the safe way: the game's uninstaller may also remove Windows registry entries (such as the CD key) that the copy still uses.";
        }

        static string RunAsNote(string game, List<ShortcutInfo> shortcuts)
        {
            var own = PlayerShortcut(game, shortcuts, true);
            return own != null && own.RunAsAdmin ? "\r\n  (and \"Run as administrator\" ticked, like yours)" : "";
        }

        public static string ShortcutPath() { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Desktop), ShortcutName); }

        static bool HasShortcut(string game, string args, List<ShortcutInfo> shortcuts)
        {
            string path = ShortcutPath(), exe = Sub(game, "Program/Bin/" + ExeName);
            return shortcuts.Any(s => string.Equals(s.Path, path, StringComparison.OrdinalIgnoreCase)
                                   && string.Equals(s.Target, exe, StringComparison.OrdinalIgnoreCase)
                                   && string.Equals(s.Arguments, args, StringComparison.Ordinal));
        }

        // ------------------------------------------------------------ the fixes
        static readonly Want[] NetWants =
        {
            new Want(MainIni, "Engine.Player", "ConfiguredInternetSpeed", GoodNetSpeed, true),
            new Want(MainIni, "Engine.Player", "ConfiguredLanSpeed", GoodNetSpeed, true),
            new Want(MainIni, "IpDrv.TcpNetDriver", "MaxClientRate", GoodNetSpeed, true),
            new Want(MainIni, "IpDrv.TcpNetDriver", "MaxInternetClientRate", GoodNetSpeed, true),
            new Want(MainIni, "IpDrv.TcpNetDriver", "NetServerMaxTickRate", GoodTickRate, true),
            new Want(MainIni, "IpDrv.TcpNetDriver", "LanServerMaxTickRate", GoodTickRate, true),
            new Want(MainIni, "Engine.DemoRecDriver", "MaxClientRate", GoodNetSpeed, true),
            new Want(UserIni, "Engine.PlayerController", "bDynamicNetSpeed", "False", false),
        };
        static readonly Want[] VideoMemWants = { new Want(MainIni, "Compatibility", "RequireMinSpec", "False", false) };
        // The demo recorder writes a frame only when 1/NetServerMaxTickRate seconds have passed since the last one.
        static readonly Want[] DemoRateWants = { new Want(MainIni, "Engine.DemoRecDriver", "NetServerMaxTickRate", GoodDemoRate, true) };

        public const string FrameCapHelp =
            "Tribes' physics break above about 200 fps, so the frame rate must never be fully unlimited.\r\n\r\n" +
            "The game has only two choices: capped at 90 fps (the default, and safe), or no limit at all. " +
            "It can't be told to stop at 200 by itself.\r\n\r\n" +
            "To play above 90 safely:\r\n" +
            " 1. Turn the cap off (bCapFramerate=False under [Engine.LevelInfo] in Program\\Bin\\TV_CD_DVD.ini).\r\n" +
            " 2. Cap it at 200 outside the game:\r\n" +
            "    - NVIDIA: right-click the desktop > NVIDIA Control Panel > Manage 3D Settings > Program Settings > " +
            "pick tv_cd_dvd.exe (or Add it) > Max Frame Rate = 200.\r\n" +
            "    - AMD or Intel: RivaTuner Statistics Server (RTSS), Framerate limit = 200, with a profile for tv_cd_dvd.exe.";

        public static List<FixDef> Fixes()
        {
            return new List<FixDef>
            {
                new FixDef { Id = "relocate", Title = "Move the game out of Program Files",
                    Why = "Windows 10 and newer stop old games saving settings and downloads inside Program Files. This copies the game to C:\\Games\\Tribes Vengeance, where it can save. Your original install stays exactly as it is." },
                new FixDef { Id = "net", Wants = NetWants, Title = "Apply the community network settings",
                    Why = "Net speed, client rate and internet client rate 100000, server tick 100, and dynamic net speed off. Smoother online play and much faster downloads of maps and mods from servers. A value already higher than these is left alone." },
                new FixDef { Id = "videomem", Wants = VideoMemWants, Title = "Turn off the \"not enough video memory\" warning",
                    Why = "A harmless 2004 warning that pops up on modern graphics cards at every launch." },
                new FixDef { Id = "framerate", DefaultOn = false, Title = "Frame rate safe for Tribes physics (90 cap, or 200 set outside the game)", Why = FrameCapHelp },
                new FixDef { Id = "cursor", Title = "Make menu clicks land on the arrow tip",
                    Why = "The menu arrow's picture has an empty top row, but the game puts the click point at the picture's corner, so clicks land a few pixels above the tip (more on bigger screens: about 2 px at 1080p, 5 px at 4K). This moves the arrow's hot spot down one row (MouseCursorOffset Y=0.03125 in Content\\System\\GuiBase.ini). Only the arrow's line is changed, and only if it's still the stock 0,0; a value you set yourself is left alone." },
                new FixDef { Id = "demorate", Wants = DemoRateWants, Title = "Record demos at your full frame rate (smoother replays)",
                    Why = "The game's own recorder (demorec) writes at most 60 frames a second, and at the game's 90 fps that works out as every second frame: about 45 a second. That's why fast players look choppy in a demo next to live play. This raises the recorder's limit to 200 (NetServerMaxTickRate under [Engine.DemoRecDriver] in TV_CD_DVD.ini), so a new demo keeps every frame you saw.\r\n\r\nOnly new recordings change, and their files come out about twice as big. Demos you already have stay as they are. Online play isn't touched: this setting is only read by the demo recorder. A value already higher is left alone." },
                new FixDef { Id = "hosts", WritesGame = false, Title = "Stop server browser freezes from old hosts-file lines",
                    Why = "The game asks for the server list from tribesv.ms15.tribesv.org (and two other tribesv names). Lines left in Windows' hosts file from an old master-server test or the OpenSpy days can send those names to an address where no master answers, like 127.0.0.1. Then the whole game freezes for a couple of seconds or more every time the server list refreshes.\r\n\r\nThe check tries each address the hosts file names for those servers. Lines where a master answers are left alone. Lines where nothing answers are turned off by putting # in front (not deleted), so the game finds the real master again. The hosts file is backed up first and Undo puts it back. Changing it needs admin permission." },
                new FixDef { Id = "hostsadd", DefaultOn = false, WritesGame = false, Title = "Backup master server (for when the server list is down)",
                    Why = "If the community's master server ever goes down again (or the tribesv.org name stops working), the in-game server list goes empty. This adds lines to Windows' hosts file that send the server list to a backup master that is answering right now (by default James's, chompo.asuscomm.com; put other names or addresses, one per line, in backup-masters.txt next to this program to try those first).\r\n\r\nIt is only offered while the normal server list isn't answering, and it's never ticked for you. The lines are marked as added by the Checkup. When they're there, this row offers to take them out again, and if the backup ever stops answering, the hosts-file check above turns them off. The hosts file is backed up first, Undo puts it back, and it needs admin permission." },
                new FixDef { Id = "oldnofog", Title = "Remove the old no-fog hack (Entry.dll)",
                    Why = "Striker's old no-fog hack is Program\\Bin\\Entry.dll, which the game loads by itself at startup (no normal install has it), plus the injector programs TVinjekkt.exe and Tribes3dll.exe. It turns fog off by hooking the graphics, and it also puts \"anon\" or \"admin\" text in the top left and a permanent little arrow in the middle of the screen. Fog is now handled by the servers' NoFog mod, with fog levels you pick in game.\r\n\r\nThis moves those files into the Checkup's backup folder (nothing is deleted) and Undo puts them back. Fog lines in your own startup scripts (like DistanceFog lines in WepR.ini) are yours, so they're left alone." },
                new FixDef { Id = "bringover", DefaultOn = false, Title = "Bring your maps, demos and sound packs over from your other install",
                    Why = "When Tribes is installed more than once (for example a fresh community install next to your old one), your old install can have things the new one doesn't: extra maps, demo recordings, custom sound packs, skin packs, profiles, HUD layouts and startup scripts.\r\n\r\nThis copies every file your other install has and this one DOESN'T. It never overwrites a file that's already here, so this install's own settings stay as they are; settings files that differ are only listed, for you to compare by hand. Code packages (.u, .dll) are left out on purpose: a different or extra package is exactly what gets you kicked from servers with \"Corrupt Game Files\", so those are listed too. Your other install isn't changed, and Undo moves the copied files back out." },
                new FixDef { Id = "cache", Title = "Lower CacheSizeMegs if it is set crash-high",
                    Why = "A too-large cache (some guides say half your video memory) crashes the game. This sets a safe 256, only when yours is above 512." },
                new FixDef { Id = "resolution", Title = "Set a sensible resolution for your screen",
                    Why = "Only changed if the game is on an old or wrong resolution. On a 4K screen it suggests half size, where the on-screen display is readable. A modern resolution you picked is kept." },
                new FixDef { Id = "readonly", Title = "Clear read-only marks so the game can save",
                    Why = "Read-only settings files stop the game saving your changes. (These are always cleared before any other change to the game's files.)" },
                new FixDef { Id = "compat", WritesGame = false, Title = "Clean Windows compatibility modes, set the high-DPI option",
                    Why = "Removes old \"run as Windows XP\" modes that cause trouble, and on a scaled screen sets the option Windows would otherwise add with a message in the middle of the game." },
                new FixDef { Id = "shortcut", WritesGame = false, Title = "Desktop shortcut with -norunaway (keeps your own options)",
                    Why = "-norunaway stops the \"runaway loop\" crash; -console gives you the console. The new shortcut copies EVERY option from the shortcut you already use for this copy (your startup script like -exec=WepR.INI, -windowed, anything else) and only adds -console and -norunaway if they're missing. Your own shortcut is left as it is. If it already has both, nothing is needed." },
                new FixDef { Id = "hidden", Title = "Bring back settings Windows hid in VirtualStore",
                    Why = "When the game is in Program Files, Windows can quietly save its files in a hidden folder instead. This copies them back to where the game looks." },
                new FixDef { Id = "mouseaccel", DefaultOn = false, WritesGame = false, Title = "Turn off mouse acceleration (Windows)",
                    Why = "Windows \"Enhance pointer precision\" adds mouse acceleration to every game, so the same hand movement aims differently depending on speed. Tribes itself has no mouse-acceleration setting. NOTE: this is a Windows setting for your whole PC, not just Tribes, so it is left unticked. Your old values are backed up and Undo puts them back." },
            };
        }

        // ------------------------------------------------------------ menu cursor hot spot
        const string GuiIni = "Content/System/GuiBase.ini", GuiSection = "TribesGui.TribesGUIController", CursorKey = "MouseCursorOffset";
        const string CursorFixed = "MouseCursorOffset=(X=0.000000,Y=0.031250,Z=0.000000)";

        // The FIRST MouseCursorOffset line is the arrow's (the second is the resize cursor's).
        // Returns {X, Y} of that line, or null if the file, section or line isn't there.
        static double[] ArrowOffset(IniFile ini, out int line)
        {
            line = ini.FirstKeyLine(GuiSection, CursorKey);
            if (line < 0) return null;
            string text = ini.Lines[line];
            Func<string, double> num = name =>
            {
                Match m = Regex.Match(text, @"\b" + name + @"\s*=\s*([-+0-9.eE]+)", RegexOptions.IgnoreCase);
                double v; return m.Success && double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : 0;
            };
            return new[] { num("X"), num("Y") };
        }

        static bool WantOk(IniFile ini, Want w)
        {
            string cur = ini.Get(w.Section, w.Key);
            if (w.Min) { long n; return long.TryParse(cur, out n) && n >= long.Parse(w.Value); }
            return string.Equals(cur ?? "", w.Value, StringComparison.OrdinalIgnoreCase);
        }

        static List<string> BadWants(string game, Want[] wants)
        {
            var bad = new List<string>(); var cache = new Dictionary<string, IniFile>();
            foreach (var w in wants)
            {
                if (!cache.ContainsKey(w.Rel)) { string p = Sub(game, w.Rel); cache[w.Rel] = File.Exists(p) ? IniFile.Load(p) : null; }
                var ini = cache[w.Rel];
                if (ini == null) { bad.Add(w.Key + " = " + w.Value + "   (settings file not made yet)"); continue; }
                if (!WantOk(ini, w)) bad.Add(w.Key + " = " + w.Value + "   (now: " + (ini.Get(w.Section, w.Key) ?? "not set") + ")");
            }
            return bad;
        }

        // ------------------------------------------------------------ scan
        public static List<FixResult> Scan(Context ctx)
        {
            var results = new List<FixResult>();
            foreach (var fix in Fixes())
            {
                var r = new FixResult { Id = fix.Id, Title = fix.Title, Why = fix.Why, DefaultOn = fix.DefaultOn };
                try { Detect(ctx, fix, r); }
                catch (Exception e) { r.Status = FixStatus.NotApplicable; r.Summary = "couldn't check: " + e.Message; }
                results.Add(r);
            }
            return results;
        }

        static void Detect(Context ctx, FixDef fix, FixResult r)
        {
            string g = ctx.Game;
            if (fix.Wants != null)
            {
                var bad = BadWants(g, fix.Wants);
                if (bad.Count > 0) { r.Status = FixStatus.Fix; r.Summary = bad.Count + " setting(s) to change"; r.Detail = string.Join("\r\n", bad); }
                else { r.Summary = "all set"; r.Detail = string.Join("\r\n", fix.Wants.Select(w => w.Key + " = " + w.Value)); }
                return;
            }
            switch (fix.Id)
            {
                case "relocate":
                    if (!ctx.InProgramFiles) r.Summary = "not in Program Files";
                    else if (!ctx.Win10) r.Summary = "older Windows, no need";
                    else if (ctx.ExistingCopy != "")
                    {
                        r.Summary = "already copied to " + ctx.ExistingCopy + ": play that one";
                        r.Detail = "The Checkup already copied this game to:\r\n  " + ctx.ExistingCopy + "\r\nPlay that copy with the \"" + Path.GetFileNameWithoutExtension(ShortcutName) + "\" shortcut on your desktop. To fix or check the copy, pick it in the Game folder list above." +
                            OldShortcutNote(g, ctx.Shortcuts) + "\r\n\r\n" + OldInstallNote(g, -1);
                    }
                    else { r.Status = FixStatus.Fix; r.Summary = "will copy it to " + ctx.Destination; r.Detail = "The game is in:\r\n  " + g + "\r\nIt will be copied to:\r\n  " + ctx.Destination + "\r\nThe original is left exactly as it is." +
                        "\r\n\r\nEverything in the game folder comes along (your HUD, scripts like -exec ones, maps, mods), plus any newer settings Windows kept in its hidden VirtualStore folder. " +
                        "A desktop shortcut for the copy is made with the same options as your current one:\r\n  " + LaunchArguments(g, ctx.Shortcuts) + RunAsNote(g, ctx.Shortcuts) +
                        "\r\n\r\nThe original's Windows compatibility settings (such as \"Run this program as an administrator\") are given to the copy too." +
                        "\r\n\r\nThe new shortcut is called \"" + Path.GetFileNameWithoutExtension(ShortcutName) + "\" and goes on your desktop:\r\n  " + ShortcutPath() + OldShortcutNote(g, ctx.Shortcuts); }
                    break;
                case "framerate":
                {
                    string p = Sub(g, MainIni);
                    string cap = File.Exists(p) ? IniFile.Load(p).Get(FrameCapSection, "bCapFramerate") : null;
                    if (string.Equals(cap, "False", StringComparison.OrdinalIgnoreCase))
                    {
                        r.Status = FixStatus.Fix;
                        r.Summary = "UNCAPPED: only safe if you cap it at 200 outside the game";
                        r.Detail = "bCapFramerate is False, so the game itself has no frame limit.\r\nIf you already cap it at 200 in your graphics driver or RTSS, leave this unticked.\r\nIf you don't, tick it: it turns the game's own 90 fps cap back on (safe, but lower).";
                    }
                    else { r.Summary = "capped at 90 fps (the safe default)"; r.Detail = "The game is on its own 90 fps cap, which is safe. See above for how to go higher safely."; }
                    break;
                }
                case "cursor":
                {
                    string p = Sub(g, GuiIni); int line = -1;
                    double[] xy = File.Exists(p) ? ArrowOffset(IniFile.Load(p), out line) : null;
                    if (xy == null) { r.Status = FixStatus.NotApplicable; r.Summary = "no menu cursor setting found in GuiBase.ini"; }
                    else if (xy[0] == 0 && xy[1] == 0) { r.Status = FixStatus.Fix; r.Summary = "stock hot spot: clicks land above the tip"; r.Detail = "Now:   " + IniFile.Load(p).Lines[line].Trim() + "\r\nAfter: " + CursorFixed; }
                    else { r.Summary = "already set (Y=" + xy[1].ToString(CultureInfo.InvariantCulture) + ")"; r.Detail = IniFile.Load(p).Lines[line].Trim(); }
                    break;
                }
                case "hosts":
                {
                    var hl = ctx.HostsLines;
                    if (hl == null) { r.Status = FixStatus.NotApplicable; r.Summary = "couldn't read the hosts file"; break; }
                    var dead = hl.Where(x => x.Dead).ToList();
                    if (dead.Count > 0)
                    {
                        r.Status = FixStatus.Fix;
                        r.Summary = dead.Count + " hosts-file line(s) send the server list to " + string.Join(", ", dead.Select(x => x.Ip).Distinct()) + ", where no master answers";
                        r.Detail = "In " + HostsFile() + ":\r\n" + string.Join("\r\n", dead.Select(x => "  " + x.Text)) + "\r\n\r\nThese get a # in front, so they're kept but ignored.";
                    }
                    else if (hl.Count > 0) { r.Summary = "hosts file points the server list at a working master (" + string.Join(", ", hl.Select(x => x.Ip).Distinct()) + ")"; r.Detail = string.Join("\r\n", hl.Select(x => x.Text)) + "\r\n\r\nLeft alone."; }
                    else r.Summary = "no master-server lines in the hosts file (normal)";
                    if (hl.Count > dead.Count && dead.Count > 0) r.Detail += "\r\n\r\nLeft alone (a master answers there):\r\n" + string.Join("\r\n", hl.Where(x => !x.Dead).Select(x => "  " + x.Text));
                    break;
                }
                case "hostsadd":
                {
                    var hl = ctx.HostsLines;
                    var ours = hl == null ? new List<HostsLine>() : hl.Where(x => x.Ours).ToList();
                    if (hl == null) { r.Status = FixStatus.NotApplicable; r.Summary = "couldn't read the hosts file"; }
                    else if (ours.Count > 0)
                    {
                        r.Status = FixStatus.Fix;
                        r.Summary = "backup master lines are in your hosts file (" + string.Join(", ", ours.Select(x => x.Ip).Distinct()) + "): tick to take them out";
                        r.Detail = string.Join("\r\n", ours.Select(x => "  " + x.Text)) + "\r\n\r\nTake them out once the normal server list works again.";
                    }
                    else if (hl.Any(x => x.Dead)) { r.Status = FixStatus.NotApplicable; r.Summary = "fix the hosts-file row first, then Check again"; }
                    else if (ctx.MasterUp) r.Summary = "the server list is answering: no backup needed";
                    else if (ctx.BackupHost != "")
                    {
                        r.Status = FixStatus.Fix;
                        r.Summary = "the server list isn't answering: tick to use the backup master " + ctx.BackupHost + " (" + ctx.BackupIp + ")";
                        r.Detail = "Lines to add to " + HostsFile() + ":\r\n" + string.Join("\r\n", MasterNames.Select(n => "  " + ctx.BackupIp + " " + n + "    " + BackupTag + " (" + ctx.BackupHost + ")"));
                    }
                    else { r.Status = FixStatus.NotApplicable; r.Summary = "the server list isn't answering, and no backup master answers either"; r.Detail = "Tried: " + string.Join(", ", BackupMasters()); }
                    break;
                }
                case "oldnofog":
                {
                    var files = OldHackFiles(g);
                    if (files.Count == 0) { r.Summary = "not installed"; break; }
                    r.Status = FixStatus.Fix;
                    r.Summary = "found " + string.Join(", ", files.Select(Path.GetFileName)) + ": move to the backup";
                    var lines = new List<string>();
                    foreach (string f in files)
                    {
                        string full = Sub(g, f), note = "";
                        try
                        {
                            var fi = new FileInfo(full);
                            note = " (" + fi.Length.ToString("N0") + " bytes" + (Path.GetFileName(f).Equals("Entry.dll", StringComparison.OrdinalIgnoreCase) && HexHash(full).StartsWith(KnownEntryHash) ? ", the known Striker build" : "") + ")";
                        }
                        catch { }
                        lines.Add("  " + f.Replace('/', '\\') + note);
                    }
                    var fogScripts = new List<string>();
                    try
                    {
                        string sys = Sub(g, "Content/System");
                        if (Directory.Exists(sys))
                            foreach (string ini in Directory.GetFiles(sys, "*.ini"))
                                if (File.ReadAllLines(ini).Any(l => !l.TrimStart().StartsWith(";") && Regex.IsMatch(l, @"\bset\s+\S*ZoneInfo\s+\S*Fog", RegexOptions.IgnoreCase)))
                                    fogScripts.Add(Path.GetFileName(ini));
                    }
                    catch { }
                    r.Detail = "Files to move:\r\n" + string.Join("\r\n", lines) +
                        (fogScripts.Count > 0 ? "\r\n\r\nNot touched: fog lines in your own scripts (" + string.Join(", ", fogScripts) + "). They change fog when you run them; take those lines out if you want the server's fog setting to win." : "");
                    break;
                }
                case "bringover":
                {
                    var bo = ctx.Bring;
                    if (bo == null) { r.Summary = ctx.Games.Count > 1 ? "nothing in your other installs that this one is missing" : "no other install found"; break; }
                    r.Status = FixStatus.Fix;
                    r.Summary = "from " + bo.From + ": " + BringSummary(bo) + (bo.Hookups.Count > 0 ? "; " + bo.Hookups.Count + " settings line(s) to copy by hand (see What is this?)" : "");
                    var d = new List<string> { "Copies from:\r\n  " + bo.From + "\r\ninto this install:\r\n  " + g, "", "Files (only ones missing here):" };
                    d.AddRange(bo.Files.Keys.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).Take(40).Select(x => "  " + x.Replace('/', '\\')));
                    if (bo.Files.Count > 40) d.Add("  ... and " + (bo.Files.Count - 40) + " more");
                    if (bo.Hookups.Count > 0)
                    {
                        d.Add(""); d.Add("TO SWITCH ON your sound/skin packs: these lines in your other install use them, and this install doesn't have them. Copy each line into the same file, under the same [section], in this install (it replaces that section's line for the same thing):");
                        d.AddRange(bo.Hookups.Select(x => "  " + x));
                    }
                    if (bo.Differ.Count > 0)
                    {
                        d.Add(""); d.Add("Not copied: these settings files are different in your other install. Compare them by hand if you want something from them" +
                            (bo.Files.Keys.Any(x => x.StartsWith("Content/Sounds/", StringComparison.OrdinalIgnoreCase)) ? " (a custom sound pack is usually switched on by a line in one of these, so copy that line over):" : ":"));
                        d.AddRange(bo.Differ.Take(30).Select(x => "  " + x.Replace('/', '\\')));
                    }
                    if (bo.Changed.Count > 0) { d.Add(""); d.Add("Not copied: files both installs have, but in different versions (your own replaced packs, or the other way round). Copy one by hand if it's yours:"); d.AddRange(bo.Changed.Take(30).Select(x => "  " + x.Replace('/', '\\'))); if (bo.Changed.Count > 30) d.Add("  ... and " + (bo.Changed.Count - 30) + " more"); }
                    if (bo.CodeLeft.Count > 0) { d.Add(""); d.Add("Not copied: code packages only your other install has (HUD add-ons and mods). Add them by hand only if you know the servers you play on have the same versions, or you may get the \"Corrupt Game Files\" kick. Some maps (for example bot maps) need one of these to load:"); d.AddRange(bo.CodeLeft.Take(30).Select(x => "  " + x.Replace('/', '\\'))); }
                    if (bo.Others.Count > 0) { d.Add(""); d.Add("Other installs also have files this one is missing. After this, press Check again to bring theirs too: " + string.Join("; ", bo.Others)); }
                    r.Detail = string.Join("\r\n", d);
                    break;
                }
                case "cache":
                {
                    string p = Sub(g, MainIni); int n = -1;
                    if (File.Exists(p)) int.TryParse(IniFile.Load(p).Get("Engine.GameEngine", "CacheSizeMegs"), out n);
                    if (n > MaxCache) { r.Status = FixStatus.Fix; r.Summary = "lower " + n + " to " + SafeCache; r.Detail = "CacheSizeMegs is " + n + ". Above " + MaxCache + " has crashed the game for several players. It will be set to " + SafeCache + "."; }
                    else r.Summary = "fine (now: " + (n >= 0 ? n.ToString() : "default") + ")";
                    break;
                }
                case "resolution":
                {
                    int[] now = GameResolution(g); var res = ctx.Res;
                    if (res.W > 0 && (now[0] != res.W || now[1] != res.H))
                    {
                        r.Status = FixStatus.Fix; r.Summary = "set to " + res.W + "x" + res.H + " (now " + now[0] + "x" + now[1] + ")";
                        r.Detail = "Resolution now: " + now[0] + "x" + now[1] + "\r\nSuggested: " + res.W + "x" + res.H + (res.Note != "" ? "\r\n\r\n" + res.Note : "");
                    }
                    else { r.Summary = "fine (now: " + now[0] + "x" + now[1] + ")"; r.Detail = res.Note; }
                    break;
                }
                case "readonly":
                {
                    var ro = ReadOnlyFiles(g);
                    if (ro.Count > 0) { r.Status = FixStatus.Fix; r.Summary = ro.Count + " read-only file(s)"; r.Detail = string.Join("\r\n", ro.Take(20).Select(f => f.Name)); }
                    else r.Summary = "none read-only";
                    break;
                }
                case "compat":
                {
                    string exe = Sub(g, "Program/Bin/" + ExeName);
                    string old = Platform.GetCompatMode(exe), clean = RemoveOldWindowsMode(old), nw = AddScalingFlag(clean);
                    if (nw != old.Trim())
                    {
                        r.Status = FixStatus.Fix;
                        var parts = new List<string>();
                        if (clean != old.Trim()) parts.Add("remove the old Windows-version mode");
                        if (nw != clean) parts.Add("set the high-DPI option");
                        r.Summary = string.Join(", ", parts);
                        r.Detail = "Now:   " + (old != "" ? old : "(none)") + "\r\nAfter: " + (nw != "" ? nw : "(none)");
                    }
                    else r.Summary = "already clean";
                    break;
                }
                case "shortcut":
                {
                    string args = LaunchArguments(g, ctx.Shortcuts);
                    var own = PlayerShortcut(g, ctx.Shortcuts, false);
                    string from = own != null ? "Keeps every option from your shortcut:\r\n  " + own.Path + "\r\n  " + (own.Arguments ?? "") + "\r\n\r\n" : "No shortcut of yours starts this copy, so the options are the standard ones.\r\n\r\n";
                    if (own != null && MergeArgs(own.Arguments) == (own.Arguments ?? "").Trim())
                    { r.Summary = "your shortcut \"" + Path.GetFileNameWithoutExtension(own.Path) + "\" already has -norunaway"; r.Detail = from.TrimEnd(); }
                    else if (!HasShortcut(g, args, ctx.Shortcuts))
                    {
                        r.Status = FixStatus.Fix;
                        r.Summary = own != null ? "make a shortcut with your options plus -norunaway" : "make or refresh the shortcut";
                        r.Detail = from + "New shortcut: " + ShortcutPath() + "\r\nStarts: " + Sub(g, "Program/Bin/" + ExeName) + "\r\nOptions: " + args + RunAsNote(g, ctx.Shortcuts) + (own != null ? "\r\n\r\nYour own shortcut is left as it is." : "");
                    }
                    else r.Summary = "shortcut already set";
                    break;
                }
                case "hidden":
                {
                    var missing = ctx.Hidden.Where(h => !h.Exists).ToList();
                    var differ = ctx.Hidden.Where(h => h.Exists && !h.Same).ToList();
                    if (missing.Count > 0) { r.Status = FixStatus.Fix; r.Summary = missing.Count + " hidden file(s) to bring back"; r.Detail = string.Join("\r\n", missing.Select(h => h.Rel)); }
                    else r.Summary = "nothing hidden";
                    if (differ.Count > 0) r.Detail += (r.Detail != "" ? "\r\n\r\n" : "") + "Also hidden, but a copy already exists (not touched):\r\n" + string.Join("\r\n", differ.Select(h => h.Rel));
                    break;
                }
                case "mouseaccel":
                {
                    string[] m = Platform.GetMouseAccel(); int s;
                    if (m == null) { r.Status = FixStatus.NotApplicable; r.Summary = "couldn't read the mouse setting"; }
                    else if (int.TryParse(m[0], out s) && s >= 1) { r.Status = FixStatus.Fix; r.Summary = "Enhance pointer precision is ON"; r.Detail = "Windows 'Enhance pointer precision' is on (MouseSpeed=" + m[0] + "). It will be turned off for your whole PC. Old values (" + m[0] + ", thresholds " + m[1] + "/" + m[2] + ") are backed up."; }
                    else r.Summary = "already off";
                    break;
                }
            }
        }

        // ------------------------------------------------------------ apply
        // Which folder the chosen fixes will write into, and whether that needs admin.
        public static bool Relocating(Context ctx, ICollection<string> ids) { return ids.Contains("relocate") && ctx.InProgramFiles && ctx.Win10; }
        public static string TargetFor(Context ctx, ICollection<string> ids) { return Relocating(ctx, ids) ? ctx.Destination : ctx.Game; }
        public static bool NeedsAdmin(Context ctx, ICollection<string> ids)
        {
            if (Platform.IsElevated()) return false;
            if ((ids.Contains("hosts") || ids.Contains("hostsadd")) && !Platform.CanWriteFile(HostsFile())) return true;
            string target = TargetFor(ctx, ids);
            if (Relocating(ctx, ids)) return !CanWrite(Directory.GetParent(target).FullName) && Directory.Exists(Directory.GetParent(target).FullName);
            return !CanWrite(Sub(target, "Program/Bin"));     // the backup and any game fix write here
        }

        public static ApplyResult Apply(Context ctx, ICollection<string> ids, Action<string> progress)
        {
            var res = new ApplyResult();
            string game = ctx.Game, target = game;
            if (progress == null) progress = s => { };
            if (Relocating(ctx, ids))
            {
                target = ctx.Destination;
                if (Directory.Exists(target) && Directory.EnumerateFileSystemEntries(target).Any())
                    throw new IOException(target + " already exists and is not empty. Rename or remove that folder, then try again.");
                long size = Platform.SafeFiles(game, "*").Sum(f => { try { return new FileInfo(f).Length; } catch { return 0L; } });
                var drive = new DriveInfo(Path.GetPathRoot(target));
                if (drive.AvailableFreeSpace < size * 1.05) throw new IOException("Not enough free space on " + drive.Name + " to copy the game to " + target + ".");
                progress(string.Format("Copying the game to {0} ({1:N1} GB). This can take a few minutes...", target, size / 1073741824.0));
                Platform.CopyFolder(game, target, Sub(game, BackupFolder));
                res.Log.Add(string.Format("Copied the game to {0} ({1:N1} GB). The original is still in {2}.", target, size / 1073741824.0, game));
                res.CopiedBytes = size;
                // Windows may hold the newest settings in VirtualStore: those are what the game
                // really used, so they win over the older files in Program Files.
                int brought = 0;
                foreach (var h in ctx.Hidden.Where(x => !x.Exists || (!x.Same && x.Newer)))
                {
                    try { string dst = Sub(target, h.Rel); Directory.CreateDirectory(Path.GetDirectoryName(dst)); File.Copy(h.Hidden, dst, true); brought++; }
                    catch (Exception e) { res.Log.Add("Couldn't bring along " + h.Rel + ": " + e.Message); }
                }
                if (brought > 0) res.Log.Add("Brought along " + brought + " newer settings file(s) Windows had kept in VirtualStore");
                Directory.CreateDirectory(Sub(target, BackupFolder));
                File.WriteAllText(Path.Combine(Sub(target, BackupFolder), RelocatedMarker), game);
            }
            progress("Backing up and applying...");
            var b = Backup.Start(target);
            res.BackupRoot = b.Root; res.Game = target;
            if (target != game) CarryCompatMode(game, target, b, res);

            // Read-only marks go first, or writing the other fixes fails.
            foreach (var f in ReadOnlyFiles(target))
            {
                b.Log("readonly", f.FullName.Substring(target.Length + 1).Replace('\\', '/'));
                f.IsReadOnly = false;
            }

            foreach (var fix in Fixes())
            {
                bool forced = fix.Id == "shortcut" && Relocating(ctx, ids);   // the copy needs a way to start it
                if (fix.Id == "relocate" || !(ids.Contains(fix.Id) || forced)) continue;
                // One failed fix must not stop the others: note it and carry on.
                try { ApplyOne(ctx, fix, target, b, res, progress); }
                catch (Exception e) { res.Failed.Add(fix.Title); res.Log.Add("FAILED: " + fix.Title + " (" + e.Message + ")"); }
            }
            return res;
        }

        // Windows keeps compatibility settings (Run as administrator, XP mode, high DPI...)
        // per exe path, so a copy starts with none. Give the copy the original's, exactly
        // as they are; the "compat" fix, if ticked, cleans them up afterwards.
        static void CarryCompatMode(string game, string target, Backup b, ApplyResult res)
        {
            string src = Sub(game, "Program/Bin/" + ExeName), dst = Sub(target, "Program/Bin/" + ExeName);
            try
            {
                string mine = Platform.GetCompatMode(src).Trim(), all = Platform.GetCompatMode(src, true).Trim();
                // Windows may already have an entry for the new path (from an older copy there):
                // keep it and add the original's on top.
                string had = Platform.GetCompatMode(dst).Trim();
                string flags = CombineModes(had, CombineModes(mine, all));
                if (CombineModes(mine, all) == "" || flags == CombineModes(had, "")) return;
                b.Log("mode", dst + "|" + had);
                Platform.SetCompatMode(dst, flags);
                res.Log.Add("Gave the copy the same Windows compatibility settings as the original (" + flags.TrimStart('~', ' ') + ")");
            }
            catch (Exception e) { res.Log.Add("Couldn't copy the original's Windows compatibility settings (" + e.Message + "). Check the copy's Properties > Compatibility tab."); }
        }

        // Your own settings plus the all-users ones, each flag once.
        public static string CombineModes(string mine, string all)
        {
            var flags = new List<string>();
            foreach (string f in ((mine ?? "") + " " + (all ?? "")).Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries))
                if (f != "~" && !flags.Contains(f, StringComparer.OrdinalIgnoreCase)) flags.Add(f);
            return flags.Count == 0 ? "" : "~ " + string.Join(" ", flags);
        }

        // A path or option that names the original folder points at the copy instead.
        public static string FollowCopy(string text, string from, string to)
        {
            if (string.IsNullOrEmpty(text) || string.Equals(from, to, StringComparison.OrdinalIgnoreCase)) return text ?? "";
            return Regex.Replace(text, Regex.Escape(from) + @"(?=[\\/""]|$)", to.Replace("$", "$$"), RegexOptions.IgnoreCase);
        }

        static void ApplyOne(Context ctx, FixDef fix, string target, Backup b, ApplyResult res, Action<string> progress)
        {
            {
                if (fix.Wants != null) { if (ApplyWants(target, fix.Wants, b)) res.Log.Add("Done: " + fix.Title); return; }
                switch (fix.Id)
                {
                    case "framerate":
                    {
                        string p = Sub(target, MainIni);
                        if (!File.Exists(p)) break;
                        var ini = IniFile.Load(p);
                        if (!string.Equals(ini.Get(FrameCapSection, "bCapFramerate"), "True", StringComparison.OrdinalIgnoreCase))
                        { ini.Set(FrameCapSection, "bCapFramerate", "True"); b.BackupFile(MainIni); ini.Save(); res.Log.Add("Turned the game's own 90 fps cap back on"); }
                        break;
                    }
                    case "hosts":
                    {
                        if (ctx.HostsLines == null) break;
                        var deadIps = new HashSet<string>(ctx.HostsLines.Where(x => x.Dead).Select(x => x.Ip));
                        string hp = HostsFile();
                        var now = MasterLines(hp, false).Where(x => deadIps.Contains(x.Ip)).ToList();   // fresh read, same verdicts
                        if (now.Count == 0) break;
                        var file = IniFile.Load(hp);
                        string note = "    # turned off by Tribes Vengeance Checkup " + DateTime.Now.ToString("yyyy-MM-dd") + ": no master server answers there";
                        foreach (var l in now) file.Lines[l.Index] = "# " + file.Lines[l.Index].Trim() + note;
                        b.BackupOutside(hp);
                        var fi = new FileInfo(hp); bool ro = fi.IsReadOnly;
                        if (ro) fi.IsReadOnly = false;
                        try { file.Save(); } finally { if (ro) new FileInfo(hp).IsReadOnly = true; }
                        Platform.FlushDns();
                        res.Log.Add("Turned off " + now.Count + " hosts-file line(s) that sent the server list to " + string.Join(", ", now.Select(x => x.Ip).Distinct()));
                        break;
                    }
                    case "hostsadd":
                    {
                        if (ctx.HostsLines == null) break;
                        string hp = HostsFile();
                        var file = IniFile.Load(hp);
                        var ours = MasterLines(hp, false).Where(x => x.Ours).ToList();
                        string what;
                        if (ours.Count > 0)
                        {
                            foreach (var l in ours.OrderByDescending(x => x.Index)) file.Lines.RemoveAt(l.Index);
                            what = "Took the backup master lines out of the hosts file";
                        }
                        else if (ctx.BackupIp != "")
                        {
                            // Before the last line if the file ends with a line break, so it still does.
                            int at = file.Lines.Count > 0 && file.Lines[file.Lines.Count - 1] == "" ? file.Lines.Count - 1 : file.Lines.Count;
                            file.Lines.InsertRange(at, MasterNames.Select(n => ctx.BackupIp + " " + n + "    " + BackupTag + " (" + ctx.BackupHost + ")"));
                            what = "Sent the server list to the backup master " + ctx.BackupHost + " (" + ctx.BackupIp + ") in the hosts file";
                        }
                        else break;
                        b.BackupOutside(hp);
                        var fi = new FileInfo(hp); bool ro = fi.IsReadOnly;
                        if (ro) fi.IsReadOnly = false;
                        try { file.Save(); } finally { if (ro) new FileInfo(hp).IsReadOnly = true; }
                        Platform.FlushDns();
                        res.Log.Add(what);
                        break;
                    }
                    case "oldnofog":
                    {
                        var files = OldHackFiles(target);
                        foreach (string f in files)
                        {
                            // Copied into the backup first, then taken out of the game: Undo copies it back.
                            b.BackupFile(f);
                            var fi = new FileInfo(Sub(target, f));
                            if (fi.IsReadOnly) fi.IsReadOnly = false;
                            fi.Delete();
                        }
                        if (files.Count > 0) res.Log.Add("Moved the old no-fog hack (" + string.Join(", ", files.Select(Path.GetFileName)) + ") into the backup folder");
                        break;
                    }
                    case "bringover":
                    {
                        var bo = ctx.Bring;
                        if (bo == null) break;
                        var todo = bo.Files.Where(kv => !File.Exists(Sub(target, kv.Key)) && File.Exists(kv.Value)).ToList();
                        long bytes = todo.Sum(kv => { try { return new FileInfo(kv.Value).Length; } catch { return 0L; } });
                        var drive = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(target)));
                        if (drive.AvailableFreeSpace < bytes + 268435456L) throw new IOException(string.Format("Not enough free space on {0} for {1:N1} GB.", drive.Name, bytes / 1073741824.0));
                        int done = 0; long copied = 0;
                        foreach (var kv in todo)
                        {
                            string dst = Sub(target, kv.Key);
                            b.BackupFile(kv.Key);                       // logs it as added, so Undo moves it out
                            Directory.CreateDirectory(Path.GetDirectoryName(dst));
                            File.Copy(kv.Value, dst, false);
                            try { var fi = new FileInfo(dst); if (fi.IsReadOnly) fi.IsReadOnly = false; copied += fi.Length; } catch { }
                            if (++done % 20 == 0 && progress != null) progress(string.Format("Bringing your files over: {0} of {1} ({2:N1} of {3:N1} GB)...", done, todo.Count, copied / 1073741824.0, bytes / 1073741824.0));
                        }
                        res.Log.Add(string.Format("Brought over {0} file(s) ({1:N1} GB) from {2}", done, copied / 1073741824.0, bo.From));
                        break;
                    }
                    case "cursor":
                    {
                        string p = Sub(target, GuiIni);
                        if (!File.Exists(p)) break;
                        var ini = IniFile.Load(p); int line;
                        double[] xy = ArrowOffset(ini, out line);
                        if (xy == null || xy[0] != 0 || xy[1] != 0) break;
                        ini.Lines[line] = CursorFixed;
                        b.BackupFile(GuiIni); ini.Save(); res.Log.Add("Moved the menu arrow's click point onto its tip");
                        break;
                    }
                    case "cache":
                    {
                        string p = Sub(target, MainIni);
                        if (!File.Exists(p)) break;
                        var ini = IniFile.Load(p); int n;
                        if (int.TryParse(ini.Get("Engine.GameEngine", "CacheSizeMegs"), out n) && n > MaxCache)
                        { ini.Set("Engine.GameEngine", "CacheSizeMegs", SafeCache.ToString()); b.BackupFile(MainIni); ini.Save(); res.Log.Add("Lowered CacheSizeMegs to " + SafeCache); }
                        break;
                    }
                    case "resolution":
                    {
                        var r = ctx.Res; if (r.W <= 0) break;
                        string p = Sub(target, MainIni);
                        if (File.Exists(p))
                        {
                            var ini = IniFile.Load(p);
                            ini.Set("WinDrv.WindowsClient", "FullscreenViewportX", r.W.ToString());
                            ini.Set("WinDrv.WindowsClient", "FullscreenViewportY", r.H.ToString());
                            if (ini.Changed) { b.BackupFile(MainIni); ini.Save(); res.Log.Add("Set the resolution to " + r.W + "x" + r.H); }
                        }
                        // Offer it in the in-game video menu too.
                        string guiRel = "Program/Bin/TribesGUIState.ini", gp = Sub(target, guiRel);
                        if (File.Exists(gp))
                        {
                            var gui = IniFile.Load(gp); int last = -1; bool have = false;
                            var rx = new Regex(@"^\s*ScreenResolutionChoices\s*=\s*(.*)$", RegexOptions.IgnoreCase);
                            for (int i = 0; i < gui.Lines.Count; i++)
                            {
                                Match m = rx.Match(gui.Lines[i]);
                                if (m.Success) { last = i; if (Regex.IsMatch(m.Groups[1].Value.Trim(), "^\"?" + r.W + "x" + r.H + @"(\D|$)")) have = true; }
                            }
                            if (last >= 0 && !have)
                            {
                                gui.Lines.Insert(last + 1, Regex.Replace(gui.Lines[last], @"\d+x\d+", r.W + "x" + r.H));
                                b.BackupFile(guiRel); gui.Save();
                            }
                        }
                        break;
                    }
                    case "readonly": res.Log.Add("Cleared read-only marks"); break;     // done above
                    case "compat":
                    {
                        string exe = Sub(target, "Program/Bin/" + ExeName);
                        string old = Platform.GetCompatMode(exe), nw = AddScalingFlag(RemoveOldWindowsMode(old));
                        if (nw != old.Trim()) { b.Log("mode", exe + "|" + old); Platform.SetCompatMode(exe, nw); res.Log.Add("Cleaned the Windows compatibility settings"); }
                        break;
                    }
                    case "shortcut":
                    {
                        // Options, Start-in folder and "Run as administrator" all come from the
                        // player's own shortcut. Anything naming the old folder follows the copy.
                        var own = PlayerShortcut(ctx.Game, ctx.Shortcuts, true);
                        string lnk = ShortcutPath();
                        string args = FollowCopy(LaunchArguments(ctx.Game, ctx.Shortcuts), ctx.Game, target);
                        string work = own != null ? FollowCopy(own.WorkDir, ctx.Game, target) : "";
                        if (string.IsNullOrEmpty(work) || !Directory.Exists(work)) work = Sub(target, "Program/Bin");
                        bool runAs = own != null && own.RunAsAdmin;
                        if (File.Exists(lnk)) File.Copy(lnk, Path.Combine(b.Root, "previous-shortcut.lnk"), true);
                        b.Log("shortcut", lnk);
                        Platform.CreateShortcut(lnk, Sub(target, "Program/Bin/" + ExeName), work, args);
                        res.ShortcutMade = lnk;
                        res.Log.Add("Made the desktop shortcut " + Path.GetFileNameWithoutExtension(lnk) + " with: " + args);
                        if (runAs)
                        {
                            try { Platform.SetRunAs(lnk); res.Log.Add("It runs as administrator, like your own shortcut"); }
                            catch (Exception e) { res.Log.Add("Couldn't tick \"Run as administrator\" on the new shortcut (" + e.Message + "). Your own shortcut has it: tick it by hand under Properties > Advanced."); }
                        }
                        break;
                    }
                    case "hidden":
                        foreach (var h in ctx.Hidden.Where(x => !x.Exists))
                        {
                            b.BackupFile(h.Rel);
                            string dst = Sub(target, h.Rel);
                            Directory.CreateDirectory(Path.GetDirectoryName(dst));
                            File.Copy(h.Hidden, dst, true);
                        }
                        res.Log.Add("Brought back the hidden settings files");
                        break;
                    case "mouseaccel":
                    {
                        string[] m = Platform.GetMouseAccel(); int s;
                        if (m != null && int.TryParse(m[0], out s) && s >= 1)
                        { b.Log("mouseaccel", m[0] + "|" + m[1] + "|" + m[2]); Platform.SetMouseAccel("0", "0", "0"); res.Log.Add("Turned off Windows mouse acceleration (whole PC)"); }
                        break;
                    }
                }
            }
        }

        // Group by file, edit each file once. (Plain code on purpose: the PowerShell
        // version's Group-Object broke on Windows PowerShell 5.1.)
        static bool ApplyWants(string target, Want[] wants, Backup b)
        {
            bool any = false;
            foreach (string rel in wants.Select(w => w.Rel).Distinct())
            {
                string path = Sub(target, rel);
                IniFile ini = null;
                bool creating = !File.Exists(path);
                if (!creating) ini = IniFile.Load(path);
                else if (rel == MainIni && File.Exists(Sub(target, "Program/Bin/Default.ini"))) { ini = IniFile.Load(Sub(target, "Program/Bin/Default.ini")); ini.Path = path; }
                if (ini == null) continue;      // e.g. User.ini really absent: skip
                bool changed = false;
                foreach (var w in wants.Where(x => x.Rel == rel))
                    if (!WantOk(ini, w)) { ini.Set(w.Section, w.Key, w.Value); changed = true; }
                if (changed || creating) { b.BackupFile(rel); ini.Save(); any = true; }
            }
            return any;
        }

        // ------------------------------------------------------------ undo
        public static bool CanUndo(string game)
        {
            string root = Sub(game, BackupFolder);
            return Directory.Exists(root) && Directory.GetDirectories(root).Any(d => !d.EndsWith("-undone"));
        }

        // Undo needs admin if the game folder or a file the last run changed outside it
        // (the hosts file) is protected.
        public static bool UndoNeedsAdmin(string game)
        {
            if (Platform.IsElevated()) return false;
            if (!CanWrite(Sub(game, "Program/Bin"))) return true;
            string last = LastBackup(game);
            string log = last == null ? null : Path.Combine(last, "changed.txt");
            if (log == null || !File.Exists(log)) return false;
            return File.ReadAllLines(log, Encoding.UTF8).Where(l => l.StartsWith("outside|")).Any(l => File.Exists(l.Substring(8)) && !Platform.CanWriteFile(l.Substring(8)));
        }

        static string LastBackup(string game)
        {
            string root = Sub(game, BackupFolder);
            return Directory.Exists(root) ? Directory.GetDirectories(root).Where(d => !d.EndsWith("-undone")).OrderBy(d => d, StringComparer.Ordinal).LastOrDefault() : null;
        }

        public static List<string> UndoLast(string game)
        {
            var outp = new List<string>();
            string root = Sub(game, BackupFolder);
            string last = LastBackup(game);
            if (last == null) { outp.Add("There is nothing to undo in " + game + "."); return outp; }
            string log = Path.Combine(last, "changed.txt");
            if (File.Exists(log))
            {
                var readOnly = new List<string>(); var movedOut = new List<string>();
                // Newest change first, so two changes to one setting end at the original value.
                foreach (string line in File.ReadAllLines(log, Encoding.UTF8).Reverse())
                {
                    int bar = line.IndexOf('|'); if (bar < 0) continue;
                    string kind = line.Substring(0, bar), rel = line.Substring(bar + 1);
                    switch (kind)
                    {
                        case "readonly": readOnly.Add(rel); break;
                        case "mode":
                        {
                            int k = rel.IndexOf('|');
                            string exe = k >= 0 ? rel.Substring(0, k) : Sub(game, "Program/Bin/" + ExeName), flags = k >= 0 ? rel.Substring(k + 1) : rel;
                            Platform.SetCompatMode(exe, flags); outp.Add("Put back the Windows compatibility settings"); break;
                        }
                        case "mouseaccel":
                        {
                            string[] v = rel.Split('|');
                            if (v.Length == 3) { Platform.SetMouseAccel(v[0], v[1], v[2]); outp.Add("Put back the Windows mouse-acceleration setting"); }
                            break;
                        }
                        case "shortcut":
                        {
                            if (File.Exists(rel)) { File.Copy(rel, Path.Combine(last, Path.GetFileName(rel)), true); File.Delete(rel); outp.Add("Removed the desktop shortcut"); }
                            string before = Path.Combine(last, "previous-shortcut.lnk");
                            if (File.Exists(before)) { File.Copy(before, rel, true); outp.Add("Put back the shortcut that was there before"); }
                            break;
                        }
                        case "changed":
                            File.Copy(Sub(last, "files/" + rel), Sub(game, rel), true); outp.Add("Put back " + rel); break;
                        case "outside":     // a file outside the game, such as the hosts file
                        {
                            string saved = Path.Combine(Path.Combine(last, "outside"), Path.GetFileName(rel));
                            if (!File.Exists(saved)) break;
                            var fi = new FileInfo(rel); bool ro = fi.Exists && fi.IsReadOnly;
                            if (ro) fi.IsReadOnly = false;
                            try { File.Copy(saved, rel, true); } finally { if (ro) new FileInfo(rel).IsReadOnly = true; }
                            if (string.Equals(rel, HostsFile(), StringComparison.OrdinalIgnoreCase)) Platform.FlushDns();
                            outp.Add("Put back " + rel);
                            break;
                        }
                        case "added":
                        {
                            string dst = Sub(game, rel);
                            if (File.Exists(dst))
                            {
                                // Moved, never deleted: it may be a save the player has used since.
                                string keep = Sub(last, "removed/" + rel);
                                Directory.CreateDirectory(Path.GetDirectoryName(keep));
                                if (File.Exists(keep)) File.Delete(keep);
                                try { File.Move(dst, keep); } catch { File.Copy(dst, keep, true); File.Delete(dst); }
                                movedOut.Add(rel);
                            }
                            break;
                        }
                    }
                }
                if (movedOut.Count <= 10) outp.AddRange(movedOut.Select(x => "Moved out " + x));
                else outp.Add("Moved out the " + movedOut.Count + " files that were added (kept in " + Path.Combine(last, "removed") + ")");
                // Last, because the marks would block putting the files back.
                foreach (string rel in readOnly)
                {
                    try { var f = new FileInfo(Sub(game, rel)); if (f.Exists) f.IsReadOnly = true; } catch { }
                }
            }
            Directory.Move(last, last + "-undone");
            outp.Add("Your earlier settings are back. Copies of everything are still in " + root + ".");
            return outp;
        }
    }

    // One backup folder per run, inside the game: tv-checkup-backup\<date-time>.
    public sealed class Backup
    {
        public string Root;
        readonly string game;
        readonly HashSet<string> backed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Backup(string game, string root) { this.game = game; Root = root; }

        public static Backup Start(string game)
        {
            string baseDir = Engine.Sub(game, Engine.BackupFolder);
            string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss"), name = stamp;
            for (int n = 2; Directory.Exists(baseDir) && Directory.GetDirectories(baseDir, name + "*").Length > 0; n++) name = stamp + "-" + n;
            string root = Path.Combine(baseDir, name);
            Directory.CreateDirectory(root);
            return new Backup(game, root);
        }

        public void Log(string kind, string detail)
        {
            File.AppendAllText(Path.Combine(Root, "changed.txt"), kind + "|" + detail + "\r\n", new UTF8Encoding(false));
        }

        // A file outside the game (the hosts file): copied to <backup>\outside\, put back by Undo.
        public void BackupOutside(string path)
        {
            if (!backed.Add("outside|" + path)) return;
            string dir = Path.Combine(Root, "outside");
            Directory.CreateDirectory(dir);
            File.Copy(path, Path.Combine(dir, Path.GetFileName(path)), true);
            Log("outside", path);
        }

        // Call before changing a file. Remembers files that didn't exist, so undo can move them out.
        public void BackupFile(string rel)
        {
            if (!backed.Add(rel)) return;
            string src = Engine.Sub(game, rel);
            if (File.Exists(src))
            {
                string dst = Engine.Sub(Root, "files/" + rel);
                Directory.CreateDirectory(Path.GetDirectoryName(dst));
                File.Copy(src, dst, true);
                Log("changed", rel);
            }
            else Log("added", rel);
        }
    }
}
