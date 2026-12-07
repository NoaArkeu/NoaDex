"""No Switch/network traffic: test queue identity, completion and restart recovery."""
import importlib.util
import json
import tempfile
import threading
import time
import unittest
import urllib.request
from pathlib import Path
from unittest.mock import Mock

SOURCE = Path(__file__).resolve().parents[1] / "swsh-lan/lan_service.py"
spec = importlib.util.spec_from_file_location("service", SOURCE)
service = importlib.util.module_from_spec(spec)
spec.loader.exec_module(service)
service._schedule_save = lambda: None


class QueueTests(unittest.TestCase):
    def setUp(self):
        service._queue = ["a.pk8", "b.pk8", "c.pk8"]
        service._index = 1
        service._completed = {0, 2}
        service._queue_revision = 0
        service._proc = None
        service._session_order = [1, 2, 0, 0]
        service._session_completed = 0
        service._logs.clear()

    def manage(self, action, index=None):
        with service._state_lock:
            return service._manage_queue_locked(action, index)

    def test_move_tracks_current_and_completion(self):
        self.assertTrue(self.manage("up", 1)[0])
        self.assertEqual(service._queue, ["b.pk8", "a.pk8", "c.pk8"])
        self.assertEqual(service._index, 0)
        self.assertEqual(service._completed, {1, 2})
        self.assertTrue(self.manage("down", 0)[0])
        self.assertEqual(service._index, 1)
        self.assertEqual(service._completed, {0, 2})

    def test_top_requeues_completed(self):
        self.assertTrue(self.manage("top", 2)[0])
        self.assertEqual(service._queue, ["c.pk8", "a.pk8", "b.pk8"])
        self.assertEqual(service._index, 0)
        self.assertEqual(service._completed, {1})

    def test_clear_keeps_pending_and_files(self):
        self.assertTrue(self.manage("clear-completed")[0])
        self.assertEqual(service._queue, ["b.pk8"])
        self.assertEqual(service._index, 0)
        self.assertFalse(service._completed)
        service._completed = {0}
        self.manage("clear-completed")
        self.assertFalse(service._queue)
        self.assertEqual(service.snapshot()["index"], 0)

    def test_active_session_and_bad_positions_rejected(self):
        service._proc = Mock()
        service._proc.poll.return_value = None
        self.assertFalse(self.manage("top", 2)[0])
        self.assertEqual(service._queue_revision, 0)
        service._proc = None
        for action, index in [("up", 0), ("down", 2), ("top", -1), ("top", 9), ("invalid", 0)]:
            self.assertFalse(self.manage(action, index)[0])

    def test_only_confirmed_global_trade_event_marks_completion(self):
        service._completed.clear()
        service._track_host_event("[trade] box -> snapshot")
        service._track_host_event("[done] trade 1 complete")
        self.assertFalse(service._completed)
        service._track_host_event("[sw] trade 1 complete; 2 queued")
        self.assertEqual(service._completed, {1})
        revision = service._queue_revision
        service._track_host_event("[sw] trade 1 complete; 2 queued")
        self.assertEqual(service._queue_revision, revision)
        service._track_host_event("[sw] trade 2 complete; 1 queued")
        self.assertEqual(service._completed, {1, 2})
        self.assertEqual(service._index, 2)

    def test_native_paths_and_restart_recovery(self):
        for bad in ["../a.pk8", "a/../b.pk8", "a\\b.pk8", "a.pk9", "x\x00.pk8"]:
            self.assertFalse(service._safe_name(bad))
        with tempfile.TemporaryDirectory() as directory:
            service.STATE_FILE = Path(directory) / "state.json"
            service.log("[svc] kept history")
            service._save_state()
            expected = service.snapshot()
            service._queue = []
            service._completed.clear()
            service._logs.clear()
            service._load_state()
            actual = service.snapshot()
            for key in ["queue", "index", "completedIndices", "queueRevision", "logs", "idleSeconds"]:
                self.assertEqual(actual[key], expected[key], key)
            self.assertFalse(actual["running"])

    def test_http_completion_guard_and_idle_stop_with_fake_host(self):
        # A local dummy process only prints host events; no game protocol is used.
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            service.EXPORT_DIR = root
            service.RECEIVED_DIR = root / "received"
            service.HOST_SCRIPT = root / "fake_host.py"
            service.HOST_SCRIPT.write_text(
                "import time\nprint(\"[sw] 192.0.2.1 seated at LDN node 1 ('test')\",flush=True)\n"
                "print('[sw] trade 1 complete; 2 queued',flush=True)\ntime.sleep(1.8)\n"
                "print('[pia4] 192.0.2.1 left',flush=True)\nwhile True: time.sleep(.1)\n", encoding="utf-8")
            for name in service._queue:
                (root / name).write_bytes(b"fixture")
            service._completed.clear()
            service._active_peers.clear()
            service._index = 0
            server = service.ThreadingHTTPServer(("127.0.0.1", 0), service.Handler)
            threading.Thread(target=server.serve_forever, daemon=True).start()
            threading.Thread(target=service._idle_watchdog_loop, daemon=True).start()
            base = f"http://127.0.0.1:{server.server_port}"

            def request(path, data=None):
                req = urllib.request.Request(base + path, data=None if data is None else json.dumps(data).encode(),
                    headers={"Content-Type": "application/json"})
                try:
                    with urllib.request.urlopen(req, timeout=10) as response:
                        return response.status, json.load(response)
                except urllib.error.HTTPError as error:
                    with error:
                        return error.code, json.load(error)

            try:
                code, state = request("/start", {"idleSeconds": 1})
                self.assertEqual(code, 200)
                deadline = time.monotonic() + 8
                while time.monotonic() < deadline:
                    _, state = request("/status")
                    if state["completedIndices"] == [0]:
                        break
                    time.sleep(.05)
                self.assertEqual(state["completedIndices"], [0])
                self.assertEqual(state["activeConnections"], 1)
                code, error = request("/queue/manage", {"action": "up", "index": 1, "expectedRevision": state["queueRevision"]})
                self.assertEqual(code, 409)
                self.assertIn("停止", error["message"])
                time.sleep(1.1)
                self.assertTrue(request("/status")[1]["running"], "active peer must prevent idle shutdown")
                while time.monotonic() < deadline:
                    _, state = request("/status")
                    if not state["running"]:
                        break
                    time.sleep(.1)
                self.assertFalse(state["running"])
                self.assertEqual(state["stopReason"], "idle")
                self.assertTrue(any("trade 1 complete" in line for line in state["logs"]))
                code, cleaned = request("/queue/manage", {"action": "clear-completed", "expectedRevision": state["queueRevision"]})
                self.assertEqual(code, 200)
                self.assertEqual(cleaned["queue"], ["b.pk8", "c.pk8"])
                self.assertTrue((root / "a.pk8").exists())
                _, stopped = request("/stop", {})
                self.assertEqual(stopped["stopReason"], "manual")
                self.assertTrue(any("trade 1 complete" in line for line in stopped["logs"]))
            finally:
                with service._state_lock:
                    service._stop_locked()
                server.shutdown()
                server.server_close()


if __name__ == "__main__":
    unittest.main()
