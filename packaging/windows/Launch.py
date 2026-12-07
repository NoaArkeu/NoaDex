"""Start one bundled service detached from the launcher console, with closed inherited handles."""
import json
import os
import subprocess
import sys
from pathlib import Path

root = Path(__file__).resolve().parent
kind, stamp = sys.argv[1:3]
assert kind in ("web", "lan") and all(c.isdigit() or c == "-" for c in stamp)
if kind == "web":
    command = [str(root / "runtime/dotnet/dotnet.exe"), "PkGenerator.dll"]
    directory = root / "app"
else:
    command = [str(root / "runtime/python/python.exe"), "-u", "lan_service.py"]
    directory = root / "swsh-lan"
with (root / f"logs/{kind}-{stamp}.log").open("ab", buffering=0) as out, (root / f"logs/{kind}-{stamp}.error.log").open("ab", buffering=0) as error:
    child = subprocess.Popen(command, cwd=directory, env=os.environ.copy(), stdin=subprocess.DEVNULL,
        stdout=out, stderr=error, close_fds=True,
        creationflags=subprocess.DETACHED_PROCESS | subprocess.CREATE_NEW_PROCESS_GROUP)
print(child.pid)
