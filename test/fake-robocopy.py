#!/usr/bin/env python3
# Fake robocopy for tests: robocopy "src" "dst" /E ... [/XD "dir"]
import sys, os, shutil, stat
a = sys.argv[1:]; src, dst = a[0], a[1]
xd = a[a.index('/XD')+1] if '/XD' in a else None
if os.environ.get('FAKE_ROBOCOPY_FAIL'):
    print("   ERROR 32 (0x00000020) Copying File x\n The process cannot access the file because it is being used by another process."); sys.exit(8)
for root, dirs, files in os.walk(src):
    if xd and os.path.abspath(root).startswith(os.path.abspath(xd)): dirs[:] = []; continue
    rel = os.path.relpath(root, src); out = os.path.join(dst, rel); os.makedirs(out, exist_ok=True)
    for f in files:
        d = os.path.join(out, f); shutil.copy2(os.path.join(root, f), d); os.chmod(d, os.stat(d).st_mode | stat.S_IWUSR)
sys.exit(1)
