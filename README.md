# Tribes: Vengeance Checkup

One small Windows program a player runs on an installed copy of **Tribes: Vengeance**.
It checks the install against the settings the community plays with, shows every item
as OK or NEEDS FIXING, and fixes what you tick, with a backup and an Undo button.

- Plain WinForms `.exe` on .NET Framework 4.8 (built into Windows 10 and 11). No PowerShell, no scripts.
- Starts without admin rights and only asks for admin when a ticked fix has to write
  into a protected folder (a game left under Program Files).
- Client-side only. Server mods download by themselves when you join a server; for hosting,
  see [Tribes Server Host](https://github.com/jkilgus/Tribes-Vengeance-Auto-Server-Setup).

The player instructions and the full list of checks are in [README.txt](README.txt),
which is the same file that ships in the download.

## Download

Grab the zip from [Releases](../../releases), unzip anywhere, run
`Tribes Vengeance Checkup.exe`. The exe isn't code-signed yet, so Windows SmartScreen
may say "Windows protected your PC": click **More info**, then **Run anyway**.

## Building

### On Windows (nothing to install)

Double-click `build.bat`. It uses the C# compiler that ships with Windows
(`%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe`) and drops
`Tribes Vengeance Checkup.exe` next to it. That compiler only speaks C# 5,
so keep the code C# 5 (no `$"..."`, `?.`, `nameof`, expression-bodied members).

### On Linux or macOS (release build)

The release exe is built with the Roslyn compiler that comes inside PowerShell 7,
against Microsoft's .NET Framework 4.8 reference assemblies:

```sh
tools/get-refs.sh          # downloads the reference assemblies into ref-net48/
pwsh -NoProfile -File tools/build.ps1 \
  -Sources "src/*.cs,TvStyle.cs" -Out "Tribes Vengeance Checkup.exe" \
  -RefDir ref-net48 -Manifest app.manifest -Icon app.ico
```

`tools/ExeBuilder.cs` embeds the manifest, the icon and a version resource taken from
the `[Assembly*]` attributes in `src/Program.cs`. Bump the version there for a release.

Quick C# 5 check without Windows: `mcs -langversion:5 -target:winexe -r:System.Windows.Forms.dll -r:System.Drawing.dll -r:System.Core.dll -out:/tmp/check.exe src/*.cs TvStyle.cs`

### Tests

`test/` holds an engine test that runs under Mono on Linux with a fake robocopy.
See [test/README.txt](test/README.txt) (rename `test/fake-robocopy.py` to `robocopy.exe` on the PATH, as it says).

## Layout

| Path | What it is |
|---|---|
| `src/Program.cs` | start-up, command-line modes (`--game`, `--apply`, `--undo`), version |
| `src/Engine.cs` | every check and fix, backup and undo |
| `src/Platform.cs` | Windows bits: shortcuts, registry, elevation, hosts file |
| `src/Ini.cs` | the game's ini reader/writer |
| `src/MainForm.cs` | the window |
| `src/Logo.cs`, `TvStyle.cs` | icon drawing and the look shared with Tribes Server Host |
| `app.manifest` | asInvoker, Windows 10 compatibility, per-monitor DPI |
| `backup-masters.txt` | optional extra backup master servers, read next to the exe |
| `tools/` | release build (`build.ps1`, `ExeBuilder.cs`), icon maker, ref-assembly fetcher |

`TvStyle.cs` is shared with Tribes Server Host; keep the two copies the same.

## License

MIT, see [LICENSE](LICENSE). Tribes: Vengeance itself is not included and belongs to its owners.
