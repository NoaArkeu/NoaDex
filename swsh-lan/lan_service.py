#!/usr/bin/env python3
"""剑盾局域网模式（LAN Mode）本地交换服务。

在同一 Wi-Fi 下用《宝可梦 剑/盾》自带的局域网模式，把 .pk8 队伍逐只交换给 Switch。
不经过任何公网中继，不需要破解 Switch。

HTTP 接口（供 pkhex-web 调用）：
    GET  /status    当前状态 + 最近日志 + 活跃连接/闲置自动关闭信息
    POST /queue     更新待交换队列  {"files": ["a.pk8", ...], "index": 0}
    POST /queue/manage  上移/下移/置顶重发/清理已完成（停止时操作，支持版本校验）
    POST /start     启动 host（支持 ourIp / playerName / idleSeconds）
    POST /stop      手动停止 host 并记录停止原因
    POST /next      切到队列里的下一只（重启 host）
    GET  /health    存活探测

host 进程本身由 bin/swsh_host.py 承担，队列顺序靠 --offer-file 的重复顺序控制：
第 N 笔交易使用第 N 个 --offer-file，用完后一直重复最后一个。
"""
import json
import os
import re
import signal
import subprocess
import sys
import threading
import time
from collections import deque
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path

APP_DIR = Path(__file__).resolve().parent
HOST_SCRIPT = APP_DIR / "bin" / "swsh_host.py"
EXPORT_DIR = Path(os.environ.get("PK_EXPORT_DIR", "/app/exports"))
RECEIVED_DIR = Path(os.environ.get("PK_RECEIVED_DIR", "/app/data/received"))
DEFAULT_SECONDS = int(os.environ.get("LAN_SESSION_SECONDS", "3600"))
DEFAULT_IDLE_SECONDS = max(0, int(os.environ.get("LAN_IDLE_SECONDS", "600")))
LISTEN_PORT = int(os.environ.get("LAN_SERVICE_PORT", "8099"))
DEFAULT_PLAYER = os.environ.get("SWSH_PLAYER_NAME", "PKHEX-ALM")
LOG_LIMIT = 300
STATE_FILE = Path(os.environ.get("SWSH_STATE_FILE", str(RECEIVED_DIR / "queue-state.json")))

_RE_SEATED = re.compile(r"^\[sw\]\s+(\S+)\s+seated at LDN node\b")
_RE_LEFT = re.compile(r"^\[(?:lan|pia4)\]\s+(\S+)\s+left\b")
_RE_ACTIVITY = re.compile(
    r"^(\[trade\]|\[done\]|\[sw\]\s+\S+:\s+trade\b|\[sw\]\s+trade\s+\d+\s+complete|\[lan\]\s+(?:browse|keyed))"
)
_RE_COMPLETED = re.compile(r"^\[sw\] trade (\d+) complete(?:;|$)")

_state_lock = threading.RLock()   # 可重入：log() 会在持锁时被再次调用
_proc = None
_queue = []          # 待交换的 .pk8 文件名（相对 EXPORT_DIR）
_index = 0           # 当前要交换的那一只
_completed = set()   # 队列位置；只记录当前会话确认完成的交换，不把“切下一只”当完成
_queue_revision = 0
_session_order = []
_session_completed = 0
_our_ip = ""
_player_name = DEFAULT_PLAYER
_net_if = ""
_started_at = 0.0
_last_activity_at = 0.0
_idle_seconds = DEFAULT_IDLE_SECONDS
_active_peers = set()
_stop_reason = ""
_stop_detail = ""
_logs = deque(maxlen=LOG_LIMIT)
_reader_thread = None
_save_timer = None


def _safe_name(value):
    return isinstance(value, str) and value.lower().endswith(".pk8") and Path(value).name == value and not any(c in value for c in ('/', '\\', '\x00'))


def _save_state():
    global _save_timer
    with _state_lock:
        _save_timer = None
        try:
            STATE_FILE.parent.mkdir(parents=True, exist_ok=True)
            state = snapshot()
            state["logs"] = list(_logs)
            temp = STATE_FILE.with_suffix(".json.tmp")
            temp.write_text(json.dumps(state, ensure_ascii=False), encoding="utf-8")
            temp.replace(STATE_FILE)
        except OSError as exc:
            print(f"[svc] 队列状态保存失败: {exc}", flush=True)


