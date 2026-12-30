"""Loopback HUD for native tests. Both the server and editor use a temporary HOME."""
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import json
import os
from pathlib import Path
import sqlite3
import subprocess
import sys
import tempfile
import threading
import time
import uuid


def task(tid, title, priority, due="", daily=False):
    return dict(id=tid, title=title, priority=priority, due_time=due,
                is_daily=int(daily), status="pending", pomo_count=0)


class Handler(BaseHTTPRequestHandler):
    def log_message(self, *args):
        pass

    def reply(self, obj):
        raw = json.dumps(obj).encode()
        self.send_response(200)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(raw)))
        self.end_headers()
        self.wfile.write(raw)

    def do_GET(self):
        if self.path == "/api/reports" and (root / "index.json").exists():
            return self.reply(json.loads((root / "index.json").read_text()))
        if self.path == "/api/test/focus":
            return self.reply(receipts)
        if self.path != "/api/state":
            return self.send_error(404)
        self.reply(dict(sessions=sessions, todos=json.loads(tasks.read_text())))

    def do_POST(self):
        body = json.loads(self.rfile.read(int(self.headers["Content-Length"])))
        rows = json.loads(tasks.read_text())
        if self.path == "/api/session/focus":
            receipts.append(body["id"])
            assert body["workspace"] == "", "direct jumps must not use title matching"
            next(s for s in sessions if s["id"] == body["id"])["unread"] = False
        elif self.path == "/api/todo/add":
            title = body["title"]
            due = ""
            if title[2:3] == ":" and title[5:6] == " ":
                due, title = title[:5], title[6:]
            rows.append(task(len(rows)+1, title, body["prio"], due, body["is_daily"]))
        elif self.path in ("/api/todo/toggle", "/api/todo/delete", "/api/todo/pomo"):
            row = next(r for r in rows if r["id"] == body["id"])
            if self.path.endswith("/toggle"):
                row["status"] = "pending" if row["status"] == "done" else "done"
            elif self.path.endswith("/delete"):
                rows.remove(row)
            else:
                row["pomo_count"] += 1
        else:
            return self.send_error(404)
        tasks.write_text(json.dumps(rows))
        self.reply({"ok": True})


