# Glass Island for Ubuntu / Linux

基于原生 **GTK3 + Cairo + Pango + Wnck (X11)** 实现的 Ubuntu 液态玻璃灵动岛客户端，与 macOS / Windows 端共用同一套 Clawd Studio Kit 数据协议（优先连接 `http://127.0.0.1:23338/api/state`，未启动 Web HUD 时自动兼容直读本机 `~/.cache/agy-sessions.json` 与 `~/.local/share/clawd-daily/tasks.db`）。

## 特性

- **液态玻璃灵动岛**：支持浅色 / 深色双玻璃外观（右键或 `Ctrl+T` 切换，保存在 `~/.config/clawd-studio/island-theme.txt`）。
- **收起态精简胶囊**：从左到右显示 Clawd 图标、运行中波形与数量、橙色未读胶囊、待办数量（以及专注倒计时）。仅在出现新未读 / 新完成 / 新报错 / 新运行时短暂轻闪，首次启动与常规刷新不误闪。
- **展开态双 Tab 面板**：
  - **会话**：按客户端与项目稳定配色显示，双层标题与最新请求预览，支持点击切回 X11 对应窗口（`Wnck`）、右键标为已读或复制恢复命令（`codex resume` / `agy --conversation` / `claude --resume`）。
  - **待办**：支持多行自动换行、优先级、每日重复、25 分钟专注番茄钟、右键编辑/推迟/删除。
  - **可选本地待办收件箱（Desk）**：启动时检测到 `~/.gemini/config/scripts/clawd_desk.py` 自动启用；支持待办 4 档筛选（`未完成 / 今天 / 跟进中 / 已完成`）、跟进标记、来源/项目标签、蓝色待确认候选区（加入/忽略/打开原文）及底部 `📊 台账` 本地检索页入口；未安装时保持极简模式。
  - **全量滚轮滚动**：会话与待办列表均无条数截断，超出 `420px` 自动启用平滑滚轮滚动与滚动条。
- **键盘与吸附**：支持 `Tab` 切页、`Ctrl+1`/`Ctrl+2` 直达、`Esc` 收起；拖动松手贴近顶边/边缘/水平中点自动吸附，按显示器记录相对位置（`~/.config/clawd-studio/island-position.txt`）。

## 依赖与安装（Ubuntu 22.04+ X11）

Ubuntu 22.04 桌面默认已自带 Python 3、GTK3 与 Cairo；如缺少绑定可执行：

```bash
sudo apt install -y python3-gi python3-gi-cairo gir1.2-gtk-3.0 gir1.2-wnck-3.0 xclip
```

安装命令与桌面入口（无需 `sudo`）：

```bash
chmod +x Linux/install.sh
./Linux/install.sh
glass-island
```

## 隔离测试

不依赖真实 HOME 或运行中的 HUD 服务：

```bash
python3 Linux/test_glass_island.py
```