def _schedule_save():
    global _save_timer
    # One coalesced write for a burst of host logs, not one write per packet.
    if _save_timer is None or not _save_timer.is_alive():
        _save_timer = threading.Timer(.5, _save_state)
        _save_timer.daemon = True
        _save_timer.start()


def _load_state():
    global _queue, _index, _completed, _queue_revision, _our_ip, _player_name, _net_if, _idle_seconds, _stop_reason, _stop_detail, _started_at
    try:
        if not STATE_FILE.exists():
            return
        state = json.loads(STATE_FILE.read_text(encoding="utf-8"))
        _queue = [name for name in state.get("queue", []) if _safe_name(name)][:24]
        _index = max(0, min(int(state.get("index", 0)), len(_queue) - 1)) if _queue else 0
        _completed = {i for i in state.get("completedIndices", []) if isinstance(i, int) and 0 <= i < len(_queue)}
        _queue_revision = int(state.get("queueRevision", 0))
        _our_ip = str(state.get("ourIp", ""))
        _net_if = str(state.get("netIf", ""))
        _player_name = str(state.get("playerName", DEFAULT_PLAYER))[:12]
        _idle_seconds = max(0, min(int(state.get("idleSeconds", DEFAULT_IDLE_SECONDS)), 86400))
        _started_at = float(state.get("startedAt", 0))
        _stop_reason = "restart" if state.get("running") else str(state.get("stopReason", ""))
        _stop_detail = "服务重启，交换未自动启动" if state.get("running") else str(state.get("stopDetail", ""))
        _logs.extend(str(line) for line in state.get("logs", [])[-LOG_LIMIT:])
    except (OSError, ValueError, TypeError) as exc:
        print(f"[svc] 无法恢复队列状态: {exc}", flush=True)


def _manage_queue_locked(action, position):
    """Keep completion markers attached to entries when their positions change."""
    global _queue, _index, _completed, _queue_revision
    if _proc is not None and _proc.poll() is None:
        return False, "请先手动停止交换，再调整队列"
    order = list(range(len(_queue)))
    selected = _index
    if action == "clear-completed":
        order = [i for i in order if i not in _completed]
    else:
        if not isinstance(position, int) or position < 0 or position >= len(order):
            return False, "队列位置无效，请刷新后重试"
        if action == "select":
            selected = position
        elif action == "top":
            order.remove(position)
            order.insert(0, position)
            _completed.discard(position)
            selected = position
        elif action in ("up", "down"):
            target = position + (-1 if action == "up" else 1)
            if target < 0 or target >= len(order):
                return False, "已在队列边界"
            order[position], order[target] = order[target], order[position]
        else:
            return False, "未知队列操作"
    _queue = [_queue[i] for i in order]
    _completed = {new for new, old in enumerate(order) if old in _completed}
    _index = order.index(selected) if selected in order else 0
    _queue_revision += 1
    log(f"[svc] 队列操作 {action}：{len(_queue)} 只，已完成 {len(_completed)} 只")
    return True, "队列已更新（未删除任何精灵文件）"


def log(line: str):
    line = str(line).rstrip("\r\n")
    if not line:
        return
    with _state_lock:
        _logs.append(line)
        _schedule_save()
    print(line, flush=True)


def snapshot() -> dict:
    with _state_lock:
        running = _proc is not None and _proc.poll() is None
        now = time.time()
        idle_elapsed = 0
        idle_remaining = None
        if running and not _active_peers:
            idle_elapsed = max(0, int(now - _last_activity_at))
            if _idle_seconds > 0:
                idle_remaining = max(0, _idle_seconds - idle_elapsed)
        return {
            "running": running,
            "pid": _proc.pid if running else None,
            "startedAt": _started_at,
            "ourIp": _our_ip,
            "playerName": _player_name,
            "netIf": _net_if,
            "index": _index,
            "queue": list(_queue),
            "completedIndices": sorted(_completed),
            "queueRevision": _queue_revision,
            "activeConnections": len(_active_peers),
            "activePeers": sorted(_active_peers),
            "idleSeconds": _idle_seconds,
            "idleElapsedSeconds": idle_elapsed,
            "idleRemainingSeconds": idle_remaining,
            "stopReason": _stop_reason,
            "stopDetail": _stop_detail,
            "logs": list(_logs)[-60:],
        }


