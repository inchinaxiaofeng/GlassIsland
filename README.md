# Glass Island

[v2.5.0 下载与发布说明](https://github.com/inchinaxiaofeng/GlassIsland/releases/tag/v2.5.0) · [Windows 安装指南](Windows/README.md) · [macOS 构建说明](#构建与运行)

## Windows 10 / 11

Glass Island 的 Windows 客户端 Clawd Island 通过本机 Clawd Studio Kit 读取会话和待办。当前源码为 **1.8**，支持按 Agent 区分会话、定位命令行终端、调整面板尺寸、打开飞书原文和查看本机 Agent Mail 邮箱。使用这些功能请按[Windows 构建说明](Windows/README.md#构建与测试)编译。

已发布的 **v2.5.0** 包含 Windows 客户端 **1.1**，可下载[当前用户安装包](https://github.com/inchinaxiaofeng/GlassIsland/releases/download/v2.5.0/ClawdIsland-Setup.exe)或[便携版](https://github.com/inchinaxiaofeng/GlassIsland/releases/download/v2.5.0/ClawdIsland.exe)。两个文件均未签名，可用 [SHA-256 校验文件](https://github.com/inchinaxiaofeng/GlassIsland/releases/download/v2.5.0/SHA256SUMS.txt)核对。

## macOS

当前源码构建的是 macOS 共享浮窗宿主 Glass Island 2.5.0。此客户端版本独立于上面已发布的仓库标签。收起时从左到右显示运行中的会话、未读会话和未完成待办。连接 Agent Mail Float 后，分隔线右侧用蓝色信封显示邮箱未读数。旁边的橙色「待审」显示需要跟进的邮件总数，悬停可查看其中有多少封已收到 Agent 反馈、正等你确认。待审归零时入口收起。

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="Previews/dark.png">
  <img alt="共享灵动岛，2 个运行会话、1 个未读会话、4 项待办、3 封未读邮件和 Relay 入口" src="Previews/light.png" width="360">
</picture>

[会话卡片预览](Previews/sessions.png) · [无未读预览](Previews/quiet.png) · [文字背景预览](Previews/text.png) · [蓝灰背景预览](Previews/sky.png) · [深色预览](Previews/dark.png) · [浅色预览](Previews/light.png) · [彩色背景预览](Previews/color.png) · [共享协议](FloatingPanel/SharedIsland.md)

预览使用模拟数据，展示未激活的窗口。收起条使用系统液态玻璃，失焦时仍保留内沿高光。数字和图标随系统外观切换，浅色模式使用深色数字，深色模式使用带细阴影的白字。开启「增强对比度」会增加背景的遮挡。收起和展开时都按玻璃圆角裁切背景，并关闭系统窗口阴影，避免四周出现黑框。单独使用为 176 × 38 pt，连接邮箱后为 238 × 38 pt，只连接 Relay 时为 218 × 38 pt，两者同时连接为 280 × 38 pt。待审入口单独占用 68 pt，空间不足时改用 52 pt 的审查图标和数字。计数超过 99 时显示 99+。专注计时器会额外占用 54 pt。

平时保留橙色 Clawd 标识，其他图标使用中性色。未读会话和邮件分别以橙色、蓝色小胶囊标出，读完后恢复原样。有待回复或待批准请求时，左侧标识换成橙色气泡和数量。

收起时，新未读、任务完成或出错会让对应位置的胶囊短暂亮起。新会话进入待回复或待批准状态时，岛的内沿会轻亮约一秒，橙色气泡保留到处理完毕。提示不改变岛的高度，也不自动展开。首次读取、重复刷新和重新连接不会重播旧请求。系统开启「减少动态效果」时只保留静态状态色。

## Relay 入口

启动独立的 Relay 1.1.0 后，共享条最右侧只显示分叉图标，悬停可查看状态或调用进度。出错时图标变红。点击入口时，宿主临时让位，由 Relay 在相同顶边、水平居中展开自己的窗口。点击 Relay 标题收起。关闭 Relay 后只移除该入口，邮箱继续可用。宿主不依赖 Relay 安装，也不直接控制任务。详见[共享协议](FloatingPanel/SharedIsland.md)。

## 维护边界

[本仓库的 FloatingPanel](FloatingPanel/) 是 Glass Island 的 macOS 原生宿主源码。Glass Island 负责原生界面与交互、会话跳转、共享岛、应用标识、签名与构建、辅助功能引导、部署和回滚。是否允许使用私钥、是否授予辅助功能权限由用户本人决定。

Glass Island 管理共享条、屏幕位置和面板切换。橙色图标对应 Clawd Studio Kit，其原生会话与待办面板目前随宿主构建。Agent Mail Float 和 Relay 各自绘制并发布展开界面。仅更新这两个应用的界面无需重新构建 Glass Island。更新命令行工具时，请分别核对运行中的桌面客户端版本。

Clawd Studio Kit 负责 HUD、本机 API、会话采集与 Hook、待办数据、日报和服务安装。宿主仍通过本机服务和已安装的模块访问这些功能。正式应用安装在 `/Applications/Glass Island.app`，沿用原应用标识和固定签名，保留位置偏好与通知联动。

## 构建与运行

需要 macOS 26 或更高版本、带相应 SDK 和 Swift 编译器的 Xcode 命令行工具，以及 Python 3。此仓库只包含悬浮窗。使用真实数据时，需要先安装并启动 [Clawd Studio Kit](https://github.com/inchinaxiaofeng/clawd-studio-kit) 的本地 HUD 服务。默认地址为 `127.0.0.1:23338`，编辑待办还会调用套件安装的 `clawd_daily_db.py`。

在仓库根目录执行下列命令。打包只生成新目录并打印路径，不覆盖旧包，也不部署或启动应用。

| 用途 | 命令 | 结果 |
|---|---|---|
| 隔离回归 | `./FloatingPanel/build.sh --test` | 临时测试应用，结束后清理 |
| 常规打包 | `./FloatingPanel/build.sh` 或 `./FloatingPanel/build.sh --package` | `.build/package.*/Glass Island Preview.app` |
| 正式签名 | `./FloatingPanel/build.sh --release` | `.build/release.*/Glass Island.app` |

测试和预览使用临时签名和各自的应用标识，不使用钥匙串私钥。预览包仍连接真实服务，避免与正式宿主同时运行。请勿把预览包用于正式部署或辅助功能授权。

只有 `--release` 会读取 `~/.config/clawd-studio/signing/clawd-float.cer`（DER 格式公钥证书），使用钥匙串中对应的私钥并校验正式标识 `local.clawdstudio.float` 及证书要求。缺少证书、签名失败或校验未通过时停止，不回退到临时签名。私钥不放入仓库。

部署时核对本次正式产物的版本和签名，确认已保存编辑且专注计时已结束，再退出旧宿主。将构建脚本打印的正式应用移至 `/Applications/Glass Island.app`，验证启动后只保留这一份应用。

## 使用

- 单击左侧展开 Clawd Studio Kit，单击标题或上箭头收起。鼠标移入、移出都不会切换面板。
- 单击 Clawd Studio Kit、Agent Mail 或 Relay 入口后，按 Tab 切到下一项，Shift + Tab 切到上一项，Esc 收起。按下立即响应，长按不连跳。焦点跟随切换，鼠标移动不会切换焦点。点到其他窗口后，按键由该窗口处理。收起条不接管键盘。
- 编辑待办或邮件时保留 Tab 表单导航。跨窗口切换需要 Agent Mail Float 1.3.3 和 Relay 1.2.1 或以上版本。旧客户端仍可通过鼠标展开和收起。
- 拖动状态区或展开后的应用标题可移动共享岛。Agent Mail Float 1.5.1 与 Relay 1.2.2 起支持拖动展开面板。松手时贴近边缘或水平中点可吸附。拖到菜单栏时停在菜单栏下方，可沿顶边左右移动。默认随主屏顶部居中。每台显示器分别记住上次松手的相对位置。首选屏断开时暂用主屏保存的位置，重连后回到首选屏。如果在此期间拖动了小岛，则以新的落点为准。菜单栏「移回屏幕顶部」可恢复默认位置。
- 使用 Clawd Studio Kit 待办服务时，点击未完成任务右侧的小旗可标为跟进中，再点一次移出。右键菜单也可切换。选择「待办」里的「跟进中」可单独查看。标记和 Kit 共用同一份数据，移出不会完成或删除任务。
- 单击橙色「待审」直达 Agent Mail 的待审列表。选中展开的 Clawd Studio Kit 面板、有待审且未编辑待办时，也可按 ⌘4。新结果到达时橙色入口会短暂亮起。点击不会标为已读、确认完成或发送回复。需 Agent Mail Float 发送待审计数，旧客户端仍显示原来的蓝色信封。
- 单击信封展开邮箱时，小岛暂时让位。收起邮箱后小岛恢复，也可从菜单栏选择「展开 Clawd Studio Kit」直接切回会话面板。共享协议只交换窗口状态、位置、计数和显隐请求。
- 左侧出现橙色问号时，数字表示等待你处理的会话数。悬停可看项目名，点击状态条可查看置顶的会话，点击卡片回到原会话作答。正在编辑待办时保留草稿。
- 会话卡片首行显示会话目标和状态，第二行显示客户端、项目、命令行标记和时间。Codex、Antigravity 和 Claude Code 使用各自的[图标](Windows/Assets/README.md)和配色。最近要求与标题相同时只显示标题，悬停可查看完整内容。兼容旧服务的 `task` 字段，服务明确返回空 `requestPreview` 时不再显示原始任务。
- 面板只读查看最近 24 小时内开始且仍在进行的 Codex 桌面回合，通过本机索引和会话文件增量匹配正式提问与回复。只在内存中保留读取位置和请求 ID。普通聊天中的问句、后台运行和已完成未读不自动算作待回复。其他客户端及权限审批依赖数据源提供明确的等待状态。
- 点击共享岛信封，或在已聚焦的 Clawd Studio Kit 面板按 ⌘3 切换到邮箱，2.5 秒没有收到展开确认会提示。拖动展开面板的四边或四角调整大小，尺寸在切换标签、收起和重启后保留。双击边缘、点击右下角还原按钮或选择菜单栏「恢复面板自动大小」可复位。点击「日报」优先打开 Clawd Studio Kit 的[本机日报中心](http://127.0.0.1:23338/reports/)，即使当天没有日报也能浏览历史。若 HUD 离线或没有提供日报索引，则打开当天已有的本地 HTML。若本地尚未生成，可打开目录，或选择「生成并打开」让 Codex 处理当天的会话片段和待办。不会启用定时任务。
- Codex 卡片在显示和点击时只读核对本机索引及会话文件。兼容单 UUID 和双 UUID 的记录文件，校验首行会话归属。双 UUID 中的第二个 ID 用来查找等待输入的回合，跳转仍使用第一个会话 ID。普通卡片直达原对话，「主会话」打开子任务对应的主对话。「同项目」仅在临时记录结束、同一目录只有一个桌面会话且时间吻合时出现，点击会打开该会话并保留原卡片未读。标为「命令行」的 Codex 终端会话可右键复制恢复命令。缺少记录、索引不可用或有多个候选时，点击仅显示原因。
- 点击 Antigravity 桌面会话卡片会打开 Antigravity（`com.google.antigravity`）并立即收起面板，无需授权。若要自动选择侧栏中的具体会话，右键卡片选「打开辅助功能设置」，允许 Glass Island。子任务定位到主会话。若目标已在其他可见窗口打开，宿主先请求将其置前。否则只在当前聚焦窗口的侧栏中查找并点击链接。只有 Antigravity 在前台、目标窗口获得焦点且页面会话 ID 一致才确认跳转。切换到其他应用或窗口会中止正在进行的侧栏查找。侧栏查找有时间和滚动次数限制，找不到时请手动展开项目或「显示更多」后重试。未授权时不弹窗，未确认定位时保留未读。
- 命令行卡片按本机进程和控制终端定位 macOS 终端（Terminal.app）中的标签页。只有确认目标标签在前台才自动标为已读。Codex 和 Antigravity 会话退出后，可右键显式恢复，需有可核验的锁文件、原项目目录、已安装的 CLI 和运行中的终端。恢复时保留未读。无法定位时可右键复制恢复命令。Claude Code 支持定位交互终端和复制恢复命令。
- 在菜单栏打开 Glass Island 菜单，第一行显示当前宿主实时检查的辅助功能授权状态。若系统开关已打开但这里仍显示未授权，请核对授权列表中的应用是否为正在运行的副本。终端直接启动的进程可能使用不同的权限身份，不能用它代替实际宿主检查。

## 测试

```sh
./FloatingPanel/build.sh --test
```

测试在临时目录构建独立应用，以随机回环端口模拟 HUD，使用临时 HOME 和测试数据。邮件状态与会话跳转都在进程内模拟，无需启动 ClawdKit 或邮箱服务。

SwiftUI 界面在 [Views.swift](FloatingPanel/Views.swift)，尺寸与计数见 [Model.swift](FloatingPanel/Model.swift)，窗口与吸附见 [main.swift](FloatingPanel/main.swift)。共享岛宿主逻辑见 [SharedIsland.swift](FloatingPanel/SharedIsland.swift)。

## 项目颜色与可选的桌面设置

Codex、Antigravity 和 Claude Code 按项目短名使用相同的色点和标签，重启后保持一致。色点与 Clawd Studio Kit 对齐，项目名在浅色与深色下分别调整对比度。状态和未读提示单独显示。不同项目可能共用一种颜色。

默认仍由系统打开已校验的 Codex 会话链接。多开用户可以启动时指定下列环境变量，限定卡片点击使用的桌面实例。

| 变量 | 说明 |
| --- | --- |
| `CODEX_HOME` | 目标账号的本地会话索引目录，使用绝对路径 |
| `GLASS_CODEX_DESKTOP` | 对应桌面的绝对数据目录。仅设置这个变量时启用定向跳转 |
| `GLASS_CODEX_EXECUTABLE` | 可选，默认使用 `/Applications/ChatGPT.app/Contents/MacOS/ChatGPT` |
| `GLASS_CODEX_BUNDLE_ID` | 可选，默认使用 `com.openai.codex` |

请确保索引、HUD 和桌面属于同一账号。定向跳转要求目标已运行，且启动参数严格匹配可执行文件和单个 `--user-data-dir=绝对路径`。仅对唯一匹配的进程发送打开链接的 Apple Event。系统可能请求自动化权限。无法匹配、权限被拒或没有收到确认时会提示，不会尝试默认账号。复制的普通 codex 链接仍由系统处理。

## 可选的待办收件箱

支持 Clawd Studio Kit 的本地收件箱扩展。只在启动时检测到 `~/.gemini/config/scripts/clawd_desk.py` 后启用。请先核对脚本来源和数据目录，按套件的 inbox/README.md 说明单独安装脚本并重启。未安装时保留原有会话、待办和日报入口。

- 桌面端用系统 Python 3 以隔离模式运行本机脚本，使用标准输入输出交换 JSON。脚本读取本机候选，扩展待办库并生成本地检索页。宿主不登录飞书、不下载图片、不创建定时任务。外部整理和授权由用户自行配置。
- 在「待办」中展开候选，可调整标题、优先级与期限后再确认。候选不计入待办数。来源变动需要重新确认，任务完成与恢复仍由本人勾选。正式待办也可通过「飞书原文」跳回对应消息，优先使用本机看板的来源，兼容 HUD 的 `inbox_url`。右键可使用网页或复制链接。
- 右键未完成事项可标记跟进。「展开全部」打开本地检索页。「工作总结」按完成时间查看今天、昨天、本周、本月的记录，并列出近期到期和跟进事项。应用运行时在当地时间 9 点至 18 点前、18 点后各提示一次。底部「日报」仍使用原有生成与打开流程。
- 移走扩展脚本并重启即可停用界面。已有待办、数据库扩展和生成的检索页会保留。
