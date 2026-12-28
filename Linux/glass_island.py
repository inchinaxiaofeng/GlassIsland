#!/usr/bin/env python3
"""Glass Island for Ubuntu / Linux (GTK3 + Cairo + Wnck).

Native Liquid Glass Dynamic Island floating panel for Clawd Studio Kit:
- Collapsed pill: Clawd mascot + running waveform + unread orange capsule + todo count
- Expanded panel: Light/Dark Liquid Glass, dual-tab (Sessions | Todos), project colors,
  smooth mouse-wheel scrolling, X11 Wnck window focus, Pomodoro timer, Tab/Esc shortcuts,
  and top-center/edge snapping with per-monitor position memory.
"""

import argparse
import math
import os
import sys
import time
from datetime import datetime
from pathlib import Path

import cairo
import gi

gi.require_version("Gtk", "3.0")
gi.require_version("Gdk", "3.0")
gi.require_version("Pango", "1.0")
gi.require_version("PangoCairo", "1.0")
from gi.repository import Gdk, GLib, Gtk, Pango, PangoCairo  # noqa: E402

try:
    gi.require_version("Wnck", "3.0")
    from gi.repository import Wnck  # noqa: E402
except Exception:
    Wnck = None

SCRIPT_DIR = Path(__file__).resolve().parent
if str(SCRIPT_DIR) not in sys.path:
    sys.path.insert(0, str(SCRIPT_DIR))

import data_bridge as db  # noqa: E402

PANEL_W = 406
PILL_W = 196
PILL_H = 38
SHADOW_PAD = 14
HEADER_H = 54
PROGRESS_H = 26
DESK_FILTER_H = 32
CAND_H = 68
POMO_H = 34
ROW_H = 60
ROW_GAP = 8
FOOTER_H = 52
MAX_LIST_H = 420
SNAP_THRESHOLD = 22

THEMES = {
    "light": {
        "panel_bg_top": (0.935, 0.955, 0.985, 0.86),
        "panel_bg_bot": (0.910, 0.935, 0.975, 0.89),
        "panel_rim": (1.0, 1.0, 1.0, 0.82),
        "panel_outer_rim": (0.64, 0.72, 0.82, 0.45),
        "pill_bg_top": (0.895, 0.905, 0.925, 0.86),
        "pill_bg_bot": (0.835, 0.848, 0.872, 0.91),
        "card_bg": (0.96, 0.97, 0.99, 0.56),
        "card_bg_hover": (1.0, 1.0, 1.0, 0.78),
        "card_bg_done": (0.94, 0.95, 0.97, 0.44),
        "card_border": (0.76, 0.81, 0.87, 0.55),
        "text_primary": (0.14, 0.16, 0.19, 0.96),
        "text_secondary": (0.42, 0.46, 0.52, 0.90),
        "text_muted": (0.55, 0.58, 0.64, 0.85),
        "seg_bg": (0.84, 0.87, 0.91, 0.62),
        "seg_active": (0.98, 0.99, 1.0, 0.92),
        "divider": (0.74, 0.79, 0.85, 0.42),
        "btn_glass": (0.96, 0.98, 1.0, 0.72),
        "btn_glass_hover": (1.0, 1.0, 1.0, 0.92),
        "unread_bg": (0.98, 0.93, 0.89, 0.72),
        "accent_orange": (0.945, 0.420, 0.220, 1.0),
        "accent_green": (0.125, 0.655, 0.445, 1.0),
        "accent_red": (0.860, 0.215, 0.235, 1.0),
        "accent_blue": (0.080, 0.460, 0.880, 1.0),
        "inbox_bg": (0.890, 0.945, 0.995, 0.78),
        "shadow": (0.12, 0.18, 0.28, 0.045),
    },
    "dark": {
        "panel_bg_top": (0.135, 0.155, 0.195, 0.88),
        "panel_bg_bot": (0.095, 0.112, 0.148, 0.92),
        "panel_rim": (1.0, 1.0, 1.0, 0.20),
        "panel_outer_rim": (0.05, 0.07, 0.10, 0.65),
        "pill_bg_top": (0.16, 0.18, 0.22, 0.88),
        "pill_bg_bot": (0.11, 0.13, 0.17, 0.92),
        "card_bg": (1.0, 1.0, 1.0, 0.07),
        "card_bg_hover": (1.0, 1.0, 1.0, 0.13),
        "card_bg_done": (1.0, 1.0, 1.0, 0.045),
        "card_border": (1.0, 1.0, 1.0, 0.13),
        "text_primary": (0.95, 0.96, 0.98, 0.96),
        "text_secondary": (0.72, 0.76, 0.83, 0.90),
        "text_muted": (0.56, 0.60, 0.68, 0.85),
        "seg_bg": (1.0, 1.0, 1.0, 0.08),
        "seg_active": (1.0, 1.0, 1.0, 0.18),
        "divider": (1.0, 1.0, 1.0, 0.11),
        "btn_glass": (1.0, 1.0, 1.0, 0.09),
        "btn_glass_hover": (1.0, 1.0, 1.0, 0.16),
        "unread_bg": (0.945, 0.420, 0.220, 0.14),
        "accent_orange": (0.985, 0.500, 0.295, 1.0),
        "accent_green": (0.280, 0.840, 0.600, 1.0),
        "accent_red": (0.980, 0.400, 0.430, 1.0),
        "accent_blue": (0.360, 0.740, 0.990, 1.0),
        "inbox_bg": (0.120, 0.280, 0.480, 0.28),
        "shadow": (0.0, 0.0, 0.0, 0.085),
    },
}


def rounded_rect(cr, x, y, w, h, r):
    r = min(r, w / 2.0, h / 2.0)
    cr.new_sub_path()
    cr.arc(x + w - r, y + r, r, -math.pi / 2, 0)
    cr.arc(x + w - r, y + h - r, r, 0, math.pi / 2)
    cr.arc(x + r, y + h - r, r, math.pi / 2, math.pi)
    cr.arc(x + r, y + r, r, math.pi, 3 * math.pi / 2)
    cr.close_path()


def focus_x11_window(session: dict, event_time: int = 0) -> bool:
    if Wnck is None:
        return False
    proj = db.project_short_name(session).lower()
    client = db.client_display_name(session).lower()
    if not proj:
        return False
    try:
        screen = Wnck.Screen.get_default()
        if screen is None:
            return False
        screen.force_update()
        windows = screen.get_windows()
    except Exception:
        return False

    best_win = None
    best_score = 0
    for w in windows:
        title = (w.get_name() or "").strip()
        if not title or "Glass Island" in title or "Clawd Studio" in title:
            continue
        t_low = title.lower()
        is_ide = any(k in t_low for k in ("antigravity", "visual studio code", " - code", "terminal", "codex"))
        score = 0
        if f" - {proj} - " in t_low or t_low.endswith(f" - {proj}"):
            score = 100 + (20 if is_ide else 0)
        elif proj in t_low:
            score = 50 + (20 if is_ide else 0)
        if score and client in t_low:
            score += 15
        if score > best_score:
            best_score = score
            best_win = w

    if best_win is None:
        return False
    ts = event_time or int(time.time())
    try:
        ws = best_win.get_workspace()
        if ws is not None:
            ws.activate(ts)
        if best_win.is_minimized():
            best_win.unminimize(ts)
        best_win.activate(ts)
        return True
    except Exception:
        return False


class TodoDialog(Gtk.Dialog):
    def __init__(self, parent, existing: dict = None):
        is_edit = existing is not None
        super().__init__(title="编辑待办" if is_edit else "添加任务", transient_for=parent, flags=0)
        self.set_default_size(370, 150)
        self.set_resizable(False)
        self.set_keep_above(True)
        self.add_button("取消", Gtk.ResponseType.CANCEL)
        ok = self.add_button("保存" if is_edit else "添加", Gtk.ResponseType.OK)
        ok.get_style_context().add_class("suggested-action")
        self.set_default_response(Gtk.ResponseType.OK)

        box = self.get_content_area()
        box.set_spacing(8)
        box.set_margin_top(12)
        box.set_margin_bottom(8)
        box.set_margin_start(14)
        box.set_margin_end(14)

        self.entry = Gtk.Entry()
        self.entry.set_placeholder_text("任务内容，如：提交设计稿 18:00 P0")
        self.entry.set_activates_default(True)
        if is_edit:
            self.entry.set_text(existing.get("title") or "")
        box.pack_start(self.entry, False, False, 0)

        row = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=8)
        self.prio_combo = Gtk.ComboBoxText()
        for p in ("P0", "P1", "P2"):
            self.prio_combo.append_text(p)
        self.prio_combo.set_active({"P0": 0, "P1": 1, "P2": 2}.get((existing or {}).get("priority", "P1"), 1))

        self.due_entry = Gtk.Entry()
        self.due_entry.set_placeholder_text("截止如 18:00")
        self.due_entry.set_width_chars(11)
        self.due_entry.set_activates_default(True)
        if is_edit and existing.get("due_time"):
            self.due_entry.set_text(existing["due_time"])

        row.pack_start(Gtk.Label(label="优先级:"), False, False, 0)
        row.pack_start(self.prio_combo, False, False, 0)
        row.pack_start(Gtk.Label(label="截止:"), False, False, 4)
        row.pack_start(self.due_entry, True, True, 0)
        box.pack_start(row, False, False, 0)

        self.daily_check = Gtk.CheckButton(label="🔁 每天重复")
        if is_edit and existing.get("is_daily"):
            self.daily_check.set_active(True)
        box.pack_start(self.daily_check, False, False, 2)
        self.show_all()

    def get_values(self) -> tuple:
        raw = self.entry.get_text().strip()
        prio = self.prio_combo.get_active_text() or "P1"
        due = self.due_entry.get_text().strip()
        if db.KIT_SCRIPTS_DIR.exists():
            try:
                import clawd_daily_db as cdb  # type: ignore
                title, p_prio, p_due = cdb.parse_quick_input(raw, default_prio=prio)
                return title, p_prio, (due or p_due), self.daily_check.get_active()
            except Exception:
                pass
        return raw, prio, due, self.daily_check.get_active()


