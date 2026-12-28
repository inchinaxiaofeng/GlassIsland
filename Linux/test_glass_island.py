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

    def test_two_line_title_and_preview_cleaning(self):
        # Distinct conversationTitle + task -> 2 lines
        ttl, prev = db.session_title_and_preview({
            "id": "abc12345",
            "conversationTitle": "Monitoring Antigravity Processes",
            "task": "@[Quote] 为什么现在没有双层标题",
        })
        self.assertEqual(ttl, "Monitoring Antigravity Processes")
        self.assertEqual(prev, "为什么现在没有双层标题")

        # Duplicate normalized title & task -> single line only
        ttl2, prev2 = db.session_title_and_preview({
            "id": "abc12345",
            "conversationTitle": "检查导出",
            "requestPreview": "  检查导出 \n",
        })
        self.assertEqual(ttl2, "检查导出")
        self.assertEqual(prev2, "")

        # Attachment preamble stripped
        ttl3, prev3 = db.session_title_and_preview({
            "id": "abc12345",
            "task": "# Files mentioned by the user:\n- a.py\n## My request:\n修一下样式 <image name=x.png>",
        })
        self.assertEqual(ttl3, "修一下样式")
        self.assertEqual(prev3, "")

    def test_codex_session_index_enrichment(self):
        idx_file = Path(self.tmp_dir.name) / "session_index.jsonl"
        idx_file.write_text(
            json.dumps({"id": "0199-test", "thread_name": "重构缓存模块"}, ensure_ascii=False) + "\n",
            encoding="utf-8",
        )
        bridge = db.KitDataBridge(hud_url="http://127.0.0.1:1")
        bridge._refresh_codex_titles(index_path=idx_file)
        self.assertEqual(bridge._codex_titles.get("0199-test"), "重构缓存模块")

    def test_desk_filter_modes(self):
        todos = [
            {"id": 1, "title": "今日任务", "status": "todo", "is_daily": 0},
            {"id": 2, "title": "跟进事项", "status": "todo", "is_daily": 0},
            {"id": 3, "title": "每日固定", "status": "todo", "is_daily": 1},
            {"id": 4, "title": "已完成项", "status": "done", "is_daily": 0},
        ]
        meta = {
            1: {"id": 1, "due": "2026-12-28", "created": "2026-12-27", "following": False},
            2: {"id": 2, "due": "2026-12-30", "created": "2026-12-26", "following": True},
            3: {"id": 3, "due": "", "created": "2026-12-20", "following": False},
            4: {"id": 4, "due": "", "created": "2026-12-28", "following": False},
        }
        self.assertEqual([t["id"] for t in db.filter_todos_by_desk(todos, meta, "all", "2026-12-28")], [1, 2, 3])
        self.assertEqual([t["id"] for t in db.filter_todos_by_desk(todos, meta, "today", "2026-12-28")], [1, 3])
        self.assertEqual([t["id"] for t in db.filter_todos_by_desk(todos, meta, "follow", "2026-12-28")], [2])
        self.assertEqual([t["id"] for t in db.filter_todos_by_desk(todos, meta, "done", "2026-12-28")], [4])

    def test_desk_bridge_missing_and_mock_script(self):
        # Missing script -> graceful disabled state
        missing = db.DeskBridge(script_path=Path(self.tmp_dir.name) / "nonexistent.py")
        self.assertFalse(missing.available)
        self.assertEqual(missing.refresh(force=True)["items"], [])

        # Mock desk script -> parses items/tasks/follow action
        mock_script = Path(self.tmp_dir.name) / "mock_desk.py"
        mock_script.write_text(
            "import json, sys\n"
            "req = json.loads(sys.stdin.readline() or '{}')\n"
            "f = req.get('action') == 'follow'\n"
            "print(json.dumps({'items':[{'source':'om_1','version':'v1','title':'候选事项','level':'P1','project':'Demo','origin':'飞书','note':'核对','due':'','url':'','previous':'','closed':False}],"
            "'tasks':[{'id':1,'following':f,'project':'Demo','origin':'Codex','url':'','due':'','created':'2026-12-28'}],"
            "'done':[],'sync':'ok','date':'2026-12-28','path':''}))\n",
            encoding="utf-8",
        )
        desk = db.DeskBridge(script_path=mock_script)
        self.assertTrue(desk.available)
        d = desk.refresh(force=True)
        self.assertEqual(len(d["items"]), 1)
        self.assertFalse(desk.meta_by_id[1]["following"])
        desk.toggle_follow(1)
        self.assertTrue(desk.meta_by_id[1]["following"])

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