def _track_host_event(line: str):
    """根据 swsh_host.py 输出跟踪活跃交换连接与最后活动时间。"""
    global _last_activity_at, _session_completed, _index, _queue_revision
    text = line.strip()
    if not text:
        return
    now = time.time()
    done = _RE_COMPLETED.match(text)
    if done:
        with _state_lock:
            number = int(done.group(1))
            if _session_order and number > _session_completed:
                for n in range(_session_completed, min(number, len(_session_order))):
                    _completed.add(_session_order[n])
                _session_completed = number
                # Preserve the existing Next button: it advances from the last confirmed offer.
                _index = _session_order[min(number - 1, len(_session_order) - 1)]
                _queue_revision += 1
                _schedule_save()
    m_seated = _RE_SEATED.match(text)
    if m_seated:
        with _state_lock:
            _active_peers.add(m_seated.group(1))
            _last_activity_at = now
        return

    m_left = _RE_LEFT.match(text)
    if m_left:
        with _state_lock:
            _active_peers.discard(m_left.group(1))
            _last_activity_at = now
        return

    if text.startswith("[sw] the console left"):
        with _state_lock:
            _active_peers.clear()
            _last_activity_at = now
        return

    if _RE_ACTIVITY.match(text):
        with _state_lock:
            _last_activity_at = now


def _pipe_output(proc):
    """把 host 的 stdout/stderr 逐行搬进日志缓冲，并更新活跃连接状态。"""
    global _proc, _stop_reason, _stop_detail
    try:
        for raw in proc.stdout:
            with _state_lock:
                if _proc is proc:
                    _track_host_event(raw)
            log(raw)
    except Exception as exc:          # noqa: BLE001 - 读线程不能把服务带崩
        log(f"[svc] 读取 host 输出失败: {exc}")
    finally:
        try:
            code = proc.wait(timeout=2)
        except subprocess.TimeoutExpired:
            code = proc.poll()
        if proc.stdout is not None:
            proc.stdout.close()
        with _state_lock:
            if _proc is proc:
                _proc = None
                _active_peers.clear()
                if not _stop_reason:
                    _stop_reason = "completed" if code == 0 else "error"
                    _stop_detail = "交换会话已结束" if code == 0 else f"交换进程异常退出（退出码 {code}）"
        log(f"[svc] host 已退出，退出码 {code}")


def _stop_locked():
    """在已持有 _state_lock 的前提下结束 host。"""
    global _proc
    if _proc is None:
        return
    if _proc.poll() is None:
        try:
            _proc.send_signal(signal.SIGINT)
            _proc.wait(timeout=5)
        except subprocess.TimeoutExpired:
            _proc.kill()
            try:
                _proc.wait(timeout=5)
            except subprocess.TimeoutExpired:
                pass
        except Exception:             # noqa: BLE001
            try:
                _proc.kill()
                _proc.wait(timeout=5)
            except Exception:         # noqa: BLE001
                pass
    _proc = None


def _idle_watchdog_loop():
    """后台闲置看门狗：无活跃交换连接且空闲达到设定时长时自动停止。"""
    global _stop_reason, _stop_detail
    while True:
        time.sleep(1.0)
        with _state_lock:
            if _proc is None or _proc.poll() is not None:
                continue
            if _idle_seconds <= 0 or _active_peers:
                continue
            elapsed = time.time() - _last_activity_at
            if elapsed >= _idle_seconds:
                _stop_reason = "idle"
                _stop_detail = f"无活跃交换连接且空闲已达 {int(elapsed)} 秒（阈值 {_idle_seconds} 秒），已自动关闭"
                log(f"[svc] {_stop_detail}")
                _stop_locked()
                _active_peers.clear()


