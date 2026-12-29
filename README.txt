Tribes: Vengeance Checkup 1.9
=============================

One program that looks at the Tribes: Vengeance already installed on your PC,
checks it against the settings our community plays with, and shows every item
as OK or NEEDS FIXING. Tick what you want, press "Fix selected". Everything it
changes gets backed up first, and there's an Undo button.

It's a normal Windows program: no PowerShell, no scripts, and it doesn't run as
administrator. It only asks Windows for admin when a fix you ticked has to
write into a folder Windows protects (a game left inside Program Files), and
then it tells you why first. The full source code is in the "source" folder.

How to use it
1. Close Tribes if it's open.
2. Unzip this folder anywhere and double-click "Tribes Vengeance Checkup.exe".
   If Windows says "Windows protected your PC": click "More info", then
   "Run anyway". That's SmartScreen being careful with a new program that
   isn't signed by a paid certificate yet. It goes away as more people run it.
3. It finds your game by itself. If Tribes is installed more than once, it
   stops and asks which copy you play, showing each folder, when it last ran,
   and the shortcuts that start it. Nothing is picked for you. If it can't
   find the game, use "Browse..." and pick the game's main folder.
4. Orange NEEDS FIXING rows are ticked for you. CHECK THIS rows are optional
   and left unticked. Untick anything you want left alone. "What is this?"
   on any row explains it and shows exactly what it found on your PC.
5. Press "Fix selected". It backs up, fixes, and shows what it did.
6. Play from the "Tribes Vengeance (fixed)" shortcut it puts on your desktop.

What it checks and can fix (all on YOUR side, the client)
- Game installed under Program Files on Windows 10/11, where Windows stops old
  games saving. It offers to copy the game to C:\Games\Tribes Vengeance, where
  it can save (or "Tribes Vengeance 2" if another copy is already there).
  Your original install is left exactly as it is. Everything in the game
  folder comes along (custom HUD, weapon-position scripts, maps, mods), plus
  any newer settings Windows was keeping in its hidden VirtualStore folder,
  and the new shortcut gets the same options as the one you use now
  (including its Start-in folder and "Run as administrator" tick). The
  game's Windows compatibility settings come along to the copy too.
  The new shortcut is "Tribes Vengeance (fixed)" on your desktop. Shortcuts
  you already had are NOT changed, so they still start the old copy in
  Program Files: the message at the end lists them. Your original install
  stays where it was; once you're sure the copy works, you can delete that
  folder to free the space (delete the folder rather than running the
  uninstaller, which may remove Windows settings the copy still uses).
  Running the Checkup again on the original won't make a second copy.
- The community network settings: internet/LAN speed 100000, client rate and
  internet client rate 100000, server tick 100, dynamic net speed off.
  Smoother online play and much faster map and mod downloads from servers.
  A value that's already higher is left alone.
- The "not enough video memory" warning turned off.
- Menu clicks landing a few pixels above the arrow tip. The arrow picture
  has an empty top row, so it moves the click point down one row
  (Content\System\GuiBase.ini). Only the stock setting is changed; a value
  you set yourself stays.
- Demo recordings at your full frame rate. The game's recorder (demorec)
  writes at most 60 frames a second, which at 90 fps works out as every
  second frame, so fast players look choppy in a demo. This raises the limit
  to 200 (NetServerMaxTickRate under [Engine.DemoRecDriver]). Only new demos
  change, and their files get about twice as big. A higher value is left alone.
- Frame rate safety. Tribes' physics break above about 200 fps. The game can
  only cap itself at 90 (its default, safe) or not at all; it can't stop at
  200 by itself. If yours is uncapped the row says CHECK THIS: leave it if you
  already cap at 200 in the NVIDIA Control Panel (Max Frame Rate) or RivaTuner,
  otherwise tick it to put the 90 cap back. "What is this?" has the 200 steps.
- CacheSizeMegs lowered to a safe 256, only if it's high enough to crash.
- A sensible resolution if the game's on an old or wrong one (on a 4K screen it
  suggests half size, where the HUD is readable). A modern one you picked stays.
- Read-only marks on settings files cleared, so the game can save.
- Old "pretend to be Windows XP" compatibility modes removed from the game, and
  the high-DPI option set (the one Windows otherwise adds with a popup mid-game).
- A desktop shortcut with -norunaway (stops the runaway loop crash) and
  -console. It copies EVERY option from the shortcut you already use, like
  -exec=WepR.INI for your weapon positions, and only adds what's missing.
  Your own shortcut isn't touched. If it already has both, nothing to do.
