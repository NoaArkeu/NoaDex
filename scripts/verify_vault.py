#!/usr/bin/env python3
"""Read-only verification script for pkhex-alm-collector master vault and API."""

import argparse
import json
import os
import re
import sys
import urllib.parse
import urllib.request
from pathlib import Path

FILENAME_RE = re.compile(r"^(\d{4})_(\d{2})_(PK[789])_(.+)\.pk[789]$", re.IGNORECASE)


def fetch_json(url: str, method: str = "GET", timeout: int = 120) -> dict:
    req = urllib.request.Request(url, method=method)
    with urllib.request.urlopen(req, timeout=timeout) as resp:
        return json.loads(resp.read().decode("utf-8"))


def verify_disk_vault(vault_dir: Path) -> list[str]:
    errors: list[str] = []
    if not vault_dir.is_dir():
        return [f"Vault directory not found: {vault_dir}"]

    pk_files: dict[str, int] = {}
    leftovers: list[str] = []
    for entry in sorted(vault_dir.iterdir()):
        if entry.name == "vault_index.json":
            continue
        if entry.suffix.lower() in {".bak", ".tmp"} or ".bak." in entry.name:
            leftovers.append(entry.name)
            continue
        m = FILENAME_RE.match(entry.name)
        if not m:
            errors.append(f"Unexpected non-vault file: {entry.name}")
            continue
        pk_files[entry.name] = int(m.group(1))

    if leftovers:
        errors.append(f"Leftover temp/bak files in vault: {leftovers}")

    index_path = vault_dir / "vault_index.json"
    if not index_path.is_file():
        errors.append("Missing vault_index.json")
    else:
        index_items = json.loads(index_path.read_text(encoding="utf-8"))
        indexed_files = set()
        for item in index_items:
            fname = item.get("FileName", "")
            sp = int(item.get("Species", 0))
            indexed_files.add(fname)
            if fname not in pk_files:
                errors.append(f"Indexed file missing on disk: {fname}")
            elif pk_files[fname] != sp:
                errors.append(f"Species mismatch in index vs filename: {fname} (index={sp})")
        orphan = set(pk_files.keys()) - indexed_files
        if orphan:
            errors.append(f"Orphan .pk* files not in vault_index.json ({len(orphan)}): {sorted(orphan)[:10]}")

    covered = set(pk_files.values())
    missing = [i for i in range(1, 1026) if i not in covered]
    print(f"[DISK] Vault files: {len(pk_files)} | Unique species (1..1025): {len(covered & set(range(1, 1026)))}/1025 | Missing: {len(missing)}")
    if missing:
        errors.append(f"Missing species on disk ({len(missing)}): {missing}")
    return errors


def verify_api_vault(base_url: str, run_audit: bool) -> list[str]:
    errors: list[str] = []
    health = fetch_json(f"{base_url}/api/health")
    if health.get("status") != "healthy":
        errors.append(f"/api/health unhealthy: {health}")
    print(f"[API] /api/health: status={health.get('status')} vaultCount={health.get('vaultCount')}")

    api_species: set[int] = set()
    parse_errors: list[str] = []
    mismatches: list[str] = []
    offset = 0
    limit = 500
    total_matched = None

    while total_matched is None or offset < total_matched:
        page = fetch_json(f"{base_url}/api/vault?limit={limit}&offset={offset}")
        total_matched = int(page.get("totalMatched", 0))
        items = page.get("items", [])
        if not items:
            break
        for it in items:
            fname = it.get("fileName", "")
            sp = int(it.get("species", 0))
            if it.get("parseError") or sp == 0:
                parse_errors.append(fname)
                continue
            api_species.add(sp)
            m = FILENAME_RE.match(fname)
            if m and int(m.group(1)) != sp:
                mismatches.append(f"{fname} (parsed={sp})")
        offset += len(items)

    missing_api = [i for i in range(1, 1026) if i not in api_species]
    print(f"[API] /api/vault items={total_matched} | Unique species: {len(api_species & set(range(1, 1026)))}/1025 | ParseErrors={len(parse_errors)} | Mismatches={len(mismatches)}")
    if parse_errors:
        errors.append(f"API parse errors: {parse_errors[:10]}")
    if mismatches:
        errors.append(f"API filename/species mismatches: {mismatches[:10]}")
    if missing_api:
        errors.append(f"Missing species in API ({len(missing_api)}): {missing_api}")

    if run_audit:
        selftest = fetch_json(f"{base_url}/api/selftest", timeout=180)
        print(f"[API] /api/selftest: allPassed={selftest.get('allPassed')} cases={len(selftest.get('results', []))}")
        if not selftest.get("allPassed"):
            errors.append(f"/api/selftest failed: {selftest}")

        audit = fetch_json(f"{base_url}/api/audit", method="POST", timeout=240)
        print(f"[API] /api/audit: {audit.get('passed')}/{audit.get('total')} ({audit.get('passRate')}) in {audit.get('elapsedMs')}ms")
        if audit.get("failed", 1) != 0:
            errors.append(f"/api/audit failures: {audit.get('failures')}")

    return errors


def main() -> int:
    parser = argparse.ArgumentParser(description="Read-only check for pkhex-alm-collector vault and API.")
    parser.add_argument("--base-url", default="http://127.0.0.1:8082", help="Service base URL")
    parser.add_argument("--vault-dir", default="/opt/docker/pkhex-alm/data/master_vault", help="Runtime master_vault directory")
    parser.add_argument("--audit", action="store_true", help="Also execute /api/selftest and /api/audit")
    args = parser.parse_args()

    errors: list[str] = []
    errors.extend(verify_disk_vault(Path(args.vault_dir)))
    errors.extend(verify_api_vault(args.base_url.rstrip("/"), args.audit))

    if errors:
        print("\n[FAIL] Verification errors:")
        for e in errors:
            print(" -", e)
        return 1

    print("\n[PASS] All read-only vault and API checks passed!")
    return 0


if __name__ == "__main__":
    sys.exit(main())
