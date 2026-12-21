# Glass Island

Clawd Float 2.3.0 的原生 macOS 悬浮窗。收起时从左到右显示运行中的会话、未读会话和未完成待办。连接 Agent Mail Float 后，分隔线右侧显示邮箱未读数。

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="Previews/dark.png">
  <img alt="共享灵动岛，1 个运行会话、3 个未读会话、0 项待办和 0 封未读邮件" src="Previews/light.png" width="310">
</picture>

[深色预览](Previews/dark.png) · [浅色预览](Previews/light.png) · [共享协议](FloatingPanel/SharedIsland.md)

预览使用模拟数据。收起时关闭窗口阴影，按玻璃圆角裁切外沿。共享岛为 238 × 38 pt，单独使用为 176 × 38 pt。计数超过 99 时显示 99+。专注计时器会额外占用 54 pt。

## 构建与运行

需要 macOS 26 或更高版本、带相应 SDK 和 Swift 编译器的 Xcode 命令行工具，以及 Python 3。此仓库只包含悬浮窗。使用真实数据时，需要先安装并启动 [Clawd Studio Kit](https://github.com/inchinaxiaofeng/clawd-studio-kit) 的本地 HUD 服务。默认地址为 `127.0.0.1:23338`，编辑待办还会调用套件安装的 `clawd_daily_db.py`。

```sh
./FloatingPanel/build.sh
open "./Clawd Float.app"
```

构建脚本在仓库根目录生成本地签名的应用。若已有 Clawd Float 在运行，先保存编辑并结束专注计时，再退出旧版本，避免两个宿主同时响应。

- 单击左侧展开，单击标题或上箭头收起。鼠标移入、移出都不会切换面板。
- 拖动状态区或标题可移动窗口。靠近屏幕边缘或水平中点时自动吸附。菜单栏可恢复顶部位置。
- 单击信封展开邮箱时，小岛暂时让位。收起邮箱后小岛恢复，也可从菜单栏选择「展开面板」直接切回 Clawd。共享协议只交换窗口状态、位置、计数和显隐请求。
- 左侧出现橙色问号时，数字表示等待你处理的会话数。点状态条或提示行可查看置顶的会话，点击卡片回到原会话作答。正在编辑待办时保留草稿。
- 面板只读查看最近 24 小时内开始且仍在进行的 Codex 桌面回合，通过本机索引和会话文件增量匹配正式提问与回复。只在内存中保留读取位置和请求 ID。普通聊天中的问句、后台运行和已完成未读不自动算作待回复。其他客户端及权限审批依赖数据源提供明确的等待状态。
- 底部信封切换到邮箱，2.5 秒没有收到展开确认会提示。双箭头放大或还原面板，位置复位仍在菜单栏。点击「日报」打开当天已有的 HTML。若尚未生成，可打开目录，或选择「生成并打开」让 Codex 处理当天的会话片段和待办。不会启用定时任务。
- Codex 卡片在显示和点击时只读核对本机索引及会话文件。普通卡片直达原对话，「主会话」打开子任务对应的主对话。「同项目」仅在临时记录结束、同一目录只有一个桌面会话且时间吻合时出现，点击会打开该会话并保留原卡片未读。「仅终端」可右键复制恢复命令。缺少记录、索引不可用或有多个候选时，点击仅显示原因。
- Antigravity 卡片会查询本机父会话 ID，通过 macOS 辅助功能选择 Gemini 中的会话。没有相应权限时可右键复制恢复命令。

## 测试

```sh
./FloatingPanel/build.sh --test
```

测试在临时目录构建独立应用，以随机回环端口模拟 HUD，使用临时 HOME 和测试数据。邮件状态与会话跳转都在进程内模拟，无需启动 ClawdKit 或邮箱服务。

SwiftUI 界面在 [Views.swift](FloatingPanel/Views.swift)，尺寸与计数见 [Model.swift](FloatingPanel/Model.swift)，窗口与吸附见 [main.swift](FloatingPanel/main.swift)。共享岛宿主逻辑见 [SharedIsland.swift](FloatingPanel/SharedIsland.swift)。
