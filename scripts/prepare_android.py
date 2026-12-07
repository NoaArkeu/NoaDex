"""Stage Android assets from the same desktop sources; never collect live user data."""
import argparse
import hashlib
import json
import shutil
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument('--assemblies', required=True, type=Path, help='Desktop publish directory with the exact tested DLLs')
parser.add_argument('--seed', required=True, type=Path, help='Clean master-vault.zip from the Windows/offline bundle')
args = parser.parse_args()
out = ROOT / 'android/Generated'
out.mkdir(parents=True, exist_ok=True)
manifest = {'schema': 1, 'files': {}}


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


for name in ('PKHeX.Core.dll', 'PKHeX.Core.AutoMod.dll'):
    source = args.assemblies / name
    if not source.is_file():
        raise SystemExit(f'Missing {source}')
    shutil.copy2(source, out / name)
    manifest['files'][name] = digest(source)

with zipfile.ZipFile(args.seed) as archive:
    names = archive.namelist()
    if 'data/master_vault/vault_index.json' not in names:
        raise SystemExit('Seed must contain data/master_vault/vault_index.json')
    if any(not (n.startswith('data/master_vault/') or n == 'seed-manifest.json') or '..' in Path(n).parts for n in names):
        raise SystemExit('Seed contains unexpected files; do not package personal queues, exports or logs')
    seed_manifest = json.loads(archive.read('seed-manifest.json'))
    index = json.loads(archive.read('data/master_vault/vault_index.json'))
    if len(index) != seed_manifest['entries'] or len(index) != len(seed_manifest['sha256']):
        raise SystemExit('Seed index/manifest count mismatch')
    for name, expected in seed_manifest['sha256'].items():
        if hashlib.sha256(archive.read('data/master_vault/' + name)).hexdigest() != expected:
            raise SystemExit('Seed file hash mismatch: ' + name)
shutil.copy2(args.seed, out / 'master-vault.zip')
manifest['files']['master-vault.zip'] = digest(args.seed)

with zipfile.ZipFile(out / 'site.zip', 'w', zipfile.ZIP_DEFLATED) as archive:
    for path in sorted((ROOT / 'wwwroot').rglob('*')):
        if path.is_file():
            archive.write(path, path.relative_to(ROOT / 'wwwroot').as_posix())
manifest['files']['site.zip'] = digest(out / 'site.zip')

python = out / 'python'
# Generated code has no user data. Reject a path outside this known staging directory.
if python.exists():
    if python.resolve().parent != out.resolve():
        raise SystemExit('Unsafe generated path')
    shutil.rmtree(python)
python.mkdir()
shutil.copy2(ROOT / 'swsh-lan/lan_service.py', python)
for folder in ('pokeldn', 'config'):
    shutil.copytree(ROOT / 'swsh-lan' / folder, python / folder,
                    ignore=shutil.ignore_patterns('__pycache__', '*.pyc', 'vendor', '.git'))
host = (ROOT / 'swsh-lan/bin/swsh_host.py').read_text(encoding='utf-8')
needle = 'while time.time() < deadline:'
if host.count(needle) != 1 or host.count('import time\n') != 1:
    raise SystemExit('Upstream host loop changed; review the Android cancellation adapter before upgrading')
host = host.replace('import time\n', 'import time\nimport threading\nANDROID_STOP_EVENT = threading.Event()\n', 1)
host = host.replace(needle, 'while time.time() < deadline and not ANDROID_STOP_EVENT.is_set():', 1)
(python / 'swsh_host.py').write_text(host, encoding='utf-8')
manifest['hostSourceSha256'] = digest(ROOT / 'swsh-lan/bin/swsh_host.py')
manifest['hostPatch'] = 'cooperative cancellation of the LAN main loop; no protocol changes'
(out / 'build-manifest.json').write_text(json.dumps(manifest, indent=2) + '\n', encoding='utf-8')
print(json.dumps(manifest, indent=2))
