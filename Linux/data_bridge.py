#!/usr/bin/env python3
"""Data bridge & helpers for Glass Island (Linux / Ubuntu).

Primary data source: local Clawd Studio Kit HUD API (http://127.0.0.1:23338/api/state).
Fallback data source: direct local read of ~/.cache/agy-sessions.json and
~/.local/share/clawd-daily/tasks.db when the web HUD server is not running.
"""

import fcntl
import hashlib
import json
import os
import re
import shutil
import sqlite3
import subprocess
import sys
import time
import urllib.request
from datetime import date, datetime, timedelta
from pathlib import Path

DEFAULT_HUD_URL = os.environ.get("CLAWD_HUD_URL", "http://127.0.0.1:23338").rstrip("/")
CONFIG_DIR = Path.home() / ".config" / "clawd-studio"
POS_FILE = CONFIG_DIR / "island-position.txt"
THEME_FILE = CONFIG_DIR / "island-theme.txt"

CACHE_DIR = Path.home() / ".cache"
STATE_FILE = CACHE_DIR / "agy-sessions.json"
LOCK_FILE = CACHE_DIR / "agy-sessions.lock"

DAILY_DB_PATH = Path.home() / ".local" / "share" / "clawd-daily" / "tasks.db"
KIT_SCRIPTS_DIR = Path.home() / ".gemini" / "config" / "scripts"

STATUS_ORDER = {
    "ATTENTION": 0,
    "RUNNING": 1,
    "BG_WAIT": 2,
    "ERROR": 3,
    "DONE": 4,
    "CANCELED": 5,
    "IDLE": 6,
}

# Stable high-contrast project palette (light mode / dark mode RGB tuples)
PROJECT_PALETTE_LIGHT = [
    (0.145, 0.455, 0.545),  # slate teal
    (0.510, 0.310, 0.620),  # muted plum
    (0.165, 0.490, 0.360),  # forest sage
    (0.690, 0.345, 0.165),  # burnt terracotta
    (0.200, 0.390, 0.690),  # cobalt blue
    (0.610, 0.255, 0.415),  # rosewood
    (0.455, 0.435, 0.140),  # olive bronze
]

PROJECT_PALETTE_DARK = [
    (0.450, 0.815, 0.900),
    (0.790, 0.630, 0.960),
    (0.450, 0.855, 0.675),
    (0.965, 0.640, 0.455),
    (0.550, 0.745, 0.985),
    (0.955, 0.585, 0.735),
    (0.880, 0.820, 0.460),
]


def project_color_rgb(project_name: str, dark: bool = False) -> tuple:
    """Return a deterministic RGB color for a project name."""
    key = (project_name or "").strip().lower()
    if not key or key in ("-", "session"):
        return (0.62, 0.66, 0.72) if dark else (0.46, 0.49, 0.54)
    digest = int(hashlib.sha256(key.encode("utf-8")).hexdigest()[:8], 16)
    palette = PROJECT_PALETTE_DARK if dark else PROJECT_PALETTE_LIGHT
    return palette[digest % len(palette)]


def client_display_name(session: dict) -> str:
    src = (session.get("source") or session.get("agent_id") or "").lower()
    if "codex" in src:
        return "Codex"
    if "claude" in src:
        return "Claude Code"
    return "Antigravity"


def project_short_name(session: dict) -> str:
    ws = (session.get("workspace") or "").strip()
    if not ws or ws == "-":
        wsp = (session.get("workspacePath") or "").strip()
        if wsp:
            return Path(wsp).name
        return ""
    return ws.split("/")[-1]


def clean_card_text(raw: str) -> str:
    """Normalize session title/request text, stripping attachment preambles and quote prefixes."""
    text = (raw or "").strip()
    if not text:
        return ""
    m_req = re.search(r"<USER_REQUEST>(.*?)</USER_REQUEST>", text, flags=re.S)
    if m_req:
        text = m_req.group(1).strip()
    else:
        text = re.sub(r"</?USER_REQUEST>", "", text)
        text = re.split(r"<ADDITIONAL_METADATA>|<EPHEMERAL_MESSAGE>", text, maxsplit=1)[0].strip()
    if text.startswith("# Files mentioned by the user:"):
        m = re.search(r"## My request(?: for Codex)?:", text)
        if not m:
            return ""
        text = text[m.end():].strip()
    idx = text.find("<image name=")
    if idx != -1:
        text = text[:idx].strip()
    text = re.sub(r"^@\[Quote\]\s*", "", text)
    text = " ".join(text.split())
    return "" if text == "等待新任务" else text


