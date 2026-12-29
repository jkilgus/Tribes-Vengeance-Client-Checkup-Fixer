// Engine test for the Program Files move, run under Mono on Linux with a fake robocopy.
using System; using System.IO; using System.Linq; using System.Collections.Generic; using TvCheckup;
class T
{
    static int fails = 0;
    static void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS " : "FAIL ") + what); if (!ok) fails++; }
    static void W(string p, string t) { Directory.CreateDirectory(Path.GetDirectoryName(p)); File.WriteAllText(p, t); }
    static string R(string p) { return File.Exists(p) ? File.ReadAllText(p) : "<missing>"; }
    static void Clean(string root)
    {
        if (!Directory.Exists(root)) return;
        foreach (var f in Directory.GetFiles(root, "*", SearchOption.AllDirectories)) new FileInfo(f).IsReadOnly = false;
        Directory.Delete(root, true);
    }

    static int Main(string[] a)
    {
        string real = a[0];   // folder with the real TV ini files
        string root = "/tmp/tvt"; Clean(root);
        string game = root + "/pf86/VUGames/Tribes Vengeance", bin = game + "/Program/Bin", vs = root + "/vstore", dest = root + "/Games/Tribes Vengeance";
        Directory.CreateDirectory(bin);
        foreach (string f in new[] { "TV_CD_DVD.ini", "User.ini", "Default.ini", "TribesGUIState.ini" }) File.Copy(Path.Combine(real, f), Path.Combine(bin, f));
        W(bin + "/TV_CD_DVD.exe", "fake exe");
        Directory.CreateDirectory(game + "/Content/System");
        File.Copy(a[1], game + "/Content/System/GuiBase.ini");
        W(game + "/Content/System/WepR.ini", "weapon positions\r\nset ZoneInfo DistanceFogStart 50\r\n");
        W(bin + "/Entry.dll", new string('e', 20992));
        W(bin + "/TVinjekkt.exe", "injector"); W(bin + "/TVinjekkt.ini", "cfg"); W(bin + "/Tribes3dll.exe", "injector2");
        W(game + "/Content/Maps/MP-Test.tvm", new string('m', 5000));
        W(game + "/Content/HUD/MyHud.u", "custom hud");
        W(game + "/tv-checkup-backup/20261201-000000/changed.txt", "old backup, must not be copied");
        new FileInfo(bin + "/User.ini").IsReadOnly = true;
        // Older Program Files settings; VirtualStore holds newer ones and one only it has.
        var old = DateTime.UtcNow.AddDays(-30);
        foreach (var f in Directory.GetFiles(bin)) File.SetLastWriteTimeUtc(f, old);
        W(vs + "/Program/Bin/TV_CD_DVD.ini", R(bin + "/TV_CD_DVD.ini").Replace("[Engine.GameEngine]", "[Engine.GameEngine]\r\nVSMARK=1"));
        W(vs + "/Content/System/OnlyHidden.ini", "only in virtualstore");
        W(vs + "/Program/Bin/game.log", "skipped");
        W(vs + "/Program/Bin/Default.ini", "older hidden default");
        File.SetLastWriteTimeUtc(vs + "/Program/Bin/Default.ini", old.AddDays(-5));

        string srcExe = Engine.Sub(game, "Program/Bin/TV_CD_DVD.exe"), dstExe = Engine.Sub(dest, "Program/Bin/TV_CD_DVD.exe");
        Platform.SetCompatMode(srcExe, "~ RUNASADMIN WINXPSP3");
        Platform.SetCompatMode(dstExe, "~ HIGHDPIAWARE");   // Windows already had an entry for the new path

        Engine.OverrideDestination = dest; Engine.OverrideHiddenRoot = vs; Engine.OverrideWidth = 1920; Engine.OverrideHeight = 1080;
        Engine.OverrideShortcuts = new List<ShortcutInfo> {
            new ShortcutInfo { Path = root + "/Desktop/Games/terbs.lnk", Target = srcExe, Arguments = "-console -norunaway -exec=WepR.INI", WorkDir = bin, RunAsAdmin = true },
            new ShortcutInfo { Path = root + "/StartMenu/Tribes Vengeance.lnk", Target = srcExe, Arguments = "", WorkDir = bin } };
        var ctx = Engine.BuildContext(game);
        ctx.InProgramFiles = true; ctx.Win10 = true;   // Linux paths don't look like Program Files
        var scan = Engine.Scan(ctx);
        foreach (var r in scan) Console.WriteLine("  scan " + r.Id + ": " + r.Status + " - " + r.Summary);
        var reloc = scan.First(r => r.Id == "relocate");
        Check(reloc.Status == FixStatus.Fix && reloc.Detail.Contains("-exec=WepR.INI") && reloc.Detail.Contains("Run as administrator"), "relocate row shows the player's options and run-as");

        Check(scan.First(r => r.Id == "cursor").Status == FixStatus.Fix, "cursor row needs fixing on the stock GuiBase.ini");
        var demo = scan.First(r => r.Id == "demorate");
        Check(demo.Status == FixStatus.Fix && demo.DefaultOn && demo.Detail.Contains("now: 60"), "demo recording rate row needs fixing on the stock 60");
        var hack = scan.First(r => r.Id == "oldnofog");
        Console.WriteLine("  hack row: " + hack.Summary + " | " + hack.Detail.Replace("\r\n", " | "));
        Check(hack.Status == FixStatus.Fix && hack.DefaultOn && hack.Detail.Contains("TVinjekkt.ini") && hack.Detail.Contains("WepR.ini"), "old no-fog hack found, fog script mentioned but not touched");
        var ids = new List<string> { "oldnofog", "cursor", "demorate", "relocate", "net", "videomem", "cache", "compat", "shortcut", "hidden", "readonly" };
        var res = Engine.Apply(ctx, ids, s => Console.WriteLine("  progress: " + s));
        foreach (var l in res.Log) Console.WriteLine("  log: " + l);
        Check(res.Game == Path.GetFullPath(dest), "fixes went to the copy");
        Check(!File.Exists(dest + "/Program/Bin/Entry.dll") && !File.Exists(dest + "/Program/Bin/TVinjekkt.exe") && !File.Exists(dest + "/Program/Bin/TVinjekkt.ini") && !File.Exists(dest + "/Program/Bin/Tribes3dll.exe"), "hack files gone from the copy");
        Check(Directory.GetFiles(res.BackupRoot, "Entry.dll", SearchOption.AllDirectories).Length == 1 && File.Exists(bin + "/Entry.dll"), "Entry.dll is in the backup; the original install still has its own");
        Check(R(dest + "/Content/System/WepR.ini").Contains("set ZoneInfo DistanceFogStart 50"), "WepR.ini fog line untouched");
        Check(Engine.Scan(Engine.BuildContext(dest)).First(r => r.Id == "oldnofog").Status == FixStatus.Ok, "rescan of the copy: hack not installed");
        Check(File.Exists(dest + "/Content/HUD/MyHud.u") && File.Exists(dest + "/Content/System/WepR.ini") && File.Exists(dest + "/Content/Maps/MP-Test.tvm"), "HUD, WepR.ini and maps came along");
        Check(!File.Exists(dest + "/tv-checkup-backup/20261201-000000/changed.txt"), "the original's old backups were not copied");
        Check(R(dest + "/Program/Bin/TV_CD_DVD.ini").Contains("VSMARK=1"), "newer VirtualStore TV_CD_DVD.ini won");
        Check(R(dest + "/Content/System/OnlyHidden.ini") == "only in virtualstore", "VirtualStore-only file came along");
        Check(R(dest + "/Program/Bin/Default.ini") != "older hidden default", "older VirtualStore Default.ini did not win");
        Check(!File.Exists(dest + "/Program/Bin/game.log"), "VirtualStore log skipped");
        Check(R(dest + "/tv-checkup-backup/relocated-from.txt") == Path.GetFullPath(game), "relocated-from marker written");
        Check(!new FileInfo(dest + "/Program/Bin/User.ini").IsReadOnly, "copy's User.ini not read-only");
        Check(new FileInfo(bin + "/User.ini").IsReadOnly && R(bin + "/TV_CD_DVD.ini") == File.ReadAllText(Path.Combine(real, "TV_CD_DVD.ini")), "original install untouched");
        var ini = IniFile.Load(dest + "/Program/Bin/TV_CD_DVD.ini");
        Check(ini.Get("IpDrv.TcpNetDriver", "MaxClientRate") == "100000" && ini.Get("Compatibility", "RequireMinSpec") == "False", "net + video-mem values in the copy");
        Check(ini.Get("Engine.DemoRecDriver", "NetServerMaxTickRate") == "200" && ini.Get("IpDrv.TcpNetDriver", "NetServerMaxTickRate") != "200", "demo recording rate is 200 in the copy, the net driver's own tick rate is not the one changed");
        ini.Set("Engine.DemoRecDriver", "NetServerMaxTickRate", "240"); ini.Save();
        Check(Engine.Scan(Engine.BuildContext(dest)).First(r => r.Id == "demorate").Status == FixStatus.Ok, "a demo recording rate above 200 is left alone");
        ini.Set("Engine.DemoRecDriver", "NetServerMaxTickRate", "200"); ini.Save();
        Check(Platform.GetCompatMode(dstExe) == "~ HIGHDPIAWARE RUNASADMIN", "copy keeps its entry, gets RUNASADMIN carried, XP mode cleaned (got '" + Platform.GetCompatMode(dstExe) + "')");
        Check(res.ShortcutMade == "" && res.CopiedBytes > 5000, "result knows the copy size (no shortcut under Mono)");
        string oldNote = Engine.OldShortcutNote(game, Engine.OverrideShortcuts), instNote = Engine.OldInstallNote(game, res.CopiedBytes);
        Console.WriteLine("  notes:" + (oldNote + "\r\n\r\n" + instNote).Replace("\r\n", "\n    "));
        Check(oldNote.Contains("terbs.lnk") && oldNote.Contains("Tribes Vengeance.lnk") && instNote.Contains(game) && instNote.Contains("delete that folder"), "done message names the old shortcuts and the old install");
        var again = Engine.BuildContext(game); again.InProgramFiles = true; again.Win10 = true;
        var rel2 = Engine.Scan(again).First(r => r.Id == "relocate");
        Console.WriteLine("  second run on the original: " + rel2.Summary);
        Check(again.ExistingCopy == Path.GetFullPath(dest) && rel2.Status == FixStatus.Ok, "a second run on the original points at the copy instead of copying again");
        Check(Platform.GetCompatMode(srcExe) == "~ RUNASADMIN WINXPSP3", "original's compat settings untouched");
        Check(res.Failed.SequenceEqual(new[] { "Desktop shortcut with -norunaway (keeps your own options)" }), "only the shortcut failed (no COM under Mono: expected)");

        var gb0 = File.ReadAllLines(a[1]); var gb1 = File.ReadAllLines(dest + "/Content/System/GuiBase.ini");
        Check(gb1[80] == "MouseCursorOffset=(X=0.000000,Y=0.031250,Z=0.000000)" && gb1[81] == gb0[81] && gb1.Length == gb0.Length && Enumerable.Range(0, gb0.Length).Count(i => gb0[i] != gb1[i]) == 1, "only the arrow's cursor line changed");
        var bytes1 = File.ReadAllBytes(dest + "/Content/System/GuiBase.ini");
        Check(System.Text.Encoding.ASCII.GetString(bytes1).Split(new[] { "\r\n" }, StringSplitOptions.None).Length == gb0.Length + (File.ReadAllText(a[1]).EndsWith("\r\n") ? 1 : 0), "GuiBase.ini keeps CRLF line ends");
        Check(R(game + "/Content/System/GuiBase.ini") == R(a[1]), "original GuiBase.ini untouched");
        // Undo on the copy: settings back, carried compat mode removed (newest change undone first).
        var undo = Engine.UndoLast(dest);
        foreach (var l in undo) Console.WriteLine("  undo: " + l);
        Check(Platform.GetCompatMode(dstExe) == "~ HIGHDPIAWARE", "undo put the copy's compat entry back as it was (got '" + Platform.GetCompatMode(dstExe) + "')");
        var back = IniFile.Load(dest + "/Program/Bin/TV_CD_DVD.ini");
        Check(R(dest + "/Program/Bin/TV_CD_DVD.ini") == R(vs + "/Program/Bin/TV_CD_DVD.ini"), "undo put the copy's TV_CD_DVD.ini back byte for byte");

        Check(File.Exists(dest + "/Program/Bin/Entry.dll") && new FileInfo(dest + "/Program/Bin/Entry.dll").Length == 20992 && File.Exists(dest + "/Program/Bin/TVinjekkt.ini"), "undo put the hack files back");
        Check(File.ReadAllBytes(dest + "/Content/System/GuiBase.ini").SequenceEqual(File.ReadAllBytes(a[1])), "undo put GuiBase.ini back byte for byte");
        // A player's own hot spot is left alone.
        var own = File.ReadAllLines(dest + "/Content/System/GuiBase.ini"); own[80] = "MouseCursorOffset=(X=0.0,Y=0.05,Z=0.0)"; File.WriteAllLines(dest + "/Content/System/GuiBase.ini", own);
        var c3 = Engine.BuildContext(dest); var s3 = Engine.Scan(c3).First(r => r.Id == "cursor");
        Check(s3.Status == FixStatus.Ok && s3.Summary.Contains("0.05"), "player's own Y=0.05 is OK, not touched (" + s3.Summary + ")");
        // Small helpers.
        Check(Engine.FollowCopy("-exec=\"" + game + "\\Content\\System\\WepR.ini\" -x", game, dest) == "-exec=\"" + dest + "\\Content\\System\\WepR.ini\" -x", "FollowCopy rewrites a full path");
        Check(Engine.FollowCopy(game + " 2\\Program", game, dest) == game + " 2\\Program", "FollowCopy leaves a different folder alone");
        Check(Engine.CombineModes("~ RUNASADMIN", "~ WINXPSP3 RUNASADMIN") == "~ RUNASADMIN WINXPSP3", "CombineModes merges both hives");
        // Run-as bit on a minimal shortcut header.
        string lnk = root + "/t.lnk"; var b = new byte[0x4C + 8]; BitConverter.GetBytes(0x4C).CopyTo(b, 0); BitConverter.GetBytes(0x81).CopyTo(b, 20); File.WriteAllBytes(lnk, b);
        Check(!Platform.GetRunAs(lnk), "run-as off on a plain shortcut");
        Platform.SetRunAs(lnk);
        Check(Platform.GetRunAs(lnk) && BitConverter.ToInt32(File.ReadAllBytes(lnk), 20) == 0x2081 && File.ReadAllBytes(lnk).Length == b.Length, "run-as set, other flags kept");

        // A failed copy explains itself and leaves the original alone.
        Clean(dest);
        var ctx2 = Engine.BuildContext(game); ctx2.InProgramFiles = true; ctx2.Win10 = true;
        Environment.SetEnvironmentVariable("FAKE_ROBOCOPY_FAIL", "1");
        try { Engine.Apply(ctx2, new List<string> { "relocate", "net" }, null); Check(false, "failed copy throws"); }
        catch (IOException e) { Console.WriteLine("  error: " + e.Message.Replace("\r\n", " | ")); Check(e.Message.Contains("being used by another process") && e.Message.Contains("can be deleted"), "failed copy names the reason and the half copy"); }
        Environment.SetEnvironmentVariable("FAKE_ROBOCOPY_FAIL", null);

        // ---------------- hosts file (run against the original fake install, which still exists)
        string hg = game;
        string hosts = root + "/hosts", bfile = root + "/backup-masters.txt";
        File.WriteAllText(bfile, "# backups\r\n127.0.0.9   # dead one\r\n127.0.0.2\r\n");
        Engine.OverrideBackupFile = bfile;
        string hostsText = "# Copyright (c) 1993-2009 Microsoft Corp.\r\n#\r\n127.0.0.1 tribesv.ms15.tribesv.org\r\n127.0.0.1\ttribesv.master.tribesv.org   # tvmaster test\r\n" +
            "127.0.0.2 tribesv.available.gamespy.com\r\n127.0.0.1 www.tribesv.org\r\n# 127.0.0.1 tribesv.ms15.tribesv.org\r\n10.255.255.1 tribesv.ms3.gamespy.com\r\n1.2.3.4 example.com\r\n";
        File.WriteAllText(hosts, hostsText);
        Engine.OverrideHostsPath = hosts;
        var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Parse("127.0.0.2"), 28910); listener.Start();   // a working master
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var hc = Engine.BuildContext(hg); var hscan = Engine.Scan(hc); var hr = hscan.First(r => r.Id == "hosts");
        Console.WriteLine("  hosts scan took " + sw.ElapsedMilliseconds + " ms: " + hr.Summary);
        Check(sw.ElapsedMilliseconds < 4000, "hosts check is quick even with a dead address (" + sw.ElapsedMilliseconds + " ms)");
        Check(hr.Status == FixStatus.Fix && hc.HostsLines.Count == 4 && hc.HostsLines.Count(x => x.Dead) == 3, "3 dead master lines found, working one and non-master names ignored");
        Check(hscan.First(r => r.Id == "hostsadd").Status == FixStatus.NotApplicable, "backup row waits while stale lines are there (" + hscan.First(r => r.Id == "hostsadd").Summary + ")");
        var hres = Engine.Apply(hc, new List<string> { "hosts" }, null);
        foreach (var l in hres.Log) Console.WriteLine("  log: " + l);
        var hl = File.ReadAllText(hosts).Split(new[] { "\r\n" }, StringSplitOptions.None); var h0 = hostsText.Split(new[] { "\r\n" }, StringSplitOptions.None);
        Check(hl.Length == h0.Length && hl[2].StartsWith("# 127.0.0.1 tribesv.ms15.tribesv.org") && hl[3].StartsWith("# 127.0.0.1\ttribesv.master") && hl[7].StartsWith("# 10.255.255.1"), "dead lines commented out, CRLF kept");
        Check(hl[4] == h0[4] && hl[5] == h0[5] && hl[6] == h0[6] && hl[8] == h0[8] && hl[0] == h0[0], "working master, website and other lines untouched");
        var hr2 = Engine.Scan(Engine.BuildContext(hg)).First(r => r.Id == "hosts");
        Check(hr2.Status == FixStatus.Ok, "rescan: OK (" + hr2.Summary + ")");
        Check(!Engine.UndoNeedsAdmin(hg), "undo needs no admin when hosts is writable");
        foreach (var l in Engine.UndoLast(hg)) Console.WriteLine("  undo: " + l);
        Check(File.ReadAllText(hosts) == hostsText, "undo put the hosts file back byte for byte");

