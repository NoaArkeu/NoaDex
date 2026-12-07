"""Verify API behavior executed inside the Android app through adb loopback forwarding."""
import argparse
import json
import time
import urllib.error
import urllib.request
from pathlib import Path

parser = argparse.ArgumentParser()
parser.add_argument('--url', default='http://127.0.0.1:19080')
parser.add_argument('--report', type=Path, default=Path('outputs/android-runtime-verification.json'))
args = parser.parse_args()


def request(path, body=None, raw=False):
    message = urllib.request.Request(args.url + path, data=None if body is None else json.dumps(body).encode(),
        headers={'Content-Type': 'application/json'})
    with urllib.request.urlopen(message, timeout=120) as response:
        data = response.read()
        return (data, dict(response.headers)) if raw else json.loads(data)


health = request('/api/health')
assert health['platform'] == 'Android' and health['vaultCount'] >= 3293
report = {'health': health, 'tests': []}
audit = request('/api/vault/sample-audit', {'count': 24, 'seed': 1153088367})
assert audit['failed'] == 0 and audit['total'] == 24
report['audit'] = audit
report['udp'] = request('/api/mobile/udp-test')
assert report['udp']['passed']
before = request('/api/vault/index')
for query in ['Indeedee', 'Ninetales', 'Gholdengo']:
    rows = request('/api/vault?q=' + query)['items']
    assert rows
after = request('/api/vault/index')
assert before['parsedFiles'] == after['parsedFiles']
report['tests'].append('indexed search without extra binary parsing')

exports = []
for text in ['Indeedee-F (F)\nShiny: No', 'Indeedee (M)\nShiny: No']:
    data, headers = request('/api/generate', {'text': text, 'forceContainer': 'PK8'}, raw=True)
    assert len(data) == 344
    filename = headers['Content-Disposition'].split('filename="')[1].split('"')[0]
    exports.append(filename)
assert len(set(exports)) == 2
report['generated'] = exports
request('/api/swsh/stop', {})
queued = request('/api/swsh/queue', {'files': exports, 'index': 0})
assert queued['success']
network = request('/api/mobile/networks')['interfaces'][0]
started = request('/api/swsh/start', {'ourIp': network['ip'], 'playerName': 'NoaDex', 'idleSeconds': 0})
assert started['success'], started
try:
    deadline = time.monotonic() + 15
    while time.monotonic() < deadline:
        state = request('/api/swsh/status')['data']
        if not state['running'] or any('waiting for a console' in line for line in state['logs']):
            break
        time.sleep(.2)
    assert state['running'] and any('waiting for a console' in line for line in state['logs']), state
    blocked = request('/api/swsh/queue/manage', {'action': 'top', 'index': 1, 'expectedRevision': state['queueRevision']})
    assert not blocked['success']
    report['host'] = state
    report['tests'].append('native Android UDP host startup and active queue guard')
    next_reply = request('/api/swsh/next', {'restart': True})
    assert next_reply['data']['success'], next_reply
    report['tests'].append('next entry and host restart')
finally:
    stopped = request('/api/swsh/stop', {})
    assert not stopped['data']['running']
report['tests'].append('manual stop')
state = request('/api/swsh/status')['data']
move = request('/api/swsh/queue/manage', {'action': 'top', 'index': 1, 'expectedRevision': state['queueRevision']})
assert move['success'] and move['data']['queue'][0] == exports[1]
report['tests'].append('queue replay at top')
idle = request('/api/swsh/start', {'ourIp': network['ip'], 'playerName': 'NoaDex', 'idleSeconds': 3})
assert idle['success']
deadline = time.monotonic() + 15
while time.monotonic() < deadline:
    state = request('/api/swsh/status')['data']
    if not state['running']:
        break
    time.sleep(.3)
assert not state['running'] and state['stopReason'] == 'idle' and state['logs'], state
report['tests'].append('idle automatic stop with preserved logs')
received = request('/api/swsh/received/list')
assert received['success'] and isinstance(received['items'], list)
report['tests'].append('received list API')
report['selftest'] = request('/api/mobile/selftest')
assert report['selftest']['allPassed']
report['physicalSwitchTested'] = False
report['passed'] = True
args.report.parent.mkdir(parents=True, exist_ok=True)
args.report.write_text(json.dumps(report, ensure_ascii=False, indent=2), encoding='utf-8')
print(json.dumps({'passed': True, 'audit': '24/24', 'tests': report['tests'], 'report': str(args.report)}, ensure_ascii=False), flush=True)