with tempfile.TemporaryDirectory() as tmp:
    root = Path(tmp)
    receipts = []
    os.environ["HOME"] = str(root)
    os.environ["CLAWD_DAILY_DIR"] = str(root / "daily")
    with sqlite3.connect(root / "test.db") as fixture:
        fixture.execute("CREATE TABLE conversation_summaries (conversation_id TEXT PRIMARY KEY, parent_conversation_id TEXT)")
        fixture.executemany("INSERT INTO conversation_summaries VALUES (?,?)", [
            (str(uuid.UUID(int=i)), str(uuid.UUID(int=i+1))) for i in (2,3)])
    with sqlite3.connect(root / "cli.db") as fixture:
        fixture.execute("CREATE TABLE conversation_summaries (conversation_id TEXT PRIMARY KEY, parent_conversation_id TEXT, source TEXT)")
        fixture.execute("INSERT INTO conversation_summaries VALUES (?,NULL,?)",
                        (str(uuid.UUID(int=4)), "CORTEX_TRAJECTORY_SOURCE_CLI"))
    codex = root / ".codex"
    codex.mkdir()
    def uid(n):
        return str(uuid.UUID(int=n))
    agy = root / ".gemini/antigravity"
    agy.mkdir(parents=True)
    with sqlite3.connect(agy / "conversation_summaries.db") as agent:
        agent.execute("CREATE TABLE conversation_summaries (conversation_id TEXT PRIMARY KEY, parent_conversation_id TEXT, source TEXT)")
        agent.executemany("INSERT INTO conversation_summaries VALUES (?,?,?)", [
            (uid(4), None, None), (uid(5), None, "CORTEX_TRAJECTORY_SOURCE_CLI"),
            (uid(6), uid(5), None), (uid(7), uid(8), None), (uid(8), uid(4), None),
            (uid(9), uid(10), None), (uid(10), uid(9), None)])
    with sqlite3.connect(codex / "state_5.sqlite") as index:
        index.executescript("""
            CREATE TABLE threads (id TEXT PRIMARY KEY, archived INTEGER, rollout_path TEXT,
                cwd TEXT, created_at INTEGER, updated_at INTEGER, attached_thread_parent_id TEXT,
                source TEXT, originator TEXT, title TEXT);
            CREATE TABLE thread_spawn_edges (parent_thread_id TEXT, child_thread_id TEXT);
        """)
        for number, cwd in [(1, "/work/shared"), (3, "/work/shared"), (4, "/work/only"),
                            (5, "/work/gone"), (6, "/work/archive"), (7, "/work/child"),
                            (14, "/work/only"), (15, "/work/exec"), (16, "/work/wrong"),
                            (17, "/work/bad"), (18, "/work/swapped")]:
            suffix = {4: "_" + uid(104), 17: "_bad", 18: "_" + uid(118)}.get(number, "")
            file = codex / ("rollout-test-" + uid(number) + suffix + ".jsonl")
            if number != 5:
                owner = {16: uid(1), 18: uid(118)}.get(number, uid(number))
                file.write_text(json.dumps({"type":"session_meta","payload":{"id":owner}}) + "\n")
            index.execute("INSERT INTO threads VALUES (?,?,?,?,?,?,?,?,?,?)",
                          (uid(number), number == 6, str(file), cwd, 1000, 1100, uid(4) if number == 7 else None,
                           "exec" if number == 15 else "vscode",
                           {14: "codex-tui", 15: "codex_exec"}.get(number, "Codex Desktop"), "确认下一步"))
        index.execute("INSERT INTO thread_spawn_edges VALUES (?,?)", (uid(1),uid(8)))
        index.executemany("INSERT INTO thread_spawn_edges VALUES (?,?)", [(uid(9),uid(10)), (uid(10),uid(9))])
    with sqlite3.connect(codex / "thread_history_1.sqlite") as history:
        history.execute("CREATE TABLE thread_turns (thread_id TEXT, turn_id TEXT, rollout_byte_offset INTEGER, started_at INTEGER, status TEXT, rollout_ordinal INTEGER)")
        history.execute("INSERT INTO thread_turns VALUES (?,?,?,?,?,?)", (uid(104), "turn4", 0, int(time.time()), "inProgress", 1))
        history.execute("INSERT INTO thread_turns VALUES (?,?,?,?,?,?)", (uid(1), "turn1", 0, int(time.time()), "inProgress", 1))
    scripts = root / ".gemini/config/scripts"
    scripts.mkdir(parents=True)
    # A new process handles each Desk read/write. Keep the fixture's flags with
    # its existing tasks so a fresh Board must reload them from the bridge.
    (scripts / "test_desk.py").write_text("""
import json
from pathlib import Path
import sys

tasks = Path(__file__).resolve().parents[3] / "tasks.json"
rows = json.loads(tasks.read_text())
req = json.load(sys.stdin)
if req:
    assert req["action"] == "follow" and isinstance(req["id"], str)
    row = next(t for t in rows if t["id"] == int(req["id"]))
    assert row["status"] != "done"
    row["following"] = not row.get("following", False)
    tasks.write_text(json.dumps(rows))
for row in rows:
    row.update(status="done" if row["status"] == "done" else "todo",
               following=row.get("following", False), due="", origin="", project="",
               note="", url="", created="2026-01-01")
print(json.dumps(dict(tasks=rows, items=[], done=[], sync="fixture", date="2026-01-01", path="")))
""")
    # Exercise the same subprocess and stdin path as a real edit, with a stub module.
    (scripts / "clawd_daily_db.py").write_text("""
import json
from pathlib import Path

def update_task(tid, title, priority, due, daily):
    tasks = Path.home() / "tasks.json"
    rows = json.loads(tasks.read_text())
    row = next(r for r in rows if r["id"] == tid)
    row.update(title=title, priority=priority, due_time=due, is_daily=int(daily))
    tasks.write_text(json.dumps(rows))
""")
    tasks = root / "tasks.json"
    todos = [task(1, "整理交付说明", "P0", "18:00"), task(2, "完善侧栏折叠动效", "P1"),
             task(3, "核对面板布局", "P1"), task(4, "同步设计规范", "P2", daily=True),
             task(5, "更新工作记录", "P2")]
    todos[-1]["status"] = "done"
    tasks.write_text(json.dumps(todos))
    sessions = [
        dict(id=("codex:" if source=="codex" else "") + str(uuid.UUID(int=i+1)), source=source, task=title, status=status, workspace=ws,
             updatedAt=time.time(), statusSince=time.time()-82, unread=status=="DONE")
        for i, (source, title, status, ws) in enumerate([
            ("codex","检查桌面面板的折叠与展开交互","RUNNING","Clawd Studio"),
            ("antigravity","同步今日的设计稿与进度","BG_WAIT","Design"),
            ("codex","补充使用说明和示例","DONE","Clawd Studio")])
    ]
    with ThreadingHTTPServer(("127.0.0.1", 0), Handler) as server:
        threading.Thread(target=server.serve_forever, daemon=True).start()
        subprocess.run([sys.argv[1], str(server.server_port)], check=True, timeout=45)
        server.shutdown()