def session_title_and_preview(session: dict) -> tuple:
    """Return (bold_title, optional_secondary_preview), avoiding duplicate/blank lines."""
    title = clean_card_text(
        session.get("conversationTitle")
        or session.get("title")
        or session.get("firstTask")
        or ""
    )
    if "requestPreview" in session and session.get("requestPreview") is not None:
        task = clean_card_text(session.get("requestPreview") or "")
    else:
        task = clean_card_text(session.get("task") or "")
    if title and task and title != task:
        return title, task
    primary = title or task or f"会话 {str(session.get('id') or '')[-8:]}"
    return primary, ""


def resume_command_for_session(session: dict) -> str:
    cid = str(session.get("id") or "")
    src = (session.get("source") or "").lower()
    if "codex" in src:
        raw_id = cid.split(":", 1)[1] if cid.startswith("codex:") else cid
        return f"codex resume {raw_id}"
    if "claude" in src:
        raw_id = cid.split(":", 1)[1] if cid.startswith("claude:") else cid
        return f"claude --resume {raw_id}"
    return f"agy --conversation {cid}"


def format_count_badge(n: int) -> str:
    return "99+" if n > 99 else str(max(0, int(n)))


def format_duration_compact(seconds: float) -> str:
    s = max(0, int(seconds))
    m, s = divmod(s, 60)
    if m < 60:
        return f"{m}:{s:02d}"
    h, m = divmod(m, 60)
    return f"{h}h{m:02d}m"


def format_completed_clock(ts: float) -> str:
    if not ts:
        return ""
    try:
        dt = datetime.fromtimestamp(float(ts))
        today = date.today()
        hm = dt.strftime("%H:%M")
        if dt.date() == today:
            h = dt.hour
            if h < 12:
                prefix = "上午"
            elif h < 18:
                prefix = "下午"
            else:
                prefix = "晚上"
            h12 = h if h <= 12 else h - 12
            if h12 == 0:
                h12 = 12
            return f"{prefix}{h12}:{dt.minute:02d}"
        return dt.strftime("%m/%d %H:%M")
    except Exception:
        return ""


def load_theme_pref() -> str:
    try:
        if THEME_FILE.exists():
            val = THEME_FILE.read_text(encoding="utf-8").strip().lower()
            if val in ("light", "dark"):
                return val
    except Exception:
        pass
    return "light"


def save_theme_pref(theme: str) -> None:
    try:
        CONFIG_DIR.mkdir(parents=True, exist_ok=True)
        THEME_FILE.write_text(theme, encoding="utf-8")
    except Exception:
        pass


def load_position_pref(monitor_key: str = "default") -> tuple:
    try:
        if POS_FILE.exists():
            raw = POS_FILE.read_text(encoding="utf-8").strip()
            if raw.startswith("{"):
                data = json.loads(raw)
                entry = data.get(monitor_key) or data.get("default")
                if isinstance(entry, dict) and "x" in entry and "y" in entry:
                    return (int(entry["x"]), int(entry["y"]))
            elif "," in raw:
                xs, ys = raw.split(",", 1)
                return (int(xs.strip()), int(ys.strip()))
    except Exception:
        pass
    return (None, None)


def save_position_pref(x: int, y: int, monitor_key: str = "default") -> None:
    try:
        CONFIG_DIR.mkdir(parents=True, exist_ok=True)
        data = {}
        if POS_FILE.exists():
            raw = POS_FILE.read_text(encoding="utf-8").strip()
            if raw.startswith("{"):
                data = json.loads(raw)
        data[monitor_key] = {"x": int(x), "y": int(y)}
        data["default"] = {"x": int(x), "y": int(y)}
        POS_FILE.write_text(json.dumps(data, ensure_ascii=False, indent=2), encoding="utf-8")
    except Exception:
        pass


