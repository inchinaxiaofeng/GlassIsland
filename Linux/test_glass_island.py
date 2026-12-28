#!/usr/bin/env python3
"""Isolated unit & mock-HUD regression tests for Glass Island (Linux)."""

import json
import os
import sys
import tempfile
import threading
import unittest
from http.server import BaseHTTPRequestHandler, HTTPServer
from pathlib import Path

LINUX_DIR = Path(__file__).resolve().parent
sys.path.insert(0, str(LINUX_DIR))
import data_bridge as db  # noqa: E402


class MockHudHandler(BaseHTTPRequestHandler):
    state_payload = {"sessions": [], "todos": []}
    requests_log = []

    def log_message(self, fmt, *args):
        return

    def do_GET(self):
        if self.path == "/api/state":
            raw = json.dumps(self.state_payload).encode("utf-8")
            self.send_response(200)
            self.send_header("Content-Type", "application/json")
            self.send_header("Content-Length", str(len(raw)))
            self.end_headers()
            self.wfile.write(raw)
            return
        self.send_response(404)
        self.end_headers()

    def do_POST(self):
        n = int(self.headers.get("Content-Length", "0") or 0)
        body = json.loads(self.rfile.read(n).decode("utf-8")) if n > 0 else {}
        self.requests_log.append((self.path, body))
        raw = b'{"ok": true}'
        self.send_response(200)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(raw)))
        self.end_headers()
        self.wfile.write(raw)


class TestLinuxGlassIsland(unittest.TestCase):
    def setUp(self):
        self.tmp_dir = tempfile.TemporaryDirectory()
        self.orig_config = db.CONFIG_DIR
        self.orig_pos = db.POS_FILE
        self.orig_theme = db.THEME_FILE
        db.CONFIG_DIR = Path(self.tmp_dir.name)
        db.POS_FILE = db.CONFIG_DIR / "island-position.txt"
        db.THEME_FILE = db.CONFIG_DIR / "island-theme.txt"

    def tearDown(self):
        db.CONFIG_DIR = self.orig_config
        db.POS_FILE = self.orig_pos
        db.THEME_FILE = self.orig_theme
        self.tmp_dir.cleanup()

    def test_count_badge_caps_at_99_plus(self):
        self.assertEqual(db.format_count_badge(0), "0")
        self.assertEqual(db.format_count_badge(99), "99")
        self.assertEqual(db.format_count_badge(100), "99+")

    def test_stable_project_color(self):
        c1 = db.project_color_rgb("Clawd Studio", dark=False)
        c2 = db.project_color_rgb("clawd studio", dark=False)
        self.assertEqual(c1, c2)
        self.assertEqual(len(c1), 3)

    def test_resume_command_by_client(self):
        self.assertEqual(
            db.resume_command_for_session({"id": "codex:abc123", "source": "codex"}),
            "codex resume abc123",
        )
        self.assertEqual(
            db.resume_command_for_session({"id": "sess-999", "source": "antigravity"}),
            "agy --conversation sess-999",
        )
        self.assertEqual(
            db.resume_command_for_session({"id": "claude:xyz", "source": "claude-code"}),
            "claude --resume xyz",
        )

    def test_transition_tracker_no_false_flash_on_initial_load(self):
        tr = db.TransitionTracker(flash_seconds=2.0)
        # First load should NEVER flash even with unread/running sessions
        flashes = tr.update([{"id": "s1", "status": "RUNNING", "unread": False}, {"id": "s2", "status": "DONE", "unread": True}], now=100.0)
        self.assertFalse(flashes["running"])
        self.assertFalse(flashes["unread"])

        # Same state on next poll -> still no flash
        flashes = tr.update([{"id": "s1", "status": "RUNNING", "unread": False}, {"id": "s2", "status": "DONE", "unread": True}], now=101.0)
        self.assertFalse(flashes["unread"])

        # s1 finishes with unread -> flashes unread
        flashes = tr.update([{"id": "s1", "status": "DONE", "unread": True}, {"id": "s2", "status": "DONE", "unread": True}], now=102.0)
        self.assertTrue(flashes["unread"])

        # Clearing unread -> does not re-trigger flash after expiry
        flashes = tr.update([{"id": "s1", "status": "DONE", "unread": False}, {"id": "s2", "status": "DONE", "unread": False}], now=105.0)
        self.assertFalse(flashes["unread"])

    def test_theme_and_position_persistence(self):
        self.assertEqual(db.load_theme_pref(), "light")
        db.save_theme_pref("dark")
        self.assertEqual(db.load_theme_pref(), "dark")

        db.save_position_pref(512, 16, monitor_key="0_0_1920x1080")
        self.assertEqual(db.load_position_pref("0_0_1920x1080"), (512, 16))

    def test_mock_hud_http_bridge(self):
        MockHudHandler.requests_log = []
        MockHudHandler.state_payload = {
            "sessions": [
                {"id": "s-done", "status": "DONE", "unread": False, "updatedAt": 100, "title": "Done task", "workspace": "proj/alpha"},
                {"id": "s-run", "status": "RUNNING", "unread": False, "updatedAt": 90, "title": "Running task", "workspace": "proj/beta", "source": "codex"},
            ],
            "todos": [{"id": 1, "title": "Test todo", "priority": "P0", "status": "todo"}],
        }
        server = HTTPServer(("127.0.0.1", 0), MockHudHandler)
        port = server.server_address[1]
        thread = threading.Thread(target=server.serve_forever, daemon=True)
        thread.start()
        try:
            bridge = db.KitDataBridge(hud_url=f"http://127.0.0.1:{port}")
            sessions, todos = bridge.fetch_state()
            self.assertTrue(bridge.hud_online)
            self.assertEqual(len(sessions), 2)
            # Running session must sort ahead of Done session
            self.assertEqual(sessions[0]["id"], "s-run")
            self.assertEqual(len(todos), 1)
            bridge.mark_session_read("s-done")
            self.assertTrue(any(p == "/api/session/focus" for p, _ in MockHudHandler.requests_log))
        finally:
            server.shutdown()
            server.server_close()


if __name__ == "__main__":
    unittest.main(verbosity=2)