def _offer_args_locked():
    """按队列顺序生成 --offer-file 参数。

    起点用「当前索引」绕一圈，保证第一笔交易就是用户选中的那一只；
    队列尾部补上最后一只，作为用完后持续重复的兜底（与 GUI 行为一致）。
    """
    if not _queue:
        return []
    files = _queue[_index:] + _queue[:_index]
    if len(files) > 1:
        files = files + [files[-1]]
    out = []
    for name in files:
        path = EXPORT_DIR / name
        if path.is_file():
            out += ["--offer-file", str(path)]
        else:
            log(f"[svc] 跳过不存在的文件: {path}")
    return out


def _start_locked():
    global _proc, _started_at, _last_activity_at, _reader_thread, _stop_reason, _stop_detail, _session_order, _session_completed
    _stop_locked()
    _active_peers.clear()
    _stop_reason = ""
    _stop_detail = ""

    if not _queue:
        return False, "队列为空，请先在整队批量导入里生成 .pk8 并发送到本栏"

    offers = _offer_args_locked()
    if not offers:
        return False, "队列里的 .pk8 文件在导出目录中都不存在"

    # Match exactly the host's offered sequence, including missing-file skips and final repeat.
    order = list(range(_index, len(_queue))) + list(range(_index))
    if len(order) > 1:
        order.append(order[-1])
    _session_order = [i for i in order if (EXPORT_DIR / _queue[i]).is_file()]
    _session_completed = 0

    RECEIVED_DIR.mkdir(parents=True, exist_ok=True)

    cmd = [sys.executable, "-u", str(HOST_SCRIPT), "--lan"]
    if _our_ip:
        cmd += ["--our-ip", _our_ip]
    else:
        # 没指定就交给 swsh_host.py 自己探测（pokeldn 会按路由自动挑地址）
        log("[svc] 未指定 IP，交给 host 自动探测本机局域网地址")
    cmd += ["--player-name", _player_name]
    cmd += offers
    cmd += ["--received", str(RECEIVED_DIR / "received.pk8"), "--seconds", str(DEFAULT_SECONDS)]

    env = dict(os.environ)
    env["PYTHONPATH"] = str(APP_DIR / "vendor" / "LDN") + os.pathsep + str(APP_DIR)
    env["PYTHONUNBUFFERED"] = "1"
    env["PYTHONIOENCODING"] = "utf-8"

    log(f"[svc] 启动: {' '.join(cmd)}")
    if _idle_seconds > 0:
        log(f"[svc] 已开启闲置自动关闭：无活跃交换连接超过 {_idle_seconds} 秒将自动停止")
    else:
        log("[svc] 闲置自动关闭已禁用（仅在会话上限或手动停止时关闭）")

    _proc = subprocess.Popen(
        cmd, cwd=str(APP_DIR), env=env,
        stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
        text=True, encoding="utf-8", errors="replace", bufsize=1,
    )
    now = time.time()
    _started_at = now
    _last_activity_at = now
    _reader_thread = threading.Thread(target=_pipe_output, args=(_proc,), daemon=True)
    _reader_thread.start()
    return True, "已启动局域网交换服务"