def copy_to_clipboard(text: str) -> bool:
    for cmd in (
        ["xclip", "-selection", "clipboard"],
        ["xsel", "--clipboard", "--input"],
        ["wl-copy"],
    ):
        if shutil.which(cmd[0]):
            try:
                p = subprocess.run(cmd, input=text, text=True, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, timeout=2)
                if p.returncode == 0:
                    return True
            except Exception:
                pass
    return False


class TransitionTracker:
    """Detects real state transitions to trigger subtle brief pill flashes without false alarms."""

    def __init__(self, flash_seconds: float = 1.6):
        self.flash_seconds = flash_seconds
        self.initialized = False
        self.prev_sessions = {}
        self.flash_until = {"running": 0.0, "unread": 0.0, "todo": 0.0}

    def update(self, sessions: list, now: float = None) -> dict:
        now = time.time() if now is None else now
        cur = {
            str(s.get("id") or ""): (
                str(s.get("status") or ""),
                bool(s.get("unread")),
            )
            for s in sessions
            if s.get("id")
        }
        if not self.initialized:
            self.initialized = True
            self.prev_sessions = cur
            return self.active_flashes(now)

        for sid, (st, unread) in cur.items():
            prev_st, prev_unread = self.prev_sessions.get(sid, ("", False))
            if unread and not prev_unread:
                self.flash_until["unread"] = now + self.flash_seconds
            if st in ("DONE", "ERROR", "ATTENTION") and prev_st in ("RUNNING", "BG_WAIT"):
                self.flash_until["unread"] = now + self.flash_seconds
            if st in ("RUNNING", "ATTENTION") and prev_st not in ("RUNNING", "BG_WAIT", "ATTENTION"):
                self.flash_until["running"] = now + self.flash_seconds

        self.prev_sessions = cur
        return self.active_flashes(now)

    def active_flashes(self, now: float = None) -> dict:
        now = time.time() if now is None else now
        return {k: (now < v) for k, v in self.flash_until.items()}