class GlassIslandWindow(Gtk.Window):
    def __init__(self, hud_url: str = db.DEFAULT_HUD_URL, start_expanded: bool = False):
        super().__init__(type=Gtk.WindowType.TOPLEVEL)
        self.set_title("Glass Island")
        self.set_decorated(False)
        self.set_keep_above(True)
        self.set_skip_taskbar_hint(True)
        self.set_skip_pager_hint(True)
        self.set_app_paintable(True)
        self.set_resizable(False)
        self.stick()

        screen = self.get_screen()
        visual = screen.get_rgba_visual()
        if visual is not None and screen.is_composited():
            self.set_visual(visual)

        self.bridge = db.KitDataBridge(hud_url=hud_url)
        self.desk = db.DeskBridge()
        self.desk_filter = "all"
        self.transitions = db.TransitionTracker()
        self.theme_name = db.load_theme_pref()

        self.sessions, self.todos = self.bridge.fetch_state()
        if self.desk.available:
            self.desk.refresh(force=True)
        self.transitions.update(self.sessions)
        self.expanded = start_expanded
        self.active_tab = "sessions"
        self.phase = 0.0
        self.last_poll = time.time()
        self.last_remind = 0.0

        # Scroll & focus timer
        self.scroll_y = {"sessions": 0.0, "todos": 0.0}
        self.max_scroll = {"sessions": 0.0, "todos": 0.0}
        self.pomo_task_id = None
        self.pomo_task_title = ""
        self.pomo_end_ts = 0.0
        self.toast_text = ""
        self.toast_until = 0.0

        # Pointer / drag
        self.pressing = False
        self.moved = False
        self.press_root = (0, 0)
        self.drag_offset = (0, 0)

        # Hitboxes
        self.pill_todo_rect = (0, 0, 0, 0)
        self.header_rect = (0, 0, 0, 0)
        self.tab_sess_rect = (0, 0, 0, 0)
        self.tab_todo_rect = (0, 0, 0, 0)
        self.collapse_rect = (0, 0, 0, 0)
        self.add_btn_rect = (0, 0, 0, 0)
        self.desk_btn_rect = (0, 0, 0, 0)
        self.report_btn_rect = (0, 0, 0, 0)
        self.theme_btn_rect = (0, 0, 0, 0)
        self.pomo_stop_rect = (0, 0, 0, 0)
        self.desk_filter_rects = []
        self.cand_rects = []
        self.session_rects = []
        self.todo_rects = []
        self.hover_tag = ""
        self.hover_idx = -1

        self.area = Gtk.DrawingArea()
        self.area.set_events(
            Gdk.EventMask.BUTTON_PRESS_MASK
            | Gdk.EventMask.BUTTON_RELEASE_MASK
            | Gdk.EventMask.POINTER_MOTION_MASK
            | Gdk.EventMask.LEAVE_NOTIFY_MASK
            | Gdk.EventMask.SCROLL_MASK
            | Gdk.EventMask.SMOOTH_SCROLL_MASK
        )
        self.area.connect("draw", self.on_draw)
        self.area.connect("button-press-event", self.on_button_press)
        self.area.connect("button-release-event", self.on_button_release)
        self.area.connect("motion-notify-event", self.on_motion)
        self.area.connect("leave-notify-event", self.on_leave)
        self.area.connect("scroll-event", self.on_scroll)
        self.add(self.area)

        self.connect("key-press-event", self.on_key_press)
        self.connect("destroy", Gtk.main_quit)

        self._update_size()
        self._restore_or_center_position()
        GLib.timeout_add(60, self.on_tick)

    def _theme(self) -> dict:
        return THEMES.get(self.theme_name, THEMES["light"])

    def _is_dark(self) -> bool:
        return self.theme_name == "dark"

    def _monitor_geom(self):
        disp = Gdk.Display.get_default()
        if disp is None:
            return (0, 0, 1920, 1080, "default")
        mon = disp.get_primary_monitor() or disp.get_monitor(0)
        if self.get_window():
            m2 = disp.get_monitor_at_window(self.get_window())
            if m2 is not None:
                mon = m2
        g = mon.get_workarea()
        key = f"{g.x}_{g.y}_{g.width}x{g.height}"
        return (g.x, g.y, g.width, g.height, key)

    def _restore_or_center_position(self):
        mx, my, mw, mh, mkey = self._monitor_geom()
        sx, sy = db.load_position_pref(mkey)
        w, _ = self._calc_size()
        if sx is not None and sy is not None and mx - 40 <= sx <= mx + mw - 40 and my - 20 <= sy <= my + mh - 40:
            self.move(sx, sy)
        else:
            self.move(mx + (mw - w) // 2, my + 8)

    def _reset_to_top_center(self):
        mx, my, mw, _, mkey = self._monitor_geom()
        w, _ = self._calc_size()
        nx, ny = mx + (mw - w) // 2, my + 8
        self.move(nx, ny)
        db.save_position_pref(nx, ny, mkey)

    def _snap_and_save_position(self):
        mx, my, mw, mh, mkey = self._monitor_geom()
        x, y = self.get_position()
        w, h = self.get_size()
        center_x = mx + (mw - w) // 2
        if abs(x - center_x) <= SNAP_THRESHOLD:
            x = center_x
        elif abs(x - mx) <= SNAP_THRESHOLD:
            x = mx + 6
        elif abs((x + w) - (mx + mw)) <= SNAP_THRESHOLD:
            x = mx + mw - w - 6
        if abs(y - my) <= SNAP_THRESHOLD:
            y = my + 6
        self.move(x, y)
        db.save_position_pref(x, y, mkey)

    def _pomo_active(self) -> bool:
        return self.pomo_end_ts > time.time()

    def _measure_todo_h(self, title: str) -> int:
        max_w = PANEL_W - SHADOW_PAD * 2 - 128
        layout = self.area.create_pango_layout(title or "")
        layout.set_font_description(Pango.FontDescription("Noto Sans CJK SC Medium 9.4"))
        layout.set_width(int(max_w * Pango.SCALE))
        layout.set_wrap(Pango.WrapMode.WORD_CHAR)
        layout.set_ellipsize(Pango.EllipsizeMode.END)
        layout.set_height(-3)
        _, h_px = layout.get_pixel_size()
        return max(18, min(58, h_px))

    def _todo_card_h(self, t: dict) -> int:
        return max(56, 10 + self._measure_todo_h(t.get("title") or "") + 26)

    def _session_card_h(self, s: dict) -> int:
        _, preview = db.session_title_and_preview(s)
        return 78 if preview else ROW_H

    def _visible_todos(self) -> list:
        if not self.desk.available:
            return self.todos
        return db.filter_todos_by_desk(
            self.todos, self.desk.meta_by_id, self.desk_filter, self.desk.data.get("date", "")
        )

    def _calc_content_and_view_h(self, tab: str) -> tuple:
        if tab == "sessions":
            if not self.sessions:
                content_h = ROW_H
            else:
                content_h = sum(self._session_card_h(s) for s in self.sessions) + max(0, len(self.sessions) - 1) * ROW_GAP
        else:
            cands = self.desk.data.get("items", []) if self.desk.available else []
            vis_todos = self._visible_todos()
            heights = [CAND_H] * len(cands) + [self._todo_card_h(t) for t in vis_todos]
            if not heights:
                content_h = ROW_H
            else:
                content_h = sum(heights) + max(0, len(heights) - 1) * ROW_GAP
        return content_h, min(content_h, MAX_LIST_H)

    def _calc_size(self) -> tuple:
        if not self.expanded:
            extra_w = 56 if self._pomo_active() else 0
            if self.desk.available and self.desk.data.get("items"):
                extra_w += 48
            return (PILL_W + extra_w + SHADOW_PAD * 2, PILL_H + SHADOW_PAD * 2)
        extra = 0
        if self._pomo_active():
            extra += POMO_H + 8
        if self.active_tab == "todos":
            extra += PROGRESS_H
            if self.desk.available:
                extra += DESK_FILTER_H
        content_h, view_h = self._calc_content_and_view_h(self.active_tab)
        ms = max(0.0, float(content_h - view_h))
        self.max_scroll[self.active_tab] = ms
        if self.scroll_y[self.active_tab] > ms:
            self.scroll_y[self.active_tab] = ms
        return (PANEL_W, SHADOW_PAD * 2 + HEADER_H + extra + view_h + 10 + FOOTER_H)

    def _update_size(self, keep_center: bool = False):
        old_w, _ = self.get_size()
        ox, oy = self.get_position() if keep_center else (0, 0)
        w, h = self._calc_size()
        self.set_size_request(w, h)
        self.resize(w, h)
        if keep_center and old_w > 0 and old_w != w:
            mx, my, mw, _, _ = self._monitor_geom()
            nx = max(mx + 4, min(mx + mw - w - 4, ox + (old_w - w) // 2))
            self.move(nx, oy)

    def _set_expanded(self, expanded: bool, tab: str = None):
        if tab:
            self.active_tab = tab
        self.expanded = expanded
        self.set_accept_focus(expanded)
        self.hover_tag = ""
        self.hover_idx = -1
        self._update_size(keep_center=True)
        self.area.queue_draw()

    def _show_toast(self, msg: str, sec: float = 2.6):
        self.toast_text = msg
        self.toast_until = time.time() + sec
        self.area.queue_draw()

    def _toggle_theme(self):
        self.theme_name = "dark" if self.theme_name == "light" else "light"
        db.save_theme_pref(self.theme_name)
        self.area.queue_draw()

    def _open_todo_dialog(self, existing: dict = None):
        dlg = TodoDialog(self, existing=existing)
        if dlg.run() == Gtk.ResponseType.OK:
            title, prio, due, is_daily = dlg.get_values()
            if title:
                if existing is not None:
                    self.bridge.update_todo(existing["id"], title, prio, due, is_daily)
                    self._show_toast("✔ 已更新任务")
                else:
                    self.bridge.add_todo(title, prio, due, is_daily=is_daily)
                    self.active_tab = "todos"
                    self._show_toast("✔ 已添加任务")
                self.sessions, self.todos = self.bridge.fetch_state()
                self._update_size()
        dlg.destroy()

    def on_tick(self) -> bool:
        now = time.time()
        reloaded = False
        if self.pomo_task_id is not None and now >= self.pomo_end_ts:
            tid = self.pomo_task_id
            self.pomo_task_id = None
            self.pomo_end_ts = 0.0
            self.bridge.increment_pomo(tid)
            self._show_toast("🍅 25 分钟专注完成！")
            self._update_size()
            reloaded = True

        if now - self.last_poll >= 1.0:
            self.sessions, self.todos = self.bridge.fetch_state()
            if self.desk.available:
                self.desk.refresh(min_interval=12.0 if self.expanded else 55.0)
            self.transitions.update(self.sessions, now)
            self._update_size()
            self.last_poll = now
            reloaded = True

        if now - self.last_remind >= 15.0:
            self.bridge.check_reminders()
            self.last_remind = now

        flashes = self.transitions.active_flashes(now)
        any_running = any(s.get("status") in ("RUNNING", "BG_WAIT", "ATTENTION") for s in self.sessions)
        if any_running or any(flashes.values()) or self._pomo_active() or now < self.toast_until:
            self.phase = (self.phase + 0.16) % (2 * math.pi * 100)
            self.area.queue_draw()
        elif reloaded:
            self.area.queue_draw()
        return True

    def on_key_press(self, widget, event):
        if not self.expanded:
            return False
        key = Gdk.keyval_name(event.keyval)
        ctrl = bool(event.state & Gdk.ModifierType.CONTROL_MASK)
        if key == "Escape":
            self._set_expanded(False)
            return True
        if key in ("Tab", "ISO_Left_Tab"):
            self.active_tab = "todos" if self.active_tab == "sessions" else "sessions"
            self._update_size()
            self.area.queue_draw()
            return True
        if ctrl and key == "1":
            self.active_tab = "sessions"
            self._update_size()
            self.area.queue_draw()
            return True
        if ctrl and key == "2":
            self.active_tab = "todos"
            self._update_size()
            self.area.queue_draw()
            return True
        if ctrl and key in ("t", "T"):
            self._toggle_theme()
            return True
        return False

    def on_scroll(self, widget, event):
        if not self.expanded:
            return False
        tab = self.active_tab
        ms = self.max_scroll.get(tab, 0.0)
        if ms <= 0:
            return False
        delta = 0.0
        if event.direction == Gdk.ScrollDirection.UP:
            delta = -42.0
        elif event.direction == Gdk.ScrollDirection.DOWN:
            delta = 42.0
        elif event.direction == Gdk.ScrollDirection.SMOOTH:
            ok, _, dy = event.get_scroll_deltas()
            if ok:
                delta = dy * 38.0
        if delta != 0.0:
            cur = self.scroll_y.get(tab, 0.0)
            nxt = max(0.0, min(ms, cur + delta))
            if nxt != cur:
                self.scroll_y[tab] = nxt
                self.area.queue_draw()
            return True
        return False

    def _in(self, x, y, r) -> bool:
        return r[0] <= x <= r[0] + r[2] and r[1] <= y <= r[1] + r[3]

    def on_button_press(self, widget, event):
        if event.button == 3:
            if self.expanded and self.active_tab == "sessions":
                for rect, s in self.session_rects:
                    if self._in(event.x, event.y, rect):
                        self._show_session_menu(event, s)
                        return True
            if self.expanded and self.active_tab == "todos":
                for rect, _, _, t in self.todo_rects:
                    if self._in(event.x, event.y, rect):
                        self._show_todo_menu(event, t)
                        return True
            self._show_main_menu(event)
            return True

        if event.button == 1:
            if self.expanded:
                if self._in(event.x, event.y, self.collapse_rect):
                    self._set_expanded(False)
                    return True
                if self._in(event.x, event.y, self.tab_sess_rect):
                    self.active_tab = "sessions"
                    self._update_size()
                    self.area.queue_draw()
                    return True
                if self._in(event.x, event.y, self.tab_todo_rect):
                    self.active_tab = "todos"
                    self._update_size()
                    self.area.queue_draw()
                    return True
                if self._in(event.x, event.y, self.add_btn_rect):
                    self._open_todo_dialog()
                    return True
                if self._in(event.x, event.y, self.desk_btn_rect):
                    self._show_toast(self.desk.open_local_page())
                    return True
                if self._in(event.x, event.y, self.report_btn_rect):
                    self._show_toast(self.bridge.open_daily_report(prefer_html=True))
                    return True
                if self._in(event.x, event.y, self.theme_btn_rect):
                    self._toggle_theme()
                    return True
                if self.active_tab == "todos":
                    for rect, fkey in self.desk_filter_rects:
                        if self._in(event.x, event.y, rect):
                            self.desk_filter = fkey
                            self.scroll_y["todos"] = 0.0
                            self._update_size()
                            self.area.queue_draw()
                            return True
                    for card_r, acc_r, ign_r, item in self.cand_rects:
                        if self._in(event.x, event.y, acc_r):
                            self.desk.accept(item.get("source", ""), item.get("version", ""))
                            self._refresh_now()
                            self._show_toast("✔ 已加入待办")
                            return True
                        if self._in(event.x, event.y, ign_r):
                            self.desk.ignore(item.get("source", ""), item.get("version", ""))
                            self._refresh_now()
                            self._show_toast("已忽略该候选")
                            return True
                        if self._in(event.x, event.y, card_r) and item.get("url"):
                            self._show_toast(self.desk.open_source_url(item["url"]))
                            return True
                if self._pomo_active() and self._in(event.x, event.y, self.pomo_stop_rect):
                    self.pomo_task_id = None
                    self.pomo_end_ts = 0.0
                    self._update_size()
                    self.area.queue_draw()
                    return True

            self.pressing = True
            self.moved = False
            self.press_root = (event.x_root, event.y_root)
            wx, wy = self.get_position()
            self.drag_offset = (event.x_root - wx, event.y_root - wy)
            return True
        return False

    def on_button_release(self, widget, event):
        if event.button != 1 or not self.pressing:
            return False
        self.pressing = False
        if self.moved:
            self._snap_and_save_position()
            return True

        # Crisp click
        if not self.expanded:
            target_tab = "todos" if self._in(event.x, event.y, self.pill_todo_rect) else "sessions"
            self._set_expanded(True, tab=target_tab)
            return True

        if self._in(event.x, event.y, self.header_rect):
            self._set_expanded(False)
            return True

        if self.active_tab == "sessions":
            for rect, s in self.session_rects:
                if self._in(event.x, event.y, rect):
                    self.bridge.mark_session_read(str(s.get("id") or ""))
                    s["unread"] = False
                    if focus_x11_window(s, event.time):
                        self._set_expanded(False)
                    else:
                        self.area.queue_draw()
                    return True
        else:
            for card_r, _, pomo_r, t in self.todo_rects:
                if self._in(event.x, event.y, pomo_r) and t["status"] == "todo":
                    self.pomo_task_id = t["id"]
                    self.pomo_task_title = t["title"]
                    self.pomo_end_ts = time.time() + 25 * 60
                    self._update_size()
                    self.area.queue_draw()
                    return True
                if self._in(event.x, event.y, card_r):
                    self.bridge.toggle_todo(t["id"])
                    self.sessions, self.todos = self.bridge.fetch_state()
                    self._update_size()
                    self.area.queue_draw()
                    return True
        return True

    def on_motion(self, widget, event):
        if self.pressing:
            if abs(event.x_root - self.press_root[0]) > 4 or abs(event.y_root - self.press_root[1]) > 4:
                self.moved = True
            if self.moved:
                self.move(int(event.x_root - self.drag_offset[0]), int(event.y_root - self.drag_offset[1]))
                return True

        tag, idx = "", -1
        tip = None
        if not self.expanded:
            tag = "pill"
        else:
            for name, rect in (
                ("collapse", self.collapse_rect),
                ("tab_sess", self.tab_sess_rect),
                ("tab_todo", self.tab_todo_rect),
                ("add_btn", self.add_btn_rect),
                ("desk_btn", self.desk_btn_rect),
                ("report_btn", self.report_btn_rect),
                ("theme_btn", self.theme_btn_rect),
                ("pomo_stop", self.pomo_stop_rect),
            ):
                if self._in(event.x, event.y, rect):
                    tag = name
                    if name == "desk_btn":
                        tip = "打开本地待办检索页与工作总结"
                    break
            if not tag and self.active_tab == "todos":
                for i, (r, fkey) in enumerate(self.desk_filter_rects):
                    if self._in(event.x, event.y, r):
                        tag, idx = "desk_filter", i
                        break
            if not tag and self.active_tab == "todos":
                for i, (r, ar, ir, item) in enumerate(self.cand_rects):
                    if self._in(event.x, event.y, ar):
                        tag, idx, tip = "cand_acc", i, "确认加入正式待办"
                        break
                    if self._in(event.x, event.y, ir):
                        tag, idx, tip = "cand_ign", i, "忽略此候选"
                        break
                    if self._in(event.x, event.y, r):
                        tag, idx = "cand_card", i
                        tip = f"[待确认] {item.get('title','')}\n{item.get('origin','')} {item.get('note','')}".strip()
                        break
            if not tag and self.active_tab == "sessions":
                for i, (r, s) in enumerate(self.session_rects):
                    if self._in(event.x, event.y, r):
                        tag, idx = "sess_card", i
                        ttl, prev = db.session_title_and_preview(s)
                        tip = f"{db.client_display_name(s)} · {db.project_short_name(s) or '-'}\n{ttl}" + (f"\n{prev}" if prev else "")
                        break
            elif not tag and self.active_tab == "todos":
                for i, (r, _, pr, t) in enumerate(self.todo_rects):
                    if self._in(event.x, event.y, pr) and t["status"] == "todo":
                        tag, idx = "todo_pomo", i
                        tip = "开始 25 分钟专注"
                        break
                    if self._in(event.x, event.y, r):
                        tag, idx = "todo_card", i
                        tip = f"[{t.get('priority','P1')}] {t.get('title','')}" + (f"\n截止 {t['due_time']}" if t.get("due_time") else "")
                        break

        if tag != self.hover_tag or idx != self.hover_idx:
            self.hover_tag, self.hover_idx = tag, idx
            if self.get_window():
                c = Gdk.Cursor.new_from_name(self.get_display(), "pointer" if tag else "default")
                self.get_window().set_cursor(c)
            self.area.set_tooltip_text(tip)
            self.area.queue_draw()
        return False

    def on_leave(self, widget, event):
        if self.hover_tag or self.hover_idx != -1:
            self.hover_tag, self.hover_idx = "", -1
            if self.get_window():
                self.get_window().set_cursor(None)
            self.area.queue_draw()
        return False

    def _show_session_menu(self, event, s: dict):
        menu = Gtk.Menu()
        i1 = Gtk.MenuItem(label="✔ 标为已读")
        i1.connect("activate", lambda *_: (self.bridge.mark_session_read(str(s.get("id") or "")), self._refresh_now()))
        menu.append(i1)
        cmd = db.resume_command_for_session(s)
        i2 = Gtk.MenuItem(label="📋 复制恢复命令")
        i2.connect("activate", lambda *_: self._show_toast("📋 已复制恢复命令" if db.copy_to_clipboard(cmd) else "复制失败"))
        menu.append(i2)
        menu.show_all()
        menu.popup_at_pointer(event)

    def _show_todo_menu(self, event, t: dict):
        menu = Gtk.Menu()
        items = [
            ("✏️ 编辑任务", lambda: self._open_todo_dialog(t)),
            ("🍅 开始 25 分钟专注", lambda: self._start_pomo(t)),
            ("⏰ 15 分钟后再催", lambda: (self.bridge.snooze_todo(t["id"], 15), self._show_toast("⏰ 已推迟 15 分钟"))),
        ]
        if self.desk.available:
            meta = self.desk.meta_by_id.get(t["id"]) or {}
            is_f = bool(meta.get("following"))
            items.append((
                "☆ 取消跟进" if is_f else "⭐ 标记跟进",
                lambda: (self.desk.toggle_follow(t["id"]), self._refresh_now(), self._show_toast("已取消跟进" if is_f else "⭐ 已加入跟进中")),
            ))
            if meta.get("url"):
                items.append(("🔗 打开原文链接", lambda u=meta["url"]: self._show_toast(self.desk.open_source_url(u))))
        items.append(("🗑 删除任务", lambda: (self.bridge.delete_todo(t["id"]), self._refresh_now())))
        for label, cb in items:
            it = Gtk.MenuItem(label=label)
            it.connect("activate", lambda *_, fn=cb: fn())
            menu.append(it)
        menu.show_all()
        menu.popup_at_pointer(event)

    def _start_pomo(self, t: dict):
        self.pomo_task_id = t["id"]
        self.pomo_task_title = t["title"]
        self.pomo_end_ts = time.time() + 25 * 60
        self._update_size()
        self.area.queue_draw()

    def _show_main_menu(self, event):
        menu = Gtk.Menu()
        items = [
            ("展开面板" if not self.expanded else "收起灵动岛", lambda: self._set_expanded(not self.expanded)),
            ("切换深色/浅色液态玻璃 (Ctrl+T)", self._toggle_theme),
            ("移回屏幕顶部居中", self._reset_to_top_center),
            ("🌐 打开今日可视化日报", lambda: self._show_toast(self.bridge.open_daily_report(True))),
            ("📝 打开今日 Markdown 日报", lambda: self._show_toast(self.bridge.open_daily_report(False))),
            ("🎨 派发 Antigravity 润色与前沿检索", lambda: self._show_toast(self.bridge.trigger_recap(True))),
            ("✨ 立即用 Codex 总结今日", lambda: self._show_toast(self.bridge.trigger_recap(False))),
            ("🧹 清理已完成", lambda: (self.bridge.clear_finished_sessions() if self.active_tab == "sessions" else self.bridge.clear_completed_todos(), self._refresh_now())),
        ]
        if self.desk.available:
            items.insert(3, ("📊 打开本地待办检索页 / 工作总结", lambda: self._show_toast(self.desk.open_local_page())))
        for label, cb in items:
            it = Gtk.MenuItem(label=label)
            it.connect("activate", lambda *_, fn=cb: fn())
            menu.append(it)
        menu.append(Gtk.SeparatorMenuItem())
        q = Gtk.MenuItem(label="退出 Glass Island")
        q.connect("activate", lambda *_: Gtk.main_quit())
        menu.append(q)
        menu.show_all()
        menu.popup_at_pointer(event)

    def _refresh_now(self):
        self.sessions, self.todos = self.bridge.fetch_state()
        if self.desk.available:
            self.desk.refresh(force=True)
        self._update_size()
        self.area.queue_draw()

    # ---------- Drawing Primitives ----------
    def _measure_text_w(self, cr, text, font_desc) -> float:
        layout = PangoCairo.create_layout(cr)
        layout.set_font_description(Pango.FontDescription(font_desc))
        layout.set_text(text, -1)
        w_px, _ = layout.get_pixel_size()
        return float(w_px)

    def _draw_text(self, cr, text, x, y, font_desc, color, max_w=None, align="left", strikethrough=False, max_lines=1):
        layout = PangoCairo.create_layout(cr)
        layout.set_font_description(Pango.FontDescription(font_desc))
        layout.set_text(text, -1)
        if strikethrough:
            attrs = Pango.AttrList()
            attrs.insert(Pango.attr_strikethrough_new(True))
            layout.set_attributes(attrs)
        if max_w is not None:
            layout.set_width(int(max_w * Pango.SCALE))
            layout.set_ellipsize(Pango.EllipsizeMode.END)
            if max_lines > 1:
                layout.set_wrap(Pango.WrapMode.WORD_CHAR)
                layout.set_height(-max_lines)
        if align == "right":
            layout.set_alignment(Pango.Alignment.RIGHT)
        elif align == "center":
            layout.set_alignment(Pango.Alignment.CENTER)
        cr.set_source_rgba(*color)
        cr.move_to(x, y)
        PangoCairo.show_layout(cr, layout)
        cr.new_path()

    def _draw_clawd_icon(self, cr, x, y, scale=0.85):
        cr.save()
        cr.translate(x, y)
        cr.scale(scale, scale)
        cr.set_source_rgba(0.945, 0.420, 0.220, 1.0)
        rounded_rect(cr, 4, 2, 18, 12, 3.2)
        cr.fill()
        rounded_rect(cr, 0.5, 5.5, 3.5, 5.5, 1.2)
        rounded_rect(cr, 22, 5.5, 3.5, 5.5, 1.2)
        cr.fill()
        for lx in (6, 10.2, 14.3, 18.2):
            rounded_rect(cr, lx, 13.5, 2.5, 4.2, 1.0)
            cr.fill()
        cr.set_source_rgba(0.12, 0.12, 0.13, 1.0)
        rounded_rect(cr, 8.5, 6.2, 2.2, 2.8, 0.8)
        rounded_rect(cr, 15.3, 6.2, 2.2, 2.8, 0.8)
        cr.fill()
        cr.restore()

    def _draw_waveform(self, cr, cx, cy, color, animated=True):
        heights = [5, 10, 14, 9, 5]
        cr.save()
        cr.set_source_rgba(*color)
        cr.set_line_width(2.0)
        cr.set_line_cap(cairo.LINE_CAP_ROUND)
        for i, h0 in enumerate(heights):
            h = h0 * (0.65 + 0.35 * abs(math.sin(self.phase * 1.3 + i * 0.9))) if animated else h0 * 0.85
            bx = cx - 8 + i * 4
            cr.move_to(bx, cy - h / 2.0)
            cr.line_to(bx, cy + h / 2.0)
            cr.stroke()
        cr.restore()

    def _draw_glass_surface(self, cr, x, y, w, h, r, top_c, bot_c, th):
        for i in range(5, 0, -1):
            rounded_rect(cr, x - i + 1, y - i + 3, w + i * 2, h + i * 2, r + i)
            cr.set_source_rgba(*th["shadow"])
            cr.fill()

        grad = cairo.LinearGradient(x, y, x, y + h)
        grad.add_color_stop_rgba(0.0, *top_c)
        grad.add_color_stop_rgba(1.0, *bot_c)
        rounded_rect(cr, x, y, w, h, r)
        cr.set_source(grad)
        cr.fill()

        # Subtle liquid-glass inner top specular sheen
        cr.save()
        rounded_rect(cr, x + 1, y + 1, w - 2, h - 2, max(1, r - 1))
        cr.clip()
        sheen = cairo.LinearGradient(x, y, x, y + min(42, h * 0.55))
        sheen.add_color_stop_rgba(0.0, 1.0, 1.0, 1.0, 0.14 if self._is_dark() else 0.42)
        sheen.add_color_stop_rgba(1.0, 1.0, 1.0, 1.0, 0.0)
        cr.rectangle(x, y, w, min(42, h * 0.55))
        cr.set_source(sheen)
        cr.fill()
        cr.restore()

        # Crisp inner rim + outer rim
        rounded_rect(cr, x + 1.0, y + 1.0, w - 2, h - 2, max(1, r - 1))
        cr.set_source_rgba(*th["panel_rim"])
        cr.set_line_width(1.2)
        cr.stroke()
        rounded_rect(cr, x + 0.5, y + 0.5, w - 1, h - 1, r)
        cr.set_source_rgba(*th["panel_outer_rim"])
        cr.set_line_width(0.8)
        cr.stroke()

    def _draw_scrollbar(self, cr, tx, top, vh, ch, sy, th):
        if ch <= vh + 1:
            return
        th_h = max(26.0, vh * (vh / ch))
        ratio = sy / max(1.0, ch - vh)
        ty = top + ratio * (vh - th_h)
        rounded_rect(cr, tx, top, 4.0, vh, 2.0)
        cr.set_source_rgba(*th["divider"])
        cr.fill()
        rounded_rect(cr, tx, ty, 4.0, th_h, 2.0)
        cr.set_source_rgba(*th["accent_orange"][:3], 0.60)
        cr.fill()

    def _draw_text_centered_y(self, cr, text, x, cy, font_desc, color):
        layout = PangoCairo.create_layout(cr)
        layout.set_font_description(Pango.FontDescription(font_desc))
        layout.set_text(text, -1)
        _, h_px = layout.get_pixel_size()
        cr.save()
        cr.new_path()
        cr.set_source_rgba(*color)
        cr.move_to(x, cy - h_px / 2.0)
        PangoCairo.show_layout(cr, layout)
        cr.new_path()
        cr.restore()

    def _draw_tray_icon(self, cr, cx, cy, color):
        """Draw macOS-style tray.fill inbox icon centered at (cx, cy)."""
        cr.save()
        cr.new_path()
        cr.set_source_rgba(*color)
        # Outer tray outline (top trapezoid)
        cr.set_line_width(1.45)
        cr.set_line_join(cairo.LINE_JOIN_ROUND)
        cr.move_to(cx - 5.2, cy - 4.4)
        cr.line_to(cx + 5.2, cy - 4.4)
        cr.line_to(cx + 7.2, cy + 0.2)
        cr.line_to(cx + 7.2, cy + 4.4)
        cr.line_to(cx - 7.2, cy + 4.4)
        cr.line_to(cx - 7.2, cy + 0.2)
        cr.close_path()
        cr.stroke()
        # Filled lower tray body with center dip
        cr.new_path()
        cr.move_to(cx - 7.2, cy + 0.2)
        cr.line_to(cx - 2.6, cy + 0.2)
        cr.arc_negative(cx, cy + 0.2, 2.6, math.pi, 0)
        cr.line_to(cx + 7.2, cy + 0.2)
        cr.line_to(cx + 7.2, cy + 4.4)
        cr.line_to(cx - 7.2, cy + 4.4)
        cr.close_path()
        cr.fill()
        cr.restore()

    def _draw_checklist_icon(self, cr, cx, cy, color):
        """Draw macOS-style checklist icon (top checked circle + bottom hollow circle)."""
        cr.save()
        cr.set_source_rgba(*color)
        cr.set_line_cap(cairo.LINE_CAP_ROUND)
        # Top filled circle with checkmark
        cr.new_path()
        cr.arc(cx - 4.5, cy - 4.0, 3.0, 0, 2 * math.pi)
        cr.fill()
        cr.set_source_rgba(1.0, 1.0, 1.0, 0.95)
        cr.set_line_width(1.2)
        cr.move_to(cx - 5.8, cy - 4.0)
        cr.line_to(cx - 4.7, cy - 2.9)
        cr.line_to(cx - 3.0, cy - 5.0)
        cr.stroke()
        # Top horizontal line
        cr.set_source_rgba(*color)
        cr.set_line_width(1.6)
        cr.move_to(cx + 0.5, cy - 4.0)
        cr.line_to(cx + 7.2, cy - 4.0)
        cr.stroke()
        # Bottom hollow circle
        cr.new_path()
        cr.arc(cx - 4.5, cy + 4.0, 2.7, 0, 2 * math.pi)
        cr.set_line_width(1.45)
        cr.stroke()
        # Bottom horizontal line
        cr.set_line_width(1.6)
        cr.move_to(cx + 0.5, cy + 4.0)
        cr.line_to(cx + 7.2, cy + 4.0)
        cr.stroke()
        cr.restore()

    def _draw_envelope_icon(self, cr, cx, cy, color):
        """Draw crisp vector envelope icon for Desk inbox candidates."""
        cr.save()
        cr.new_path()
        rounded_rect(cr, cx - 6.8, cy - 4.6, 13.6, 9.2, 1.8)
        cr.set_source_rgba(*color)
        cr.fill()
        cr.new_path()
        cr.move_to(cx - 5.6, cy - 3.4)
        cr.line_to(cx, cy + 0.8)
        cr.line_to(cx + 5.6, cy - 3.4)
        cr.set_source_rgba(1.0, 1.0, 1.0, 0.95)
        cr.set_line_width(1.25)
        cr.set_line_join(cairo.LINE_JOIN_ROUND)
        cr.stroke()
        cr.restore()

    def _draw_collapsed_pill(self, cr, w, h, th):
        x, y = SHADOW_PAD, SHADOW_PAD
        pw, ph = w - SHADOW_PAD * 2, h - SHADOW_PAD * 2
        r = ph / 2.0
        mid_y = y + ph / 2.0
        self._draw_glass_surface(cr, x, y, pw, ph, r, th["pill_bg_top"], th["pill_bg_bot"], th)

        running = sum(1 for s in self.sessions if s.get("status") in ("RUNNING", "BG_WAIT", "ATTENTION"))
        unread = sum(1 for s in self.sessions if s.get("unread"))
        todos_rem = sum(1 for t in self.todos if t.get("status") == "todo")
        flashes = self.transitions.active_flashes()

        # 1. Clawd icon on left
        self._draw_clawd_icon(cr, x + 13, mid_y - 8.2, scale=0.84)

        # 2. Running waveform + count
        run_col = th["accent_orange"] if (running > 0 and flashes.get("running")) else th["text_secondary"]
        self._draw_waveform(cr, x + 51, mid_y, run_col, animated=(running > 0))
        self._draw_text_centered_y(cr, db.format_count_badge(running), x + 64, mid_y, "Noto Sans CJK SC Bold 10.2", th["text_primary"])

        # 3. Unread frosted amber capsule + tray.fill icon (matches Previews/light.png)
        ux = x + 84
        uw = 46
        if unread > 0:
            flash_boost = 0.20 if flashes.get("unread") else 0.0
            cr.new_path()
            rounded_rect(cr, ux, y + 4.5, uw, ph - 9, (ph - 9) / 2.0)
            cr.set_source_rgba(0.95, 0.56, 0.22, (0.30 if self._is_dark() else 0.28) + flash_boost)
            cr.fill()
            cr.new_path()
            rounded_rect(cr, ux + 0.6, y + 5.1, uw - 1.2, ph - 10.2, (ph - 10.2) / 2.0)
            cr.set_source_rgba(1.0, 1.0, 1.0, 0.30 if self._is_dark() else 0.72)
            cr.set_line_width(1.0)
            cr.stroke()
            self._draw_tray_icon(cr, ux + 15.5, mid_y, (0.98, 0.48, 0.06, 1.0))
            self._draw_text_centered_y(cr, db.format_count_badge(unread), ux + 28, mid_y, "Noto Sans CJK SC Bold 10.2", th["text_primary"])
        else:
            self._draw_tray_icon(cr, ux + 15.5, mid_y, th["text_muted"])
            self._draw_text_centered_y(cr, "0", ux + 28, mid_y, "Noto Sans CJK SC 9.8", th["text_muted"])

        # 4. Todo checklist icon + count (clickable directly to Todos tab)
        tx = x + 144
        cands_cnt = len(self.desk.data.get("items", [])) if self.desk.available else 0
        self.pill_todo_rect = (tx - 10, y, 102 if cands_cnt > 0 else 56, ph)
        self._draw_checklist_icon(cr, tx, mid_y, th["text_secondary"])
        self._draw_text_centered_y(cr, db.format_count_badge(todos_rem), tx + 13, mid_y, "Noto Sans CJK SC Bold 10.2", th["text_primary"])

        # 4b. Optional blue Desk inbox candidate badge (matches Previews/light.png)
        if cands_cnt > 0:
            div_x = tx + 38
            cr.new_path()
            cr.move_to(div_x, y + 10)
            cr.line_to(div_x, y + ph - 10)
            cr.set_source_rgba(*th["divider"])
            cr.set_line_width(1.0)
            cr.stroke()

            ix = div_x + 7
            cr.new_path()
            rounded_rect(cr, ix, y + 4.5, 44, ph - 9, (ph - 9) / 2.0)
            cr.set_source_rgba(*th["accent_blue"][:3], 0.28 if self._is_dark() else 0.24)
            cr.fill()
            cr.new_path()
            rounded_rect(cr, ix + 0.6, y + 5.1, 42.8, ph - 10.2, (ph - 10.2) / 2.0)
            cr.set_source_rgba(1.0, 1.0, 1.0, 0.26 if self._is_dark() else 0.70)
            cr.set_line_width(1.0)
            cr.stroke()
            self._draw_envelope_icon(cr, ix + 15, mid_y, th["accent_blue"])
            self._draw_text_centered_y(cr, db.format_count_badge(cands_cnt), ix + 27, mid_y, "Noto Sans CJK SC Bold 10", th["text_primary"])

        # 5. Optional Pomodoro clock pill
        if self._pomo_active():
            rem = max(0, int(self.pomo_end_ts - time.time()))
            self._draw_text_centered_y(cr, f"{rem // 60:02d}:{rem % 60:02d}", x + pw - 50, mid_y, "Noto Mono Bold 9.2", th["accent_orange"])

    def on_draw(self, widget, cr):
        cr.set_antialias(cairo.ANTIALIAS_BEST)
        w = widget.get_allocated_width()
        h = widget.get_allocated_height()
        th = self._theme()

        cr.set_operator(cairo.OPERATOR_SOURCE)
        cr.set_source_rgba(0, 0, 0, 0)
        cr.paint()
        cr.set_operator(cairo.OPERATOR_OVER)

        if not self.expanded:
            self._draw_collapsed_pill(cr, w, h, th)
            return False

        x, y = SHADOW_PAD, SHADOW_PAD
        pw, ph = w - SHADOW_PAD * 2, h - SHADOW_PAD * 2
        self._draw_glass_surface(cr, x, y, pw, ph, 22, th["panel_bg_top"], th["panel_bg_bot"], th)
        self.header_rect = (x, y, pw, HEADER_H)
        self.session_rects = []
        self.todo_rects = []
        self.desk_filter_rects = []
        self.cand_rects = []

        # Header: Clawd icon + title + segmented tabs + collapse chevron
        self._draw_clawd_icon(cr, x + 16, y + 17, scale=0.88)
        self._draw_text(cr, "Clawd Studio Kit", x + 46, y + 17, "Noto Sans CJK SC Bold 10", th["text_primary"])

        cx_btn = x + pw - 28
        self.collapse_rect = (cx_btn - 6, y + 12, 26, 28)
        cr.move_to(cx_btn + 2, y + 28)
        cr.line_to(cx_btn + 7, y + 22)
        cr.line_to(cx_btn + 12, y + 28)
        cr.set_source_rgba(*th["text_secondary"])
        cr.set_line_width(1.8)
        cr.set_line_cap(cairo.LINE_CAP_ROUND)
        cr.set_line_join(cairo.LINE_JOIN_ROUND)
        cr.stroke()

        seg_w, seg_h = 134, 28
        seg_x = cx_btn - 14 - seg_w
        seg_y = y + 13
        rounded_rect(cr, seg_x, seg_y, seg_w, seg_h, 10)
        cr.set_source_rgba(*th["seg_bg"])
        cr.fill()
        half = (seg_w - 4) / 2.0
        self.tab_sess_rect = (seg_x + 2, seg_y + 2, half, seg_h - 4)
        self.tab_todo_rect = (seg_x + 2 + half, seg_y + 2, half, seg_h - 4)
        ar = self.tab_sess_rect if self.active_tab == "sessions" else self.tab_todo_rect
        rounded_rect(cr, *ar, 8)
        cr.set_source_rgba(*th["seg_active"])
        cr.fill()

        run_cnt = sum(1 for s in self.sessions if s.get("status") in ("RUNNING", "BG_WAIT", "ATTENTION"))
        todo_rem = sum(1 for t in self.todos if t.get("status") == "todo")
        self._draw_text(cr, f"会话 {run_cnt}", self.tab_sess_rect[0], seg_y + 6, "Noto Sans CJK SC Bold 8.5", th["text_primary"] if self.active_tab == "sessions" else th["text_secondary"], max_w=half, align="center")
        self._draw_text(cr, f"待办 {todo_rem}", self.tab_todo_rect[0], seg_y + 6, "Noto Sans CJK SC Bold 8.5", th["text_primary"] if self.active_tab == "todos" else th["text_secondary"], max_w=half, align="center")

        cy = y + HEADER_H + 2
        card_x = x + 14
        card_w = pw - 28

        # Optional Pomodoro Bar
        if self._pomo_active():
            rem = max(0, int(self.pomo_end_ts - time.time()))
            rounded_rect(cr, card_x, cy, card_w, POMO_H, 12)
            cr.set_source_rgba(*th["unread_bg"])
            cr.fill()
            self._draw_text(cr, f"🍅 专注 · {self.pomo_task_title}", card_x + 12, cy + 8, "Noto Sans CJK SC Bold 8.5", th["accent_orange"], max_w=card_w - 104)
            self._draw_text(cr, f"{rem // 60:02d}:{rem % 60:02d}", card_x + card_w - 86, cy + 8.5, "Noto Mono Bold 9", th["accent_orange"], max_w=46, align="right")
            self.pomo_stop_rect = (card_x + card_w - 34, cy + 7, 26, 20)
            rounded_rect(cr, *self.pomo_stop_rect, 6)
            cr.set_source_rgba(*th["accent_orange"][:3], 0.2)
            cr.fill()
            self._draw_text(cr, "停", self.pomo_stop_rect[0], self.pomo_stop_rect[1] + 2.5, "Noto Sans CJK SC Bold 8", th["accent_orange"], max_w=26, align="center")
            cy += POMO_H + 8
        else:
            self.pomo_stop_rect = (0, 0, 0, 0)

        if self.active_tab == "sessions":
            self._draw_sessions(cr, card_x, cy, card_w, th)
        else:
            self._draw_todos(cr, card_x, cy, card_w, th)

        # Footer (matches Previews/sessions.png: orange [+ 添加任务] pill + glass [📄 日报] + theme icon)
        fy = y + ph - FOOTER_H
        cr.rectangle(x + 16, fy + 1, pw - 32, 1)
        cr.set_source_rgba(*th["divider"])
        cr.fill()

        if self.toast_text and time.time() < self.toast_until:
            self._draw_text(cr, self.toast_text, x + 16, fy + 16, "Noto Sans CJK SC Medium 8.8", th["accent_green"], max_w=pw - 130)
            self.add_btn_rect = (0, 0, 0, 0)
        else:
            self.add_btn_rect = (x + 14, fy + 10, 102, 32)
            rounded_rect(cr, *self.add_btn_rect, 16)
            cr.set_source_rgba(*th["accent_orange"][:3], 1.0 if self.hover_tag == "add_btn" else 0.94)
            cr.fill()
            self._draw_text(cr, "+ 添加任务", x + 14, fy + 16.5, "Noto Sans CJK SC Bold 9.2", (1.0, 1.0, 1.0, 0.98), max_w=102, align="center")

        # Theme toggle button on far right
        self.theme_btn_rect = (x + pw - 44, fy + 10, 30, 32)
        rounded_rect(cr, *self.theme_btn_rect, 15)
        cr.set_source_rgba(*(th["btn_glass_hover"] if self.hover_tag == "theme_btn" else th["btn_glass"]))
        cr.fill()
        self._draw_text(cr, "☀" if self._is_dark() else "☾", self.theme_btn_rect[0], fy + 16, "Noto Sans CJK SC 10", th["text_secondary"], max_w=30, align="center")

        # Report pill button
        self.report_btn_rect = (x + pw - 122, fy + 10, 70, 32)
        rounded_rect(cr, *self.report_btn_rect, 16)
        cr.set_source_rgba(*(th["btn_glass_hover"] if self.hover_tag == "report_btn" else th["btn_glass"]))
        cr.fill()
        self._draw_text(cr, "📄 日报", self.report_btn_rect[0], fy + 16.5, "Noto Sans CJK SC Medium 9", th["text_primary"], max_w=70, align="center")

        # Optional Desk local search & summary button
        if self.desk.available:
            self.desk_btn_rect = (x + pw - 198, fy + 10, 68, 32)
            rounded_rect(cr, *self.desk_btn_rect, 16)
            cr.set_source_rgba(*(th["btn_glass_hover"] if self.hover_tag == "desk_btn" else th["btn_glass"]))
            cr.fill()
            self._draw_text(cr, "📊 台账", self.desk_btn_rect[0], fy + 16.5, "Noto Sans CJK SC Medium 9", th["text_primary"], max_w=68, align="center")
        else:
            self.desk_btn_rect = (0, 0, 0, 0)

        return False

    def _draw_sessions(self, cr, card_x, cy, card_w, th):
        if not self.sessions:
            rounded_rect(cr, card_x, cy, card_w, ROW_H, 14)
            cr.set_source_rgba(*th["card_bg"])
            cr.fill()
            self._draw_text(cr, "暂无活跃会话 · Clawd 待机中", card_x, cy + 20, "Noto Sans CJK SC 9", th["text_muted"], max_w=card_w, align="center")
            return

        now = time.time()
        content_h, view_h = self._calc_content_and_view_h("sessions")
        list_top, list_bot = cy, cy + view_h
        sy = self.scroll_y.get("sessions", 0.0)
        draw_w = card_w - 7 if content_h > view_h + 1 else card_w

        cr.save()
        cr.rectangle(card_x - 2, list_top - 1, card_w + 6, view_h + 2)
        cr.clip()

        cur_y = list_top - sy
        for s in self.sessions:
            ch = self._session_card_h(s)
            cy = cur_y
            cur_y += ch + ROW_GAP
            if cy + ch < list_top or cy > list_bot:
                continue

            hit_idx = len(self.session_rects)
            ht, hb = max(cy, list_top), min(cy + ch, list_bot)
            self.session_rects.append(((card_x, ht, draw_w, max(0, hb - ht)), s))
            is_hover = self.hover_tag == "sess_card" and self.hover_idx == hit_idx
            st = str(s.get("status") or "IDLE").upper()
            unread = bool(s.get("unread"))
            running = st in ("RUNNING", "BG_WAIT", "ATTENTION")

            bg = th["card_bg_hover"] if is_hover else (th["unread_bg"] if unread else (th["card_bg"] if running else th["card_bg_done"]))
            bd = th["accent_orange"] if (unread or st == "ATTENTION") else th["card_border"]
            bd_w = 1.4 if (unread or st == "ATTENTION") else 1.0

            rounded_rect(cr, card_x, cy, draw_w, ch, 14)
            cr.set_source_rgba(*bg)
            cr.fill()
            rounded_rect(cr, card_x + 0.5, cy + 0.5, draw_w - 1, ch - 1, 14)
            cr.set_source_rgba(*bd)
            cr.set_line_width(bd_w)
            cr.stroke()

            # Left circular icon (waveform for active, green chat bubble for done)
            icx, icy = card_x + 24, cy + ch / 2.0
            cr.arc(icx, icy, 13.5, 0, 2 * math.pi)
            if running:
                cr.set_source_rgba(*th["accent_orange"][:3], 0.16)
                cr.fill()
                self._draw_waveform(cr, icx, icy, th["accent_orange"], animated=True)
            elif st == "ERROR":
                cr.set_source_rgba(*th["accent_red"][:3], 0.16)
                cr.fill()
                self._draw_text(cr, "!", icx - 4, icy - 8, "Noto Sans CJK SC Bold 11", th["accent_red"])
            else:
                cr.set_source_rgba(*th["accent_green"][:3], 0.16)
                cr.fill()
                rounded_rect(cr, icx - 6, icy - 5, 12, 9, 2.5)
                cr.set_source_rgba(*th["accent_green"])
                cr.fill()

            # Row 1: Client + fixed-color project pill + right status
            client = db.client_display_name(s)
            proj = db.project_short_name(s)
            client_font = "Noto Sans CJK SC Bold 8.6"
            self._draw_text(cr, client, card_x + 46, cy + 9, client_font, th["text_secondary"])
            if proj:
                cw = self._measure_text_w(cr, client, client_font)
                px = card_x + 46 + cw + 7
                max_proj_w = max(44.0, (card_x + draw_w - 92) - px)
                proj_font = "Noto Sans CJK SC Bold 7.8"
                pw_txt = min(max_proj_w - 12, self._measure_text_w(cr, proj, proj_font))
                pr, pg, pb = db.project_color_rgb(proj, dark=self._is_dark())
                rounded_rect(cr, px, cy + 7.5, pw_txt + 12, 17, 8.5)
                cr.set_source_rgba(pr, pg, pb, 0.18 if self._is_dark() else 0.13)
                cr.fill()
                rounded_rect(cr, px + 0.5, cy + 8.0, pw_txt + 11, 16, 8)
                cr.set_source_rgba(pr, pg, pb, 0.38 if self._is_dark() else 0.30)
                cr.set_line_width(0.8)
                cr.stroke()
                self._draw_text(cr, proj, px + 6, cy + 9.2, proj_font, (pr, pg, pb, 1.0), max_w=pw_txt + 2)

            since = float(s.get("statusSince") or s.get("updatedAt") or now)
            if st == "RUNNING":
                st_txt, st_col, t_txt = "运行中 ↗", th["accent_orange"], db.format_duration_compact(now - since)
            elif st == "BG_WAIT":
                st_txt, st_col, t_txt = "后台中 ↗", th["accent_orange"], db.format_duration_compact(now - since)
            elif st == "ATTENTION":
                st_txt, st_col, t_txt = "待回复 ↗", th["accent_orange"], db.format_duration_compact(now - since)
            elif st == "ERROR":
                st_txt, st_col, t_txt = "出错 ↗", th["accent_red"], db.format_completed_clock(since)
            else:
                st_txt = "● 已完成 ↗" if unread else "已完成 ↗"
                st_col = th["accent_green"]
                t_txt = db.format_completed_clock(since)

            self._draw_text(cr, st_txt, card_x + draw_w - 86, cy + 9, "Noto Sans CJK SC Bold 8.6", st_col, max_w=76, align="right")

            # Row 2 (+ optional Row 3): Bold conversation title + secondary latest request preview
            ttl, prev = db.session_title_and_preview(s)
            if prev:
                self._draw_text(cr, ttl, card_x + 46, cy + 29, "Noto Sans CJK SC Bold 9.6", th["text_primary"], max_w=draw_w - 60)
                self._draw_text(cr, prev, card_x + 46, cy + 52, "Noto Sans CJK SC 8.3", th["text_secondary"], max_w=draw_w - 128)
                self._draw_text(cr, t_txt, card_x + draw_w - 78, cy + 52.5, "Noto Mono 8", th["text_muted"], max_w=68, align="right")
            else:
                self._draw_text(cr, ttl, card_x + 46, cy + 30, "Noto Sans CJK SC Bold 9.6", th["text_primary"], max_w=draw_w - 128)
                self._draw_text(cr, t_txt, card_x + draw_w - 78, cy + 31.5, "Noto Mono 8", th["text_muted"], max_w=68, align="right")

        cr.restore()
        self._draw_scrollbar(cr, card_x + card_w - 2, list_top, view_h, content_h, sy, th)

    def _draw_todos(self, cr, card_x, cy, card_w, th):
        total = len(self.todos)
        done = sum(1 for t in self.todos if t.get("status") == "done")
        pct = (done / total) if total else 0.0

        self._draw_text(cr, "今日完成进度", card_x + 2, cy, "Noto Sans CJK SC 8.2", th["text_secondary"])
        self._draw_text(cr, f"{done}/{total} ({int(pct * 100)}%)", card_x + card_w - 90, cy, "Noto Mono Bold 8.2", th["accent_orange"], max_w=88, align="right")
        rounded_rect(cr, card_x, cy + 17, card_w, 5, 2.5)
        cr.set_source_rgba(*th["seg_bg"])
        cr.fill()
        if pct > 0:
            rounded_rect(cr, card_x, cy + 17, max(8, card_w * pct), 5, 2.5)
            cr.set_source_rgba(*th["accent_orange"])
            cr.fill()
        cy += PROGRESS_H

        # Optional Desk 4-way filter segmented bar (未完成 | 今天 | 跟进中 | 已完成)
        if self.desk.available:
            rounded_rect(cr, card_x, cy, card_w, 26, 9)
            cr.set_source_rgba(*th["seg_bg"])
            cr.fill()
            seg_w = (card_w - 4) / 4.0
            for idx, (fkey, flabel) in enumerate(db.DESK_FILTERS):
                rx = card_x + 2 + idx * seg_w
                rect = (rx, cy + 2, seg_w, 22)
                self.desk_filter_rects.append((rect, fkey))
                active = self.desk_filter == fkey
                if active:
                    rounded_rect(cr, *rect, 7)
                    cr.set_source_rgba(*th["seg_active"])
                    cr.fill()
                cnt = len(db.filter_todos_by_desk(self.todos, self.desk.meta_by_id, fkey, self.desk.data.get("date", "")))
                lbl = f"{flabel} {cnt}" if cnt > 0 else flabel
                self._draw_text(
                    cr, lbl, rx, cy + 5.5,
                    "Noto Sans CJK SC Bold 7.8" if active else "Noto Sans CJK SC 7.8",
                    th["text_primary"] if active else th["text_secondary"],
                    max_w=seg_w, align="center",
                )
            cy += DESK_FILTER_H

        cands = self.desk.data.get("items", []) if self.desk.available else []
        vis_todos = self._visible_todos()
        if not cands and not vis_todos:
            rounded_rect(cr, card_x, cy, card_w, ROW_H, 14)
            cr.set_source_rgba(*th["card_bg"])
            cr.fill()
            empty_msg = "当前筛选下暂无待办" if self.desk.available and self.todos else "暂无今日待办 · 点左下角「+ 添加任务」"
            self._draw_text(cr, empty_msg, card_x, cy + 20, "Noto Sans CJK SC 9", th["text_muted"], max_w=card_w, align="center")
            return

        content_h, view_h = self._calc_content_and_view_h("todos")
        list_top, list_bot = cy, cy + view_h
        sy = self.scroll_y.get("todos", 0.0)
        draw_w = card_w - 7 if content_h > view_h + 1 else card_w

        cr.save()
        cr.rectangle(card_x - 2, list_top - 1, card_w + 6, view_h + 2)
        cr.clip()

        cur_y = list_top - sy
        # Render pending Desk inbox candidates (blue cards)
        for item in cands:
            cy = cur_y
            cur_y += CAND_H + ROW_GAP
            if cy + CAND_H < list_top or cy > list_bot:
                continue
            ht, hb = max(cy, list_top), min(cy + CAND_H, list_bot)
            cr_rect = (card_x, ht, draw_w, max(0, hb - ht))
            acc_r = (card_x + draw_w - 102, cy + CAND_H - 27, 46, 20)
            ign_r = (card_x + draw_w - 50, cy + CAND_H - 27, 42, 20)
            self.cand_rects.append((cr_rect, acc_r, ign_r, item))

            rounded_rect(cr, card_x, cy, draw_w, CAND_H, 14)
            cr.set_source_rgba(*th["inbox_bg"])
            cr.fill()
            rounded_rect(cr, card_x + 0.5, cy + 0.5, draw_w - 1, CAND_H - 1, 14)
            cr.set_source_rgba(*th["accent_blue"][:3], 0.55)
            cr.set_line_width(1.2)
            cr.stroke()

            meta_line = " · ".join(p for p in ("✉ 待确认", item.get("project"), item.get("origin"), item.get("level")) if p)
            self._draw_text(cr, meta_line, card_x + 12, cy + 7, "Noto Sans CJK SC Bold 7.8", th["accent_blue"], max_w=draw_w - 24)
            self._draw_text(cr, item.get("title") or "", card_x + 12, cy + 24, "Noto Sans CJK SC Bold 9.2", th["text_primary"], max_w=draw_w - 24)
            if item.get("note"):
                self._draw_text(cr, item["note"], card_x + 12, cy + 45, "Noto Sans CJK SC 7.8", th["text_secondary"], max_w=draw_w - 122)

            rounded_rect(cr, *acc_r, 8)
            cr.set_source_rgba(*th["accent_blue"])
            cr.fill()
            self._draw_text(cr, "加入", acc_r[0], acc_r[1] + 2.5, "Noto Sans CJK SC Bold 7.6", (1.0, 1.0, 1.0, 0.98), max_w=46, align="center")
            rounded_rect(cr, *ign_r, 8)
            cr.set_source_rgba(*th["seg_bg"])
            cr.fill()
            self._draw_text(cr, "忽略", ign_r[0], ign_r[1] + 2.5, "Noto Sans CJK SC 7.6", th["text_secondary"], max_w=42, align="center")

        for t in vis_todos:
            ch = self._todo_card_h(t)
            cy = cur_y
            cur_y += ch + ROW_GAP
            if cy + ch < list_top or cy > list_bot:
                continue

            hit_idx = len(self.todo_rects)
            ht, hb = max(cy, list_top), min(cy + ch, list_bot)
            cr_rect = (card_x, ht, draw_w, max(0, hb - ht))
            chk_rect = (card_x + 8, ht, 26, max(0, hb - ht))
            pomo_r = (card_x + draw_w - 30, cy + 9, 22, 24)
            self.todo_rects.append((cr_rect, chk_rect, pomo_r, t))

            is_done = t.get("status") == "done"
            is_nag = (not is_done) and t.get("due_state") in ("soon", "overdue")
            is_hover = self.hover_tag in ("todo_card", "todo_pomo") and self.hover_idx == hit_idx

            bg = th["card_bg_done"] if is_done else (th["card_bg_hover"] if is_hover else (th["unread_bg"] if is_nag else th["card_bg"]))
            bd = th["accent_orange"] if is_nag else th["card_border"]
            rounded_rect(cr, card_x, cy, draw_w, ch, 14)
            cr.set_source_rgba(*bg)
            cr.fill()
            rounded_rect(cr, card_x + 0.5, cy + 0.5, draw_w - 1, ch - 1, 14)
            cr.set_source_rgba(*bd)
            cr.set_line_width(1.4 if is_nag else 1.0)
            cr.stroke()

            cx, ccy = card_x + 20, cy + 20
            if is_done:
                cr.arc(cx, ccy, 8.0, 0, 2 * math.pi)
                cr.set_source_rgba(*th["accent_green"])
                cr.fill()
                cr.move_to(cx - 3.2, ccy + 0.2)
                cr.line_to(cx - 0.8, ccy + 2.6)
                cr.line_to(cx + 3.5, ccy - 2.4)
                cr.set_source_rgba(1.0, 1.0, 1.0, 1.0)
                cr.set_line_width(1.7)
                cr.set_line_cap(cairo.LINE_CAP_ROUND)
                cr.stroke()
            else:
                cr.arc(cx, ccy, 7.6, 0, 2 * math.pi)
                cr.set_source_rgba(*(th["accent_orange"] if is_nag else th["text_muted"]))
                cr.set_line_width(1.6)
                cr.stroke()

            th_px = self._measure_todo_h(t.get("title") or "")
            self._draw_text(cr, t.get("title") or "", card_x + 36, cy + 9, "Noto Sans CJK SC Medium 9.4", th["text_muted"] if is_done else th["text_primary"], max_w=draw_w - 104, strikethrough=is_done, max_lines=3)

            if is_hover and not is_done:
                rounded_rect(cr, *pomo_r, 7)
                cr.set_source_rgba(*th["unread_bg"])
                cr.fill()
                self._draw_text(cr, "🍅", pomo_r[0], pomo_r[1] + 3, "Noto Color Emoji 9", th["accent_orange"], max_w=22, align="center")
            elif t.get("due_time"):
                self._draw_text(cr, t["due_time"], card_x + draw_w - 64, cy + 10, "Noto Mono Bold 8", th["accent_orange"] if is_nag else th["text_muted"], max_w=54, align="right")

            my = cy + max(32, 11 + th_px + 4)
            prio = t.get("priority", "P1")
            pcol = th["accent_red"] if prio == "P0" else (th["accent_orange"] if prio == "P1" else th["text_muted"])
            tags = [prio]
            if t.get("is_daily"):
                tags.append("🔁每日")
            if t.get("pomo_count"):
                tags.append(f"🍅×{t['pomo_count']}")
            if self.desk.available:
                dmeta = self.desk.meta_by_id.get(t["id"]) or {}
                if dmeta.get("following"):
                    tags.append("⭐跟进中")
                if dmeta.get("project"):
                    tags.append(f"#{dmeta['project']}")
                if dmeta.get("origin"):
                    tags.append(dmeta["origin"])
                if dmeta.get("url"):
                    tags.append("🔗原文")
            self._draw_text(cr, " · ".join(tags), card_x + 36, my, "Noto Mono Bold 7.6", pcol, max_w=draw_w - 52)

        cr.restore()
        self._draw_scrollbar(cr, card_x + card_w - 2, list_top, view_h, content_h, sy, th)


def main():
    parser = argparse.ArgumentParser(description="Glass Island for Ubuntu / Linux")
    parser.add_argument("--hud-url", default=db.DEFAULT_HUD_URL, help="Clawd Studio Kit HUD URL")
    parser.add_argument("--expanded", action="store_true", help="Start in expanded panel mode")
    args = parser.parse_args()

    win = GlassIslandWindow(hud_url=args.hud_url, start_expanded=args.expanded)
    win.show_all()
    Gtk.main()


if __name__ == "__main__":
    main()