class Handler(BaseHTTPRequestHandler):
    protocol_version = "HTTP/1.1"

    def handle(self):
        # Browsers and the Windows launcher can close a keep-alive socket between polls.
        try:
            super().handle()
        except (ConnectionResetError, BrokenPipeError):
            pass

    def log_message(self, fmt, *args):      # 静音默认访问日志
        return

    def _send(self, code: int, payload: dict):
        body = json.dumps(payload, ensure_ascii=False).encode("utf-8")
        self.send_response(code)
        self.send_header("Content-Type", "application/json; charset=utf-8")
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def _read_json(self) -> dict:
        length = int(self.headers.get("Content-Length") or 0)
        if length <= 0:
            return {}
        try:
            return json.loads(self.rfile.read(length).decode("utf-8"))
        except Exception:               # noqa: BLE001
            return {}

    def do_GET(self):                   # noqa: N802
        if self.path == "/health":
            return self._send(200, {"status": "ok"})
        if self.path == "/status":
            return self._send(200, snapshot())
        return self._send(404, {"error": "not found"})

    def do_POST(self):                  # noqa: N802
        global _queue, _index, _completed, _queue_revision, _our_ip, _player_name, _net_if, _idle_seconds, _stop_reason, _stop_detail

        body = self._read_json()

        if self.path == "/queue":
            files = [str(f) for f in (body.get("files") or []) if str(f).strip()]
            if len(files) > 24 or any(not _safe_name(f) for f in files):
                return self._send(400, {"success": False, "message": "队列只接受最多24个安全的pk8文件名"})
            try:
                idx = int(body.get("index") or 0)
            except (TypeError, ValueError):
                return self._send(400, {"success": False, "message": "队列位置无效"})
            with _state_lock:
                if _proc is not None and _proc.poll() is None:
                    return self._send(409, {"success": False, "message": "请先手动停止交换，再替换队列"})
                if body.get("expectedRevision") is not None and body["expectedRevision"] != _queue_revision:
                    return self._send(409, {"success": False, "message": "队列已变化，请刷新后重试", **snapshot()})
                done_names = {_queue[i] for i in _completed}
                _completed = {i for i, name in enumerate(files) if name in done_names}
                _queue = files
                _index = max(0, min(idx, len(files) - 1)) if files else 0
                _queue_revision += 1
                log(f"[svc] 队列已更新：{len(files)} 只，当前第 {_index + 1} 只")
                cur = _index
            return self._send(200, {"success": True, "count": len(files), **snapshot()})

        if self.path == "/queue/manage":
            with _state_lock:
                if body.get("expectedRevision") != _queue_revision:
                    return self._send(409, {"success": False, "message": "队列已变化，请刷新后重试", **snapshot()})
                ok, msg = _manage_queue_locked(body.get("action"), body.get("index"))
                return self._send(200 if ok else 409, {"success": ok, "message": msg, **snapshot()})

        if self.path == "/start":
            with _state_lock:
                if body.get("ourIp") is not None:
                    _our_ip = str(body.get("ourIp") or "").strip()
                if body.get("playerName"):
                    _player_name = str(body["playerName"])[:12]
                if body.get("netIf") is not None:
                    _net_if = str(body.get("netIf") or "").strip()
                if body.get("idleSeconds") is not None:
                    try:
                        _idle_seconds = max(0, min(int(body["idleSeconds"]), 86400))
                    except (TypeError, ValueError):
                        pass
                ok, msg = _start_locked()
            return self._send(200 if ok else 400, {"success": ok, "message": msg, **snapshot()})

        if self.path == "/stop":
            with _state_lock:
                was_running = _proc is not None and _proc.poll() is None
                _stop_reason = "manual"
                _stop_detail = "已手动停止局域网交换服务" if was_running else "交换服务当前未在运行"
                _stop_locked()
                _active_peers.clear()
                log(f"[svc] {_stop_detail}")
                msg = _stop_detail
            return self._send(200, {"success": True, "wasRunning": was_running, "message": msg, **snapshot()})

        if self.path == "/next":
            restart = body.get("restart", True)
            with _state_lock:
                if not _queue:
                    return self._send(400, {"success": False, "message": "队列为空"})
                _index = (_index + 1) % len(_queue)
                log(f"[svc] 切到第 {_index + 1}/{len(_queue)} 只: {_queue[_index]}")
                ok, msg = (True, "已切换")
                if restart:
                    ok, msg = _start_locked()
            return self._send(200 if ok else 400,
                              {"success": ok, "message": msg, **snapshot()})

        return self._send(404, {"error": "not found"})


def main():
    RECEIVED_DIR.mkdir(parents=True, exist_ok=True)
    EXPORT_DIR.mkdir(parents=True, exist_ok=True)
    _load_state()
    log(f"[svc] 监听 :{LISTEN_PORT}，导出目录 {EXPORT_DIR}，默认闲置自动关闭 {DEFAULT_IDLE_SECONDS}s")
    threading.Thread(target=_idle_watchdog_loop, daemon=True).start()
    server = ThreadingHTTPServer((os.environ.get("LAN_SERVICE_HOST", "0.0.0.0"), LISTEN_PORT), Handler)
    try:
        server.serve_forever()
    except KeyboardInterrupt:
        pass
    finally:
        with _state_lock:
            _stop_locked()
            _save_state()
        server.server_close()


if __name__ == "__main__":
    main()
