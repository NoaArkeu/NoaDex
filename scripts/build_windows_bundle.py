"""Assemble an offline Windows package from audited inputs; never reads live personal state.

Inputs: git source tree, published platform-neutral app DLLs, a clean master-vault ZIP,
official .NET/Python ZIPs, and a resolved Windows Python site-packages directory.
"""
import argparse
import hashlib
import json
import shutil
import zipfile
from pathlib import Path

parser = argparse.ArgumentParser()
for name in ["source", "published", "seed", "dotnet_zip", "python_zip", "site_packages", "output"]:
    parser.add_argument("--" + name.replace("_", "-"), type=Path, required=True)
parser.add_argument("--runtime-sha512", required=True)
args = parser.parse_args()
root = args.output.resolve()
if root.exists():
    raise SystemExit("Output must be a new directory; existing bundles are never overwritten.")
if hashlib.sha512(args.dotnet_zip.read_bytes()).hexdigest() != args.runtime_sha512:
    raise SystemExit("Official .NET download SHA512 mismatch")


def extract(archive, target):
    with zipfile.ZipFile(archive) as entries:
        for entry in entries.infolist():
            child = (target / entry.filename).resolve()
            if not child.is_relative_to(target.resolve()):
                raise ValueError("Archive path escapes output")
        entries.extractall(target)


root.mkdir(parents=True)
for name in ["app", "runtime/dotnet", "runtime/python", "data/master_vault", "exports/received", "logs"]:
    (root / name).mkdir(parents=True, exist_ok=True)
extract(args.dotnet_zip, root / "runtime/dotnet")
extract(args.python_zip, root / "runtime/python")
extract(args.seed, root)
manifest = json.loads((root / "seed-manifest.json").read_text(encoding="utf-8"))
index = json.loads((root / "data/master_vault/vault_index.json").read_text(encoding="utf-8"))
assert len(index) == manifest["entries"] == len(manifest["sha256"])
for name, digest in manifest["sha256"].items():
    file = (root / "data/master_vault" / name).resolve()
    assert file.is_relative_to(root / "data/master_vault")
    assert hashlib.sha256(file.read_bytes()).hexdigest() == digest, name
for name in ["PkGenerator.dll", "PkGenerator.deps.json", "PkGenerator.runtimeconfig.json", "PKHeX.Core.dll", "PKHeX.Core.AutoMod.dll"]:
    shutil.copy2(args.published / name, root / "app" / name)
shutil.copytree(args.source / "wwwroot", root / "app/wwwroot")
shutil.copytree(args.source / "swsh-lan", root / "swsh-lan",
                ignore=shutil.ignore_patterns("__pycache__", "*.pyc", ".venv", "*.local.*"))
assert (root / "swsh-lan/bin/swsh_host.py").is_file(), "Missing essential host source"
shutil.copytree(args.site_packages, root / "runtime/python/Lib/site-packages",
                ignore=shutil.ignore_patterns("__pycache__", "*.pyc"))
(root / "runtime/python/python312._pth").write_text(
    "python312.zip\n.\nLib/site-packages\n../../swsh-lan\n../../swsh-lan/vendor/LDN\nimport site\n", encoding="utf-8")
for file in (args.source / "packaging/windows").iterdir():
    if file.is_file():
        shutil.copy2(file, root / file.name)
# PowerShell 5.1 and Windows Notepad need an explicit UTF-8 BOM for Chinese text.
readme = root / "README.txt"
readme.write_text(readme.read_text(encoding="utf-8"), encoding="utf-8-sig")
print(json.dumps({"output": str(root), "seedEntries": len(index),
    "bytes": sum(p.stat().st_size for p in root.rglob("*") if p.is_file())}, indent=2))