- Settings and saves Windows hid in its VirtualStore folder brought back.
- Your stuff from another install (optional, never ticked for you). With a
  fresh install next to an old one, it copies over everything the old one
  has and the new one doesn't: extra maps, demos, sound packs, skin packs,
  profiles, HUD layouts and scripts. It never overwrites a file, never
  copies code packages (.u/.dll, which can get you kicked with "Corrupt Game
  Files"), and only lists settings files and packs that differ, so you can
  copy what you want by hand. Undo moves the copied files back out.
  (Moving out of Program Files already brings everything along.)
- Striker's old no-fog hack (Program\Bin\Entry.dll, plus TVinjekkt.exe and
  Tribes3dll.exe). It puts "anon"/"admin" text in the corner and a little
  arrow in the middle of the screen. Fog is now done by the servers' NoFog
  mod, so it offers to move those files into its backup folder (Undo puts
  them back). Fog lines in your own scripts like WepR.ini aren't touched.
- Server browser freezes from old lines in Windows' hosts file. Lines left
  from a master-server test or the OpenSpy days can send the server list
  to an address where nothing answers (like 127.0.0.1), and then the game
  freezes for a couple of seconds every time the list refreshes. It tries
  each address and turns off (puts # in front of) only the dead ones.
- Backup master server (optional, never ticked for you). Only offered while
  the normal server list isn't answering: it adds hosts-file lines that
  send the list to a backup master that answers (James's by default). To
  try other masters first, put their names or addresses in
  backup-masters.txt next to this program, one per line. Once the lines
  are in, the same row offers to take them out again.
  Both hosts-file fixes need admin, back up the hosts file, and Undo puts
  it back.
- Mouse acceleration (Windows "Enhance pointer precision"). Tribes has no
  in-game mouse accel setting, so this is the one that actually messes with
  your aim. Left UNTICKED because it's a Windows setting for your whole PC,
  not just Tribes. Backed up and undoable like everything else.

What it does NOT do
- Install mods. The lag fix, move rate, no-fog, buckler and the rest are
  server-side: your game downloads them when you join a server running them.
- Touch your CD key, your antivirus, or anything outside the game except the
  game's compatibility entry, the shortcut, the Tribes master-server lines
  in the hosts file, and mouse accel if you tick it.
- Delete anything. Undo puts back the files it changed; a copied game stays.
  Backups live in the game's tv-checkup-backup folder.

Checking the program yourself
- The exe's SHA-256 is:
  ab1c9a0138567a9825c99019d8ed01d671d843fd35554c844bd380ce9566182b
  (In PowerShell: Get-FileHash "Tribes Vengeance Checkup.exe")
- Right-click the exe > Properties > Details shows its name and version.
- "source" has every line of it. To build your own copy from that source with
  the C# compiler that already comes with Windows, double-click
  source\build.bat. Your build works the same, but its hash will differ.

What changed in 1.9
- New: demos record every frame instead of every second one, so new
  recordings play back as smooth as the match looked.

What changed in 1.8
- Bring-over now shows the exact settings lines that switch on your
  sound and skin packs (file, [section] and line), so you can copy them in.
- Bring-over also counts map physics files (HavokData), demos saved in
  Program\Bin and map support packs (like the bot pack 5 bot maps need).

What changed in 1.7
- New: bring maps, demos, sound packs, skins, profiles and scripts over
  from another install.
- Finds more installs: any "Tribes Vengeance..." folder in C:\Games,
  D:\Games, C:\ or D:\.

What changed in 1.6
- New: finds Striker's old no-fog hack (Entry.dll and its injectors) and
  moves it into the backup folder.

What changed in 1.5
- After moving out of Program Files, the end message starts with where the
  fixed copy is and the new desktop shortcut ("Show the new shortcut"
  button), lists your own shortcuts that still start the old copy, and
  reminds you the original install is still there and can be deleted for
  space once the copy works.
- Checking the original again after a move points you to the copy instead
  of offering a second copy.
- The copy keeps any Windows compatibility settings already recorded for its
  folder and adds the original's on top (1.3/1.4 skipped the original's if
  Windows already had an entry for the new folder).

What changed in 1.4
- New: finds hosts-file lines that make the server browser freeze and turns
  them off.
- New: optional backup master server for when the server list is down.

What changed in 1.3
- New fix: menu clicks land on the arrow tip instead of a few pixels above.
- Moving out of Program Files now also gives the copy your Windows
  compatibility settings (like "Run this program as an administrator"),
  which Windows keeps per folder, so the copy behaves like the original.
- The new shortcut keeps your own shortcut's Start-in folder and its
  "Run as administrator" tick, not just its options.
- If the copy fails, the message says why (robocopy's own words).
- Undo works newest change first, so a setting changed twice in one run
  goes back to what it was before the run.

What changed in 1.2
- With more than one install it asks you which one to check instead of
  picking one itself.

What changed in 1.1
- Keeps every option from your own game shortcut (1.0 kept only -exec=, and
  only when it found the script in the copy it was fixing).
- Moving out of Program Files brings your VirtualStore settings along.

Needs Windows 10 or 11 (or older Windows with .NET Framework 4.8 installed).
