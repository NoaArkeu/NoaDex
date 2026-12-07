"""Android adapter: reuse the existing LAN host in a thread, without spawning Linux executables."""
import contextlib
import importlib.util
import io
import json
import os
import threading
import time
import urllib.error
import urllib.request
from pathlib import Path

_root = None
_server = None
_worker = None
_host = None


def initialize(root):
    global _root, _server, _host
    if _server is not None:
        return
    _root = Path(root)
    os.environ['PK_EXPORT_DIR'] = str(_root / 'exports')
    os.environ['PK_RECEIVED_DIR'] = str(_root / 'exports/received')
    os.environ['SWSH_STATE_FILE'] = str(_root / 'data/queue-state.json')
    os.environ['POKELDN_DATA'] = str(_root / 'data/pokeldn')
    import lan_service as service
    import swsh_host as host
    _host = host
    service.EXPORT_DIR.mkdir(parents=True, exist_ok=True)
    service.RECEIVED_DIR.mkdir(parents=True, exist_ok=True)
    service._load_state()

    class HostProcess:
        pid = 0
        def __init__(self):
            self.exitcode = None
        def poll(self):
            return self.exitcode

    class Capture(io.TextIOBase):
        def __init__(self):
            self.pending = ''
        def write(self, text):
            self.pending += text
            while '\n' in self.pending:
                line, self.pending = self.pending.split('\n', 1)
                with service._state_lock:
                    service._track_host_event(line)
                    if line.strip():
                        service._logs.append(line.rstrip())
                        service._schedule_save()
            return len(text)
        def flush(self):
            pass

    def stop():
        host.ANDROID_STOP_EVENT.set()
        if service._proc is not None:
            service._proc.exitcode = 0
        service._proc = None

    def start():
        global _worker
        if _worker is not None and _worker.is_alive():
            return False, '上一次交换正在停止，请稍候再启动'
        if not service._queue:
            return False, '队列为空，请先生成pk8并发送到交换栏'
        order = list(range(service._index, len(service._queue))) + list(range(service._index))
        if len(order) > 1:
            order.append(order[-1])
        order = [i for i in order if (service.EXPORT_DIR / service._queue[i]).is_file()]
        if not order:
            return False, '队列中的精灵文件不存在'
        if not service._our_ip or service._our_ip.startswith('127.'):
            return False, '请选择手机的Wi-Fi或热点IPv4地址'
        service._session_order = order
        service._session_completed = 0
        service._stop_reason = ''
        service._stop_detail = ''
        service._active_peers.clear()
        service._started_at = service._last_activity_at = time.time()
        process = HostProcess()
        service._proc = process
        host.ANDROID_STOP_EVENT.clear()
        args = ['--lan', '--our-ip', service._our_ip, '--player-name', service._player_name,
                '--seconds', str(service.DEFAULT_SECONDS), '--received', str(service.RECEIVED_DIR / 'received.pk8')]
        broadcast = os.environ.get('NOADEX_LAN_BROADCAST')
        if broadcast:
            args += ['--lan-broadcast', broadcast]
        for i in order:
            args += ['--offer-file', str(service.EXPORT_DIR / service._queue[i])]

        def run():
            try:
                with contextlib.redirect_stdout(Capture()), contextlib.redirect_stderr(Capture()):
                    code = host.main(args)
                process.exitcode = code or 0
            except BaseException as error:
                process.exitcode = 1
                with service._state_lock:
                    service._logs.append('[error] ' + type(error).__name__ + ': ' + str(error))
                    service._stop_reason = 'error'
                    service._stop_detail = str(error)
            finally:
                with service._state_lock:
                    if service._proc is process:
                        service._proc = None
                        service._active_peers.clear()
                        service._stop_reason = service._stop_reason or 'completed'
                        service._stop_detail = service._stop_detail or '交换会话已结束'
                    service._schedule_save()

        _worker = threading.Thread(target=run, name='NoaDex-LAN', daemon=True)
        _worker.start()
        return True, '手机局域网交换已启动'

    service._start_locked = start
    service._stop_locked = stop
    _server = service.ThreadingHTTPServer(('127.0.0.1', 0), service.Handler)
    threading.Thread(target=_server.serve_forever, daemon=True).start()
    threading.Thread(target=service._idle_watchdog_loop, daemon=True).start()


def request(text):
    message = json.loads(text)
    if message.get('broadcast'):
        os.environ['NOADEX_LAN_BROADCAST'] = message['broadcast']
    payload = message.get('body')
    req = urllib.request.Request('http://127.0.0.1:' + str(_server.server_port) + message['path'],
        data=None if payload is None else json.dumps(payload).encode(),
        method=message.get('method', 'GET'), headers={'Content-Type': 'application/json'})
    try:
        with urllib.request.urlopen(req, timeout=15) as response:
            result = response.read().decode()
        # /stop finishes after releasing the original service lock. Joining here lets
        # the worker close UDP sockets before a subsequent /start or /next request.
        if message['path'] == '/stop' and _worker is not None:
            _worker.join(timeout=3)
        return result
    except urllib.error.HTTPError as error:
        with error:
            return error.read().decode()