class KitDataBridge:
    """Unified client for Clawd Studio Kit HTTP API with transparent local file fallback."""

    def __init__(self, hud_url: str = DEFAULT_HUD_URL):
        self.hud_url = hud_url.rstrip("/")
        self.hud_online = False
        self._daily_db = self._import_daily_db()
        self._ls_titles = {}
        self._ls_titles_ts = 0.0
        self._codex_titles = {}
        self._codex_index_mtime = -1.0
        self._transcript_titles = {}

    def _import_daily_db(self):
        if str(KIT_SCRIPTS_DIR) not in sys.path and KIT_SCRIPTS_DIR.exists():
            sys.path.insert(0, str(KIT_SCRIPTS_DIR))
        try:
            import clawd_daily_db as db  # type: ignore
            return db
        except Exception:
            return None

    def _http_json(self, path: str, body: dict = None, timeout: float = 0.45):
        url = f"{self.hud_url}{path}"
        data = json.dumps(body).encode("utf-8") if body is not None else None
        headers = {"Content-Type": "application/json"} if data is not None else {}
        method = "POST" if body is not None else "GET"
        req = urllib.request.Request(url, data=data, headers=headers, method=method)
        with urllib.request.urlopen(req, timeout=timeout) as resp:
            raw = resp.read().decode("utf-8")
            return json.loads(raw) if raw.strip() else {}

    def fetch_state(self) -> tuple:
        """Return (sessions_list, todos_list)."""
        # 1. Try local Clawd Studio Kit HUD HTTP API first (same contract as macOS/Windows)
        try:
            d = self._http_json("/api/state", timeout=0.35)
            self.hud_online = True
            sessions = self._sort_sessions(d.get("sessions") or [])
            self._enrich_session_titles(sessions)
            todos = d.get("todos") or []
            return sessions, todos
        except Exception:
            self.hud_online = False

        # 2. Local fallback: read ~/.cache/agy-sessions.json + tasks.db directly
        sessions = self._load_local_sessions()
        self._enrich_session_titles(sessions)
        todos = self._load_local_todos()
        return sessions, todos

    def _refresh_ls_titles(self) -> None:
        now = time.time()
        if now - self._ls_titles_ts < 15.0:
            return
        self._ls_titles_ts = now
        addr = os.environ.get("ANTIGRAVITY_LS_ADDRESS", "").strip()
        token = os.environ.get("ANTIGRAVITY_CSRF_TOKEN", "").strip()
        if not addr or not token:
            ep = CACHE_DIR / "agy-ls-endpoint.json"
            if ep.exists():
                try:
                    d = json.loads(ep.read_text(encoding="utf-8"))
                    addr = addr or str(d.get("address") or "").strip()
                    token = token or str(d.get("token") or "").strip()
                except Exception:
                    return
        if not addr or not token:
            return
        try:
            req = urllib.request.Request(
                f"http://{addr}/product.v1.ConversationService/ListConversations",
                data=json.dumps({"pageSize": 40, "includeArchived": False}).encode("utf-8"),
                headers={
                    "Content-Type": "application/json",
                    "Connect-Protocol-Version": "1",
                    "x-antigravity-csrf-token": token,
                },
                method="POST",
            )
            with urllib.request.urlopen(req, timeout=0.85) as resp:
                data = json.loads(resp.read().decode("utf-8"))
            for conv in data.get("conversations") or []:
                cid = str(conv.get("id") or "")
                ann = conv.get("annotations") or {}
                st = conv.get("state") or {}
                ttl = clean_card_text(ann.get("title") or st.get("summary") or "")
                if cid and ttl:
                    self._ls_titles[cid] = ttl
        except Exception:
            pass

    def _refresh_codex_titles(self, index_path: Path = None) -> None:
        idx = index_path or (Path.home() / ".codex" / "session_index.jsonl")
        if not idx.exists():
            return
        try:
            mtime = idx.stat().st_mtime
            if mtime == self._codex_index_mtime:
                return
            self._codex_index_mtime = mtime
            titles = {}
            for line in idx.read_text(encoding="utf-8", errors="ignore").splitlines():
                line = line.strip()
                if not line:
                    continue
                try:
                    obj = json.loads(line)
                    sid = str(obj.get("id") or "")
                    name = clean_card_text(obj.get("thread_name") or obj.get("title") or "")
                    if sid and name:
                        titles[sid] = name
                except Exception:
                    continue
            self._codex_titles = titles
        except Exception:
            pass

    def _first_transcript_prompt(self, cid: str) -> str:
        if cid in self._transcript_titles:
            return self._transcript_titles[cid]
        tr = Path.home() / ".gemini" / "antigravity" / "brain" / cid / ".system_generated" / "logs" / "transcript.jsonl"
        found = ""
        if tr.exists():
            try:
                with tr.open("r", encoding="utf-8", errors="ignore") as fp:
                    for _ in range(40):
                        line = fp.readline(65536)
                        if not line:
                            break
                        obj = json.loads(line)
                        if obj.get("type") in ("USER_INPUT", "user_input", "user"):
                            txt = clean_card_text(obj.get("content") or obj.get("text") or "")
                            if txt:
                                found = txt[:90]
                                break
            except Exception:
                pass
        self._transcript_titles[cid] = found
        return found

    def _enrich_session_titles(self, sessions: list) -> None:
        """Fill missing conversationTitle from Antigravity LS / transcript or Codex index."""
        need_agy = False
        need_codex = False
        for s in sessions:
            if s.get("conversationTitle") or s.get("title"):
                continue
            src = (s.get("source") or "").lower()
            cid = str(s.get("id") or "")
            if "codex" in src or cid.startswith("codex:"):
                need_codex = True
            elif cid:
                need_agy = True

        if need_agy:
            self._refresh_ls_titles()
        if need_codex:
            self._refresh_codex_titles()

        for s in sessions:
            if s.get("conversationTitle") or s.get("title"):
                continue
            cid = str(s.get("id") or "")
            src = (s.get("source") or "").lower()
            if "codex" in src or cid.startswith("codex:"):
                raw_id = cid.split(":", 1)[1] if cid.startswith("codex:") else cid
                ttl = self._codex_titles.get(raw_id, "")
                if ttl:
                    s["conversationTitle"] = ttl
            elif cid:
                ttl = self._ls_titles.get(cid) or self._first_transcript_prompt(cid)
                if ttl:
                    s["conversationTitle"] = ttl

    def _sort_sessions(self, items: list) -> list:
        out = list(items)
        out.sort(
            key=lambda it: (
                STATUS_ORDER.get(str(it.get("status", "IDLE")).upper(), 99),
                0 if it.get("unread") else 1,
                -(float(it.get("updatedAt") or 0)),
            )
        )
        return out[:50]

    def _load_local_sessions(self) -> list:
        if not STATE_FILE.exists():
            return []
        try:
            data = json.loads(STATE_FILE.read_text(encoding="utf-8"))
            sessions = data.get("sessions", {}) if isinstance(data, dict) else {}
        except Exception:
            return []
        now = time.time()
        cutoff = now - 24 * 3600
        items = [
            it for it in sessions.values()
            if it.get("status") in ("RUNNING", "BG_WAIT", "ATTENTION") or float(it.get("updatedAt") or 0) >= cutoff
        ]
        return self._sort_sessions(items)

    def _load_local_todos(self) -> list:
        if self._daily_db is not None:
            try:
                now_dt = datetime.now()
                todos = self._daily_db.list_today_tasks()
                for t in todos:
                    t["due_state"] = self._daily_db.due_state(t, now_dt)
                return todos
            except Exception:
                pass
        if not DAILY_DB_PATH.exists():
            return []
        try:
            conn = sqlite3.connect(str(DAILY_DB_PATH), timeout=2.0)
            conn.row_factory = sqlite3.Row
            today = date.today().strftime("%Y-%m-%d")
            rows = conn.execute(
                "SELECT * FROM tasks WHERE status != 'archived' AND (task_date <= ? OR substr(completed_at,1,10)=?)",
                (today, today),
            ).fetchall()
            conn.close()
            return [dict(r) for r in rows]
        except Exception:
            return []

    def mark_session_read(self, cid: str) -> None:
        if not cid:
            return
        if self.hud_online:
            try:
                self._http_json("/api/session/focus", {"id": cid, "workspace": ""})
                return
            except Exception:
                pass
        if not STATE_FILE.exists():
            return
        try:
            with open(LOCK_FILE, "w", encoding="utf-8") as lock_fp:
                fcntl.flock(lock_fp.fileno(), fcntl.LOCK_EX)
                try:
                    data = json.loads(STATE_FILE.read_text(encoding="utf-8"))
                    sessions = data.get("sessions", {}) if isinstance(data, dict) else {}
                    if cid in sessions and sessions[cid].get("unread"):
                        sessions[cid]["unread"] = False
                        tmp = STATE_FILE.with_suffix(".tmp")
                        tmp.write_text(json.dumps({"updatedAt": time.time(), "sessions": sessions}, ensure_ascii=False, indent=2), encoding="utf-8")
                        os.replace(tmp, STATE_FILE)
                finally:
                    fcntl.flock(lock_fp.fileno(), fcntl.LOCK_UN)
        except Exception:
            pass

    def clear_finished_sessions(self) -> None:
        if self.hud_online:
            try:
                self._http_json("/api/sessions/clear", {})
                return
            except Exception:
                pass
        if not STATE_FILE.exists():
            return
        try:
            with open(LOCK_FILE, "w", encoding="utf-8") as lock_fp:
                fcntl.flock(lock_fp.fileno(), fcntl.LOCK_EX)
                try:
                    data = json.loads(STATE_FILE.read_text(encoding="utf-8"))
                    sessions = data.get("sessions", {}) if isinstance(data, dict) else {}
                    kept = {k: v for k, v in sessions.items() if v.get("status") in ("RUNNING", "BG_WAIT", "ATTENTION")}
                    tmp = STATE_FILE.with_suffix(".tmp")
                    tmp.write_text(json.dumps({"updatedAt": time.time(), "sessions": kept}, ensure_ascii=False, indent=2), encoding="utf-8")
                    os.replace(tmp, STATE_FILE)
                finally:
                    fcntl.flock(lock_fp.fileno(), fcntl.LOCK_UN)
        except Exception:
            pass

    def add_todo(self, title: str, priority: str = "P1", due_time: str = "", is_daily: bool = False) -> None:
        if self._daily_db is not None:
            self._daily_db.add_task(title, priority, due_time, is_daily=is_daily)
        elif self.hud_online:
            raw = f"{title} {due_time}".strip()
            self._http_json("/api/todo/add", {"title": raw, "prio": priority, "is_daily": is_daily})

    def update_todo(self, tid: int, title: str, priority: str, due_time: str, is_daily: bool) -> None:
        if self._daily_db is not None and hasattr(self._daily_db, "update_task"):
            self._daily_db.update_task(tid, title, priority, due_time, is_daily)

    def toggle_todo(self, tid: int) -> None:
        if self._daily_db is not None:
            self._daily_db.toggle_task(tid)
        elif self.hud_online:
            self._http_json("/api/todo/toggle", {"id": tid})

    def delete_todo(self, tid: int) -> None:
        if self._daily_db is not None:
            self._daily_db.delete_task(tid)
        elif self.hud_online:
            self._http_json("/api/todo/delete", {"id": tid})

    def snooze_todo(self, tid: int, minutes: int = 15) -> None:
        if self._daily_db is not None:
            self._daily_db.snooze_task(tid, minutes)

    def increment_pomo(self, tid: int) -> None:
        if self._daily_db is not None:
            self._daily_db.increment_pomo(tid)
        elif self.hud_online:
            self._http_json("/api/todo/pomo", {"id": tid})

    def clear_completed_todos(self) -> None:
        if self._daily_db is not None:
            self._daily_db.clear_completed_today()
        elif self.hud_online:
            self._http_json("/api/todo/clear", {})

    def open_daily_report(self, prefer_html: bool = True) -> str:
        """Open today's HTML or Markdown daily report (or HUD /reports/ index)."""
        opener = shutil.which("xdg-open") or shutil.which("code")
        if self.hud_online and prefer_html:
            try:
                req = urllib.request.Request(f"{self.hud_url}/reports/", method="GET")
                with urllib.request.urlopen(req, timeout=0.4) as r:
                    if 200 <= r.status < 300 and opener:
                        subprocess.Popen([opener, f"{self.hud_url}/reports/"], stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
                        return "已打开日报中心"
            except Exception:
                pass
        if self._daily_db is not None:
            day = self._daily_db.today_str()
            html_p = self._daily_db.DAILY_DIR / f"{day}.html"
            if prefer_html and html_p.exists():
                if opener:
                    subprocess.Popen([opener, str(html_p)], stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
                return f"已打开 {html_p.name}"
            md_p = self._daily_db.export_daily_markdown()
            ed = shutil.which("code") or opener
            if ed:
                subprocess.Popen([ed, str(md_p)], stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
            return f"已打开 {md_p.name}"
        return "未找到日报目录"

    def trigger_recap(self, polish_only: bool = False) -> str:
        recap_bin = Path.home() / ".local" / "bin" / "clawd-daily-recap"
        if not recap_bin.exists():
            return "未安装 clawd-daily-recap"
        cmd = [str(recap_bin), "--open"]
        if polish_only:
            cmd.insert(1, "--polish-only")
        subprocess.Popen(cmd, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        return "🎨 已派发 Antigravity 润色…" if polish_only else "✨ Codex 正在生成今日日报…"

    def check_reminders(self) -> dict:
        if self._daily_db is not None:
            try:
                return self._daily_db.check_and_fire_reminders()
            except Exception:
                pass
        return {"plan_needed": False, "nagged_ids": []}


DESK_FILTERS = [
    ("all", "未完成"),
    ("today", "今天"),
    ("follow", "跟进中"),
    ("done", "已完成"),
]


def filter_todos_by_desk(todos: list, meta_by_id: dict, filter_key: str, desk_date: str = "") -> list:
    """Filter todos using Desk metadata, matching macOS FloatingPanel/Desk.swift."""
    today_str = desk_date or date.today().strftime("%Y-%m-%d")
    out = []
    for t in todos:
        is_done = t.get("status") == "done"
        if filter_key == "done":
            if is_done:
                out.append(t)
            continue
        if is_done:
            continue
        if filter_key == "all":
            out.append(t)
        elif filter_key == "follow":
            m = meta_by_id.get(t.get("id"))
            if m and m.get("following"):
                out.append(t)
        elif filter_key == "today":
            m = meta_by_id.get(t.get("id"))
            if not m:
                out.append(t)
            else:
                due = str(m.get("due") or "")
                created = str(m.get("created") or "")
                if not due:
                    if created.startswith(today_str) or int(t.get("is_daily") or 0) != 0:
                        out.append(t)
                elif due[:10] <= today_str:
                    out.append(t)
    return out


class DeskBridge:
    """Optional bridge to ~/.gemini/config/scripts/clawd_desk.py (stdin/stdout JSON)."""

    def __init__(self, script_path: Path = None):
        self.script_path = Path(script_path) if script_path else (KIT_SCRIPTS_DIR / "clawd_desk.py")
        self.data = {"items": [], "tasks": [], "done": [], "sync": "", "date": "", "path": ""}
        self.meta_by_id = {}
        self.last_refresh = 0.0

    @property
    def available(self) -> bool:
        return self.script_path.exists()

    def _call(self, request: dict, timeout: float = 6.0) -> dict:
        if not self.available:
            return {}
        payload = json.dumps(request, ensure_ascii=False) + "\n"
        try:
            proc = subprocess.run(
                [sys.executable, "-IB", str(self.script_path)],
                input=payload,
                capture_output=True,
                text=True,
                timeout=timeout,
            )
            if proc.returncode != 0 or not proc.stdout.strip():
                return {}
            parsed = json.loads(proc.stdout)
            if isinstance(parsed, dict):
                self._ingest(parsed)
                return parsed
        except Exception:
            pass
        return {}

    def _ingest(self, parsed: dict) -> None:
        if "tasks" in parsed or "items" in parsed:
            self.data = {
                "items": parsed.get("items") or [],
                "tasks": parsed.get("tasks") or [],
                "done": parsed.get("done") or [],
                "sync": str(parsed.get("sync") or ""),
                "date": str(parsed.get("date") or ""),
                "path": str(parsed.get("path") or ""),
            }
            self.meta_by_id = {
                int(t["id"]): t for t in self.data["tasks"] if isinstance(t, dict) and "id" in t
            }
            self.last_refresh = time.time()

    def refresh(self, force: bool = False, min_interval: float = 12.0) -> dict:
        if not self.available:
            return self.data
        if not force and (time.time() - self.last_refresh) < min_interval:
            return self.data
        self._call({})
        return self.data

    def accept(self, source: str, version: str, title: str = "", level: str = "", due: str = "") -> dict:
        req = {"action": "accept", "source": source, "version": version}
        if title:
            req["title"] = title
        if level:
            req["level"] = level
        if due:
            req["due"] = due
        return self._call(req)

    def ignore(self, source: str, version: str) -> dict:
        return self._call({"action": "ignore", "source": source, "version": version})

    def toggle_follow(self, tid: int) -> dict:
        return self._call({"action": "follow", "id": str(tid)})

    def open_local_page(self) -> str:
        if not self.available:
            return "未安装本地收件箱扩展"
        if not self.data.get("path"):
            self.refresh(force=True)
        p = self.data.get("path") or ""
        if p and Path(p).exists():
            opener = shutil.which("xdg-open") or shutil.which("google-chrome") or shutil.which("firefox")
            if opener:
                subprocess.Popen([opener, p], stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
                return f"已打开 {Path(p).name}"
        return "未找到本地检索页"

    def open_source_url(self, url: str) -> str:
        u = (url or "").strip()
        if not u:
            return "无原文链接"
        if u.startswith(("https://", "http://", "feishu://")) or (
            u.startswith("file://") and u.lower().endswith((".html", ".htm"))
        ):
            opener = shutil.which("xdg-open")
            if opener:
                subprocess.Popen([opener, u], stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
                return "已打开原文链接"
        return "无法打开原文链接"
