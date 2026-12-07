"""Read-only project footprint; separate physical allocation from apparent file sizes."""
import json
import subprocess
from pathlib import Path

roots = ["/home/pi/pkhex-alm-collector", "/opt/docker/pkhex-alm/data", "/opt/docker/pkhex-alm/exports"]
report = {"units": "GB=10^9 bytes; GiB=2^30 bytes", "directories": []}
for root in roots:
    output = subprocess.check_output(["sudo", "-n", "du", "-x", "-B1", "--max-depth=1", root], text=True)
    rows = []
    for line in output.splitlines():
        size, path = line.split("\t", 1)
        rows.append({"path": path, "bytes": int(size), "GB": round(int(size)/1e9, 6), "MiB": round(int(size)/2**20, 2)})
    apparent = int(subprocess.check_output(["sudo", "-n", "du", "-sx", "--apparent-size", "-B1", root], text=True).split()[0])
    report["directories"].append({"root": root, "allocatedBytes": rows[-1]["bytes"], "apparentBytes": apparent, "rows": rows})
report["totalAllocatedBytes"] = sum(r["allocatedBytes"] for r in report["directories"])
report["totalGB"] = round(report["totalAllocatedBytes"]/1e9, 6)
report["totalGiB"] = round(report["totalAllocatedBytes"]/2**30, 6)
report["dockerLogBytes"] = {}
for container in ["pkhex-alm", "swsh-lan"]:
    path = subprocess.check_output(["docker", "inspect", container, "--format", "{{.LogPath}}"], text=True).strip()
    if path:
        report["dockerLogBytes"][container] = int(subprocess.check_output(["sudo", "-n", "du", "-B1", path], text=True).split()[0])
report["testBuildTemporaryDirectories"] = []
for root in ["/tmp/collector-backend-20261207", "/tmp/collector-backend-tests", "/tmp/collector-library", "/tmp/collector-release-110"]:
    if Path(root).is_dir():
        size = int(subprocess.check_output(["sudo", "-n", "du", "-sx", "-B1", root], text=True).split()[0])
        report["testBuildTemporaryDirectories"].append({"path": root, "bytes": size, "GB": round(size/1e9, 6)})
report["dockerImages"] = []
for image in ["pkhex-alm-collector:dev", "swsh-lan:latest", "pkhex-sdk:dev", "mcr.microsoft.com/dotnet/sdk:10.0"]:
    info = json.loads(subprocess.check_output(["docker", "image", "inspect", image], text=True))[0]
    report["dockerImages"].append({"image": image, "bytes": info["Size"], "GB": round(info["Size"]/1e9, 6)})
report["dockerImageNote"] = "Image sizes include shared layers; do not sum them as unique disk usage. docker system df -v shows shared/unique sizes."
print(json.dumps(report, ensure_ascii=False, indent=2))
