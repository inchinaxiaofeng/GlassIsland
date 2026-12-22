# Glass Island

Clawd Float 2.4.10 的原生 macOS 悬浮窗。收起时从左到右显示运行中的会话、未读会话和未完成待办。连接 Agent Mail Float 后，分隔线右侧显示邮箱未读数。

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="Previews/dark.png">
  <img alt="共享灵动岛，1 个运行会话、3 个未读会话、0 项待办和 0 封未读邮件" src="Previews/light.png" width="310">
</picture>

[深色预览](Previews/dark.png) · [浅色预览](Previews/light.png) · [共享协议](FloatingPanel/SharedIsland.md)

预览使用模拟数据。收起时关闭窗口阴影，按玻璃圆角裁切外沿。共享岛为 238 × 38 pt，单独使用为 176 × 38 pt。计数超过 99 时显示 99+。专注计时器会额外占用 54 pt。

## Relay 入口

启动独立的 Relay 1.1.0 后，共享条最右侧会显示分叉图标，运行期间显示调用进度。点击入口时，宿主临时让位，由 Relay 在相同顶边、水平居中展开自己的窗口。点击 Relay 标题收起。关闭 Relay 后只移除该入口，邮箱继续可用。宿主不依赖 Relay 安装，也不直接控制任务。详见[共享协议](FloatingPanel/SharedIsland.md)。

## 维护边界

[本仓库的 FloatingPanel](FloatingPanel/) 是 Clawd Float 唯一维护的原生宿主源码。Glass Island 负责原生界面与交互、会话跳转、共享岛、应用标识、签名与构建、辅助功能引导、部署和回滚。是否允许使用私钥、是否授予辅助功能权限由用户本人决定。

ClawdKit 负责 HUD、本机 API、会话采集与 Hook、待办数据、日报和服务安装。宿主仍通过本机服务和已安装的模块访问这些功能。现有部署沿用 `ClawdKit/Clawd Float.app` 兼容路径，由 Glass Island 管理。

## 构建与运行

需要 macOS 26 或更高版本、带相应 SDK 和 Swift 编译器的 Xcode 命令行工具，以及 Python 3。此仓库只包含悬浮窗。使用真实数据时，需要先安装并启动 [Clawd Studio Kit](https://github.com/inchinaxiaofeng/clawd-studio-kit) 的本地 HUD 服务。默认地址为 `127.0.0.1:23338`，编辑待办还会调用套件安装的 `clawd_daily_db.py`。

在仓库根目录执行下列命令。打包只生成新目录并打印路径，不覆盖旧包，也不部署或启动应用。

| 用途 | 命令 | 结果 |
|---|---|---|
| 隔离回归 | `./FloatingPanel/build.sh --test` | 临时测试应用，结束后清理 |
| 常规打包 | `./FloatingPanel/build.sh` 或 `./FloatingPanel/build.sh --package` | `.build/package.*/Clawd Float Preview.app` |
| 正式签名 | `./FloatingPanel/build.sh --release` | `.build/release.*/Clawd Float.app` |

测试和预览使用临时签名和各自的应用标识，不使用钥匙串私钥。预览包仍连接真实服务，避免与正式宿主同时运行。请勿把预览包用于正式部署或辅助功能授权。

只有 `--release` 会读取 `~/.config/clawd-studio/signing/clawd-float.cer`（DER 格式公钥证书），使用钥匙串中对应的私钥并校验正式标识 `local.clawdstudio.float` 及证书要求。缺少证书、签名失败或校验未通过时停止，不回退到临时签名。私钥不放入仓库。

部署时核对本次正式产物和备份，确认已保存编辑且专注计时已结束，再退出旧宿主。仓库根目录可能有旧版应用，使用本次构建打印的路径。

## 使用

- 单击左侧展开，单击标题或上箭头收起。鼠标移入、移出都不会切换面板。
- 单击 Clawd、Agent Mail 或 Relay 入口后，按 Tab 切到下一项，Shift + Tab 切到上一项，Esc 收起。按下立即响应，长按不连跳。焦点跟随切换，鼠标移动不会切换焦点。点到其他窗口后，按键由该窗口处理。收起条不接管键盘。
- 编辑待办或邮件时保留 Tab 表单导航。跨窗口切换需要 Agent Mail Float 1.3.3 和 Relay 1.2.1 或以上版本。旧客户端仍可通过鼠标展开和收起。
- 拖动状态区或标题可移动窗口。松手时贴近边缘或水平中点可吸附。拖到菜单栏时停在菜单栏下方，可沿顶边左右移动。默认随主屏顶部居中。手动拖动后按显示器记住相对位置，断开该屏时暂回主屏，重连后恢复。菜单栏「移回屏幕顶部」可恢复默认位置。
- 单击信封展开邮箱时，小岛暂时让位。收起邮箱后小岛恢复，也可从菜单栏选择「展开面板」直接切回 Clawd。共享协议只交换窗口状态、位置、计数和显隐请求。
- 左侧出现橙色问号时，数字表示等待你处理的会话数。点状态条或提示行可查看置顶的会话，点击卡片回到原会话作答。正在编辑待办时保留草稿。
- 面板只读查看最近 24 小时内开始且仍在进行的 Codex 桌面回合，通过本机索引和会话文件增量匹配正式提问与回复。只在内存中保留读取位置和请求 ID。普通聊天中的问句、后台运行和已完成未读不自动算作待回复。其他客户端及权限审批依赖数据源提供明确的等待状态。
- 底部信封切换到邮箱，2.5 秒没有收到展开确认会提示。双箭头放大或还原面板，位置复位仍在菜单栏。点击「日报」打开当天已有的 HTML。若尚未生成，可打开目录，或选择「生成并打开」让 Codex 处理当天的会话片段和待办。不会启用定时任务。
- Codex 卡片在显示和点击时只读核对本机索引及会话文件。普通卡片直达原对话，「主会话」打开子任务对应的主对话。「同项目」仅在临时记录结束、同一目录只有一个桌面会话且时间吻合时出现，点击会打开该会话并保留原卡片未读。「仅终端」可右键复制恢复命令。缺少记录、索引不可用或有多个候选时，点击仅显示原因。
- 点击 Antigravity 卡片会打开 Antigravity（`com.google.antigravity`）并立即收起面板，无需授权。若要自动选择侧栏中的具体会话，右键卡片选「打开辅助功能设置」，允许 Clawd Float。子任务定位到主会话。未授权时不提示，未确认定位时保留未读。

## 测试

```sh
./FloatingPanel/build.sh --test
```

测试在临时目录构建独立应用，以随机回环端口模拟 HUD，使用临时 HOME 和测试数据。邮件状态与会话跳转都在进程内模拟，无需启动 ClawdKit 或邮箱服务。

SwiftUI 界面在 [Views.swift](FloatingPanel/Views.swift)，尺寸与计数见 [Model.swift](FloatingPanel/Model.swift)，窗口与吸附见 [main.swift](FloatingPanel/main.swift)。共享岛宿主逻辑见 [SharedIsland.swift](FloatingPanel/SharedIsland.swift)。
