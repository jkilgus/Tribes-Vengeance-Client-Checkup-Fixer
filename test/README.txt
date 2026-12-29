Engine test for the Checkup, run on Linux under Mono (no Windows needed).
  apt-get install mono-runtime mono-mcs libmono-system-windows-forms4.0-cil libgdiplus
  mkdir bin && cp fake-robocopy.exe bin/robocopy.exe && chmod +x bin/robocopy.exe
  cp "<built>/Tribes Vengeance Checkup.exe" .
  mcs -r:"Tribes Vengeance Checkup.exe" -r:System.Core.dll -out:Test.exe Test.cs
  PATH=$PWD/bin:$PATH mono Test.exe <dir with real TV_CD_DVD.ini, User.ini, Default.ini, TribesGUIState.ini> <real GuiBase.ini>
Real ini files: tar -xJf cloud-test/tv-test-server.tar.xz --wildcards '*/Program/Bin/*.ini' '*/Content/System/GuiBase.ini'
Runs as root: one case appends then removes a "#tvtest" line in /etc/hosts. Mono can't make Windows shortcuts (expected FAIL line in the log).
