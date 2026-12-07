"""Run on the Pi against the disposable backend fixture, never production data."""
import io
import json
import re
import shutil
import statistics
import time
import urllib.error
import urllib.parse
import urllib.request
import zipfile
from pathlib import Path

BASE = "http://127.0.0.1:18080"
ROOT = Path("/tmp/collector-backend-tests")
assert ROOT.is_dir() and (ROOT / "data/master_vault").is_dir()
report = {}


def request(path, body=None, raw=False):
    req = urllib.request.Request(BASE + path, data=None if body is None else json.dumps(body).encode(),
                                 headers={"Content-Type": "application/json"})
    with urllib.request.urlopen(req, timeout=120) as response:
        data = response.read()
        return (data, dict(response.headers)) if raw else json.loads(data)


def until(predicate, seconds=15):
    deadline = time.monotonic() + seconds
    while time.monotonic() < deadline:
        value = predicate()
        if value:
            return value
        time.sleep(.15)
    raise AssertionError("Timed out waiting for fixture state")


def prebuild(species, mode="HighestHonor"):
    started = request("/api/templates/prebuild", {"startSpecies": species, "endSpecies": species, "honorMode": mode})
    state = until(lambda: (s if not s["running"] else None)
                  if (s := request("/api/templates")["prebuild"]) else None, seconds=120)
    assert state["failed"] == 0, state
    assert state["current"] == state["total"] == started["total"], state
    return state


t0 = time.perf_counter()
initial = request("/api/vault?limit=1")
report["coldIndexMs"] = round((time.perf_counter() - t0) * 1000, 2)
before = request("/api/vault/index")
timings = []
for query in ("", "?q=Indeedee", "?q=" + urllib.parse.quote("爱管侍"), "?gen=8&shiny=1", "?ball=Cherish", "?limit=10&offset=100") * 3:
    t0 = time.perf_counter()
    response = request("/api/vault" + query)
    timings.append((time.perf_counter() - t0) * 1000)
    assert response["totalVaultFiles"] == initial["totalVaultFiles"]
after = request("/api/vault/index")
assert before["parsedFiles"] == after["parsedFiles"], (before, after)
report["queries"] = {"count": len(timings), "medianMs": round(statistics.median(timings), 2),
                     "maxMs": round(max(timings), 2), "binaryParsesAdded": 0, "entries": after["entries"]}
print("Query index:", report["queries"], flush=True)

vault = ROOT / "data/master_vault"
original = request("/api/vault?q=Indeedee&limit=1")["items"][0]
testfile = vault / "fixture-index-watch.pk8"
renamed = vault / "fixture-index-renamed.pk8"
try:
    shutil.copyfile(vault / original["fileName"], testfile)
    until(lambda: request("/api/vault?q=fixture-index-watch")["totalMatched"] == 1)
    other = request("/api/vault?q=Gengar&limit=1")["items"][0]
    shutil.copyfile(vault / other["fileName"], testfile)
    until(lambda: request("/api/vault?q=fixture-index-watch")["items"][0]["species"] == 94)
    testfile.rename(renamed)
    until(lambda: request("/api/vault?q=fixture-index-renamed")["totalMatched"] == 1
          and request("/api/vault?q=fixture-index-watch")["totalMatched"] == 0)
    renamed.unlink()
    until(lambda: request("/api/vault/index")["entries"] == initial["totalVaultFiles"])
finally:
    testfile.unlink(missing_ok=True)
    renamed.unlink(missing_ok=True)
report["watcher"] = "create/update/rename/delete passed"
rows = request("/api/vault?q=Indeedee&shiny=1&limit=500")["items"]
data, _ = request("/api/vault/download-zip?q=Indeedee&shiny=1", raw=True)
with zipfile.ZipFile(io.BytesIO(data)) as archive:
    assert len(archive.namelist()) == len(rows)
    for row in rows:
        name = next(n for n in archive.namelist() if n.endswith(row["fileName"]))
        assert archive.read(name) == (vault / row["fileName"]).read_bytes()
report["filteredZip"] = len(rows)

plan = request("/api/templates/prebuild", {"dryRun": True})
assert (plan["variants"], plan["total"]) == (1393, 2786), (plan["variants"], plan["total"])
shiny = request("/api/templates/prebuild", {"dryRun": True, "honorMode": "ForceShiny"})
assert shiny["total"] == 1393
for species, expected in ((876, 2), (869, 63)):
    partial = request("/api/templates/prebuild", {"dryRun": True, "startSpecies": species, "endSpecies": species})
    assert partial["variants"] == expected, partial
for invalid in ({"startSpecies": 0}, {"endSpecies": 1026}, {"startSpecies": 10, "endSpecies": 1}):
    try:
        request("/api/templates/prebuild", invalid)
        raise AssertionError("Invalid range accepted")
    except urllib.error.HTTPError as error:
        assert error.code == 400
report["plan"] = {"variants": plan["variants"], "states": plan["total"], "shinyStates": shiny["total"]}
report["indeedeePrebuild"] = prebuild(876)
report["unavailableShiny"] = prebuild(494, "ForceShiny")
assert report["unavailableShiny"]["unavailable"] == 1
print("Prebuild:", report["plan"], flush=True)

# Native-only source is removed from this disposable wwwroot to exercise ZIP repair.
manifest = json.loads((ROOT / "wwwroot/library/form-index.json").read_text())
native = next(s for s in manifest["items"] if s["species"] == 172 and s["container"] == "PK4")
native_path = ROOT / "wwwroot" / native["url"].lstrip("/")
native_path.unlink(missing_ok=True)
(ROOT / "data/form_vault" / native["fileName"]).unlink(missing_ok=True)
report["nativePrebuild"] = prebuild(172)
assert native_path.is_file()
assert (ROOT / "data/form_vault" / native["fileName"]).is_file()
report["decoratedPrebuild"] = prebuild(869)
report["decoratedSecondRun"] = prebuild(869)
assert report["decoratedSecondRun"]["created"] == 0

names = []
for gender, form in (("M", "00"), ("F", "01"), ("F", "01")):
    data, headers = request("/api/generate", {"text": f"Indeedee{'-F' if gender == 'F' else ''} ({gender})\nLevel: 100\nShiny: No", "forceContainer": "PK8"}, raw=True)
    name = re.search(r"filename=([^;]+)", headers["Content-Disposition"]).group(1).strip('"')
    assert f"_Form{form}_{gender}_PK8_" in name, name
    assert re.search(r"_[0-9a-f]{32}\.pk8$", name), name
    assert (ROOT / "exports" / name).read_bytes() == data
    names.append(name)
data, _ = request("/api/generate", {"text": "Indeedee-F (F)\nShiny: No\n\nIndeedee-F (F)\nShiny: No", "forceContainer": "PK8"}, raw=True)
with zipfile.ZipFile(io.BytesIO(data)) as archive:
    assert len(set(archive.namelist())) == 2
    names.extend(archive.namelist())
assert len(set(names)) == 5
report["uniqueExports"] = names
report["finalIndex"] = request("/api/vault/index")
report["passed"] = True
(ROOT / "verification.json").write_text(json.dumps(report, ensure_ascii=False, indent=2))
print(json.dumps(report, ensure_ascii=False, indent=2), flush=True)