        // Backup master: the server list is down (no DNS here), 127.0.0.9 is dead, 127.0.0.2 answers.
        string plain = "# Copyright\r\n127.0.0.1 localhost\r\n";
        File.WriteAllText(hosts, plain);
        var bc = Engine.BuildContext(hg); var br = Engine.Scan(bc).First(r => r.Id == "hostsadd");
        Console.WriteLine("  backup row: " + br.Summary);
        Check(br.Status == FixStatus.Fix && !br.DefaultOn && bc.BackupIp == "127.0.0.2", "list down: backup row offered, unticked, picks the backup that answers");
        Engine.Apply(bc, new List<string> { "hostsadd" }, null);
        string added = File.ReadAllText(hosts);
        Console.WriteLine("  hosts now:\n" + added);
        Check(added.StartsWith(plain) && added.EndsWith("\r\n") && added.Split(new[] { "\r\n" }, StringSplitOptions.None).Count(l => l.StartsWith("127.0.0.2 tribesv.") && l.Contains(Engine.BackupTag)) == 6, "6 tagged backup lines added, rest kept, ends with a line break");
        var bc2 = Engine.BuildContext(hg); var bs2 = Engine.Scan(bc2);
        Check(bs2.First(r => r.Id == "hosts").Status == FixStatus.Ok, "stale check leaves the working backup lines alone");
        Check(bs2.First(r => r.Id == "hostsadd").Status == FixStatus.Fix && bs2.First(r => r.Id == "hostsadd").Summary.Contains("take them out"), "backup row now offers to take them out");
        Engine.Apply(bc2, new List<string> { "hostsadd" }, null);
        Check(File.ReadAllText(hosts) == plain, "taking them out leaves the hosts file as it was");
        // Backup that stops answering gets turned off by the stale check.
        Engine.Apply(Engine.BuildContext(hg), new List<string> { "hostsadd" }, null);
        listener.Stop();
        var bc3 = Engine.BuildContext(hg); var bs3 = Engine.Scan(bc3);
        Check(bs3.First(r => r.Id == "hosts").Status == FixStatus.Fix, "dead backup lines flagged by the stale check");
        Engine.Apply(bc3, new List<string> { "hosts", "hostsadd" }, null);
        Check(!File.ReadAllText(hosts).Split(new[] { "\r\n" }, StringSplitOptions.None).Any(l => l.StartsWith("127.0.0.2")), "both ticked together: no live dead lines left");
        foreach (var l in Engine.UndoLast(hg)) Console.WriteLine("  undo: " + l);
        Check(File.ReadAllText(hosts).Split(new[] { "\r\n" }, StringSplitOptions.None).Count(l => l.StartsWith("127.0.0.2")) == 6, "undo of that run puts the 6 lines back");
        // Server list answering: no backup offered.
        listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Parse("127.0.0.3"), 28910); listener.Start();
        File.WriteAllText(hosts, plain);
        File.AppendAllText("/etc/hosts", "127.0.0.3 tribesv.ms15.tribesv.org #tvtest\n");
        var bs4 = Engine.Scan(Engine.BuildContext(hg)).First(r => r.Id == "hostsadd");
        Check(bs4.Status == FixStatus.Ok, "server list answering: nothing offered (" + bs4.Summary + ")");
        File.WriteAllLines("/etc/hosts", File.ReadAllLines("/etc/hosts").Where(l => !l.Contains("#tvtest")));
        listener.Stop();
        File.WriteAllText(hosts, "127.0.0.2 tribesv.ms15.tribesv.org\r\n");
        Check(Engine.Scan(Engine.BuildContext(hg)).First(r => r.Id == "hosts").Status == FixStatus.Fix, "master that stops answering gets flagged");
        File.WriteAllText(hosts, "# nothing\r\n");
        Check(Engine.Scan(Engine.BuildContext(hg)).First(r => r.Id == "hosts").Summary.Contains("normal"), "plain hosts file is OK");

        // ---------------- bring stuff over from another install
        string fresh = root + "/Games/Tribes Vengeance Fresh", oldi = root + "/Games/Tribes Vengeance Old";
        foreach (string gg in new[] { fresh, oldi })
        {
            W(gg + "/Program/Bin/TV_CD_DVD.exe", "fake exe");
            File.Copy(Path.Combine(real, "TV_CD_DVD.ini"), gg + "/Program/Bin/TV_CD_DVD.ini");
            W(gg + "/Content/Maps/MP-Stock.tvm", "stock map");
            W(gg + "/Content/System/TribesHUD.ini", gg == fresh ? "stock hud" : "my hud layout");
        }
        W(oldi + "/Content/Maps/MP-BEML7-Faith.tvm", new string('f', 30000));
        W(oldi + "/Content/Maps/MP-VM-Isle.tvm", "isle");
        W(oldi + "/Content/Demos/game1.tvd", "demo1");
        W(oldi + "/Content/Sounds/TV_sounds_chompo.pkg", "softer spinfusor");
        W(oldi + "/Content/System/Profiles/James.ini", "profile");
        W(oldi + "/Content/System/WepR.ini", "weapon lines");
        W(oldi + "/Program/Bin/FlagHUD.u", "addon code");
        W(oldi + "/Program/Bin/Entry.dll", "hack"); W(oldi + "/Program/Bin/TVinjekkt.ini", "hack cfg");
        W(oldi + "/old-nofog-hack-backup/x.txt", "backup stuff");
        W(oldi + "/Program/Bin/game.log", "log");
        W(oldi + "/Program/Bin/User.ini", "old binds");
        W(oldi + "/Content/Maps/Autosave1.tvm", "autosave");
        W(oldi + "/Content/HavokData/MP-BEML7-Faith.mopp", "physics");
        W(oldi + "/Program/Bin/match1.dem", "demo2");
        W(oldi + "/Content/Classes/BaseBotsSTS.pkg", "bots");
        string sfxStock = "[Spinfusor_Fired]\r\nFlaggedSounds=(Sounds=(Sound'TV_sounds.Spinfusor_FirePlasma'),Volume=1.0)\r\n[Other]\r\nX=1\r\n";
        W(fresh + "/Content/System/SoundEffects.ini", sfxStock);
        W(oldi + "/Content/System/SoundEffects.ini", sfxStock.Replace("Sound'TV_sounds.Spinfusor", "Sound'TV_sounds_chompo.Spinfusor"));
        W(fresh + "/Content/Sounds/Weapons.pkg", "stock sounds"); W(oldi + "/Content/Sounds/Weapons.pkg", "my replaced sounds!");
        Engine.OverrideShortcuts = new List<ShortcutInfo>();   // only the two Games folders
        var fc = Engine.BuildContext(fresh); var fr = Engine.Scan(fc).First(r => r.Id == "bringover");
        Console.WriteLine("  bring row: " + fr.Summary);
        Console.WriteLine("  detail: " + fr.Detail.Replace("\r\n", "\n    "));
        Check(fr.Status == FixStatus.Fix && !fr.DefaultOn && fc.Bring.From == Path.GetFullPath(oldi), "bring-over offered (unticked) from the old install");
        var want = new[] { "Content/HavokData/MP-BEML7-Faith.mopp", "Program/Bin/match1.dem", "Content/Classes/BaseBotsSTS.pkg", "Content/Maps/MP-BEML7-Faith.tvm", "Content/Maps/MP-VM-Isle.tvm", "Content/Demos/game1.tvd", "Content/Sounds/TV_sounds_chompo.pkg", "Content/System/Profiles/James.ini", "Content/System/WepR.ini" };
        Check(fc.Bring.Files.Count == want.Length && want.All(w => fc.Bring.Files.ContainsKey(w)), "exactly the player's files are picked (" + string.Join(", ", fc.Bring.Files.Keys) + ")");
        Check(fc.Bring.Differ.Contains("Content/System/TribesHUD.ini") && fc.Bring.Differ.Any(x => x.StartsWith("Program/Bin/User.ini")) && fc.Bring.CodeLeft.Contains("Program/Bin/FlagHUD.u"), "different HUD ini, old User.ini and add-on .u are listed, not copied");
        Check(fc.Bring.Hookups.Count == 1 && fc.Bring.Hookups[0].Contains("[Spinfusor_Fired]") && fc.Bring.Hookups[0].Contains("TV_sounds_chompo.Spinfusor_FirePlasma") && fc.Bring.Hookups[0].StartsWith("Content\\System\\SoundEffects.ini"), "the line that switches the sound pack on is shown with file and section");
        Check(fr.Detail.Contains("TO SWITCH ON") && fr.Summary.Contains("1 settings line"), "row tells the player to copy it");
        Check(fc.Bring.Changed.Contains("Content/Sounds/Weapons.pkg") && !fc.Bring.Files.ContainsKey("Content/Maps/Autosave1.tvm"), "replaced pack listed, autosave skipped");
        var fres = Engine.Apply(fc, new List<string> { "bringover" }, s2 => Console.WriteLine("  progress: " + s2));
        foreach (var l in fres.Log) Console.WriteLine("  log: " + l);
        Check(want.All(w => File.Exists(fresh + "/" + w)) && R(fresh + "/Content/Sounds/TV_sounds_chompo.pkg") == "softer spinfusor", "files brought over");
        Check(R(fresh + "/Content/System/TribesHUD.ini") == "stock hud" && !File.Exists(fresh + "/Program/Bin/FlagHUD.u") && !File.Exists(fresh + "/Program/Bin/Entry.dll") && !File.Exists(fresh + "/Program/Bin/TVinjekkt.ini") && !Directory.Exists(fresh + "/old-nofog-hack-backup"), "nothing overwritten; no code, hack or backup files");
        Check(File.Exists(oldi + "/Content/Maps/MP-BEML7-Faith.tvm") && File.Exists(oldi + "/Program/Bin/FlagHUD.u"), "other install unchanged");
        Check(Engine.Scan(Engine.BuildContext(fresh)).First(r => r.Id == "bringover").Status == FixStatus.Ok, "rescan: nothing left to bring");
        var fu = Engine.UndoLast(fresh); foreach (var l in fu) Console.WriteLine("  undo: " + l);
        Check(!want.Any(w => File.Exists(fresh + "/" + w)) && File.Exists(fresh + "/Content/Maps/MP-Stock.tvm"), "undo moved the brought files out, kept the install's own");

        Console.WriteLine(fails == 0 ? "ALL PASSED" : fails + " FAILED");
        return fails;
    }
}
