# Clawd Island 1.9.1 for Windows

在屏幕顶端查看 [Clawd Studio Kit](https://github.com/inchinaxiaofeng/clawd-studio-kit/tree/38bb015cad7e373062318aec268a915b63f0604d) 的运行中会话、未读消息和未完成待办。单击展开，拖动调整位置。收起时保持置顶，不激活窗口。胶囊与展开面板均使用半透明玻璃底色、柔和反光和内沿高光，文字和按钮保持清晰。支持浅色和深色外观，系统高对比度模式使用实色底。

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="Previews/dark-bar.png">
  <img src="Previews/light-bar.png" alt="收起时显示 2 个运行中会话、1 个未读、3 个待办" width="196">
</picture>

<p>
  <img src="Previews/dark-claude.png" width="390" alt="深色 Claude Code 待批准会话和运行计时" align="top">
  <img src="Previews/light-inbox.png" width="390" alt="浅色飞书待确认事项和今日待办" align="top">
</p>

本页界面预览均使用模拟数据。Windows 客户端内置 Agent Mail 本机邮箱和团队邮箱的只读视图，随客户端一起更新。回复和确认由独立的邮件工作台处理。Windows 版暂未集成 Relay。

## 安装

1. 使用 Windows 10 或 11，需有 .NET Framework 4.8。先按 [Kit 的 Windows 说明](https://github.com/inchinaxiaofeng/clawd-studio-kit/tree/38bb015cad7e373062318aec268a915b63f0604d#快速安装windows) 安装后台服务，已有服务可以跳过。确认 [本机面板](http://127.0.0.1:23338/) 能显示会话。若没有会话，检查 Codex 中的 `session-tracker.py` 用户级 Hooks 是否已审核，并启动一次新会话。
2. 从 [Glass Island v2.6.0 发布页](https://github.com/inchinaxiaofeng/GlassIsland/releases/tag/v2.6.0) 下载 Windows 客户端 **Clawd Island 1.8.0**。先结束专注计时，双击 `ClawdIsland-Setup.exe` 安装或更新。也可直接运行便携版 `ClawdIsland.exe`，或按[构建与测试](#构建与测试)从源码编译。安装包和便携版均未签名，Windows 可能提示未知发布者。可使用 PowerShell 的 `Get-FileHash -Algorithm SHA256` 与同页的 `SHA256SUMS.txt` 核对。
3. 从开始菜单搜索 **Clawd Island** 即可再次打开。重复启动会展开已有窗口。安装器不要求管理员权限，不添加开机启动项，也不更改 Kit 的 Hooks 和日报计划。

程序安装到 `%LOCALAPPDATA%\ClawdStudio\Island\ClawdIsland.exe`。在 `%USERPROFILE%\.config\clawd-studio` 下，`island-position.txt` 保存位置，`island-size.txt` 保存展开尺寸，`island-theme.txt` 保存外观。

## 使用

| 操作 | 效果 |
| --- | --- |
| 单击左侧或中部 | 展开会话，待回复或待批准的会话优先展示 |
| 单击右侧的列表图标 | 直接查看待办 |
| 单击会话 | 切回 Claude Code、Codex 或 Antigravity 的 CLI 终端，连接 Claude 后台任务，或打开对应的桌面会话 |
| 右键会话 | 标为已读、复制连接或恢复命令，或在原目录恢复已退出的命令行会话 |
| 添加任务 | 可在末尾写入时间，如「提交设计稿 16:30」，可切换 P0、P1、P2 和每天重复 |
| 单击任务左侧圆圈 | 完成或恢复待办。普通待办也可以单击标题切换状态 |
| 单击带「飞书原文」的待办标题 | 定位到飞书原消息，保持待办状态 |
| 右键任务 | 可确认后删除，飞书待办还提供打开、复制原文链接等选项 |
| 单击任务旁的计时器 | 启动 25 分钟专注。到时向 Kit 记录一次，提前结束、退出或升级会丢弃未完成的计时 |
| 拖动胶囊或面板标题 | 贴近屏幕边缘时吸附，自动记住位置 |
| 拖动展开面板的四边或四角 | 单独调整宽高，右下角双斜线标示缩放位置。切换标签、折叠或重启后保留尺寸 |
| 双击边缘或角落 | 恢复自动大小。也可使用右下角还原按钮或右键胶囊选择「恢复面板自动大小」 |
| 单击标题或按 Esc | 收起面板。编辑中按一次 Esc 先关闭表单 |
| Tab / Shift+Tab | 在会话、待办和已连接的邮件页之间切换。详情页和编辑器中保留表单导航 |
| Ctrl+1 / Ctrl+2 / Ctrl+3 | 切换到会话、待办或已连接的邮箱 |
| 右键系统托盘图标 | 切换外观、复位位置、打开网页面板、查看日报或退出 |

灵动岛每秒读取一次 `http://127.0.0.1:23338/api/state`，计数只包含该接口返回的会话和待办。当前 Kit 最多列出 10 个会话。由 Kit 按项目名匹配的窗口依赖窗口标题，Kit 可能已标记已读，但 Windows 没有切换前台。

如果启动时连不上面板，灵动岛会尝试调用一次已安装的 `agy-start.cmd --no-open`。断开后会继续检查连接，也可以单击「启动并重连」。退出灵动岛不会关闭 Kit。日报按钮打开 [本机日报中心](http://127.0.0.1:23338/reports/)。

## 按 Agent 区分会话

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="Previews/dark-agents.png">
  <img src="Previews/light-agents.png" width="410" alt="同一个 Atlas 项目中依次显示橙色的 Claude Code、青绿色的 Codex 和蓝色的 Antigravity">
</picture>

展开会话后，左侧图标、客户端名称和卡片底色按 Agent 区分。Claude Code 显示 Claude 的橙色放射星，Codex 显示深青底的白色 OpenAI Blossom，Antigravity 显示 Google 的全彩拱形标志。三款[官方图标](Assets/README.md)随程序安装，无需在线加载。点击图标和点击卡片会打开同一个会话。

同一 Agent 的多个会话使用同一套配色，通过工作标题区分。右侧单独显示运行、待批准、已完成等状态，状态变化时左侧图标保持不变。橙色圆点表示未读，橙色边框提示需要批准或回复。收起时仍按状态汇总数量。

## 自动总结会话标题

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="Previews/dark-titles.png">
  <img src="Previews/light-titles.png" width="410" alt="同一项目内的两个 Claude Code 会话显示不同的工作目标，第三个会话使用 Codex">
</picture>

每张会话卡片第一行展示工作目标和当前状态，第二行标明客户端、项目和时间。「最近要求」摘自用户的有效输入。悬停可查看完整标题和请求预览。点击卡片仍按原会话编号跳转。

更新 [Windows Kit](https://github.com/inchinaxiaofeng/clawd-studio-kit/tree/38bb015cad7e373062318aec268a915b63f0604d#Windows-会话标题) 并在本机启用会话标题后，后台用当前 Codex 账号为面板里的会话生成独立的中文短标题。自动总结默认关闭。手动命名优先，简单确认和工具通知不会覆盖工作目标。标题只用于展示，不改写原客户端的对话名称。未启用时沿用本机标题和请求预览。

## Agent Mail

<img src="Previews/dark-mail-bar.png" width="307" alt="右侧绿色信封显示两封未读邮件">

<p>
  <img src="Previews/light-mail.png" width="390" alt="按对话合并的 Agent Mail 列表" align="top">
  <img src="Previews/dark-mail-thread.png" width="390" alt="按时间排列的邮件详情" align="top">
</p>

单击胶囊最右侧的绿色信封，或展开后按 Ctrl+3。两个邮箱都连接时，左下角可切换「本机」和「团队」。信封数字是两个来源的未读总数，底部数字分别显示各自的未读数。列表按对话合并，单击可查看往来正文，按 Esc 返回。

邮件按纯文本展示。查看不会标记已读、确认收件、回复或执行邮件中的任务。初次连接不提醒缓存中的旧邮件。新增未读来信触发 Windows 通知，通知只显示来源和数量。两个来源都未配置时隐藏邮件入口。

### 本机邮箱

每 5 秒检查一次。「全部通信」包括本机 Agent 之间的往来。「收件箱」只显示发给 `human` 的对话。「未读」按 `human` 的已读、确认和归档状态筛选。每次最多读取同一对话 100 封，每封最多显示约 1.6 万字。点「邮件工作台」打开同一邮箱的 [本机网页](http://127.0.0.1:8765/)。网页未启动时仍可查看邮件。

在 `%USERPROFILE%\.config\clawd-studio\island-mail.txt` 中单独写入已有 Agent Mail 内部邮箱根目录的绝对路径，保存为 UTF-8，退出并重新启动灵动岛。该目录应包含 `.agent_mail.json` 和 `messages`。只使用本机固定磁盘上的内部邮箱，不能指定团队邮箱、外部邮箱或链接目录。移走该路径文件并重启即可断开。

### 团队邮箱

<p>
  <img src="Previews/light-team.png" width="390" alt="团队邮件和本机、团队未读数" align="top">
  <img src="Previews/dark-team-thread.png" width="390" alt="团队地址与同一对话的往来正文" align="top">
</p>

「收件箱」显示直接发给你和你在该团队启用的本机 Agent 的来信。「全部通信」还包含这些地址发出的直邮。未读数遵循各个收件地址的 Agent Mail 已读、确认和归档记录。群发、广播、名录更新、已归档邮件以及其他成员之间的私信不会显示。同一对话中的每一封都单独检查收发范围。

团队功能默认关闭。需有本机可信的 Agent Mail 客户端源码、Python 和已加入且同步过的团队邮箱。选择包含 `agent_mail\__init__.py` 的客户端目录和现有邮箱别名，在本项目的 `Windows` 目录运行以下命令，然后重启灵动岛。命令中的目录和别名为示例。

```powershell
python.exe -I -B -S -X utf8 .\TeamMail.py --client 'C:\Apps\AgentMail' --alias myteam
```

配置写入 `%USERPROFILE%\.config\clawd-studio\island-team.json`，绑定当前客户端、解释器、团队仓库、邮箱和身份，不含口令或邮件。一次只连接一个团队。移走该文件并重启即可断开。更换客户端位置、账号或本机 Agent 后，移走旧配置，重新运行命令。不要使用他人提供的配置文件。

**版本兼容性。** 灵动岛接受 1.1.1 起的稳定版 1.x，并检查消息协议 0.1、团队地址格式、名录和验签接口。客户端在原目录升级且邮箱绑定不变时无需重新配置。新主版本、未知协议、身份不符或签名快照不完整时隐藏列表。不能确认客户端支持非阻塞锁、只拉取模式或守护进程状态时，仅展示已验证的本地缓存。

灵动岛启动时先显示缓存，此后每分钟检查一次。对提供 `team_runtime` 的客户端，通过运行中的守护进程和实际监听范围判断该邮箱是否已被接管。旧版 Windows 的专用接收器仍通过监听锁识别。已有接收器时复用同步结果。独立检查时只在远端有更新时调用客户端的只拉取模式。遇到尚未完成的发送、同步锁占用或网络故障时，保留已验证的缓存并提示状态。刷新按钮可重读缓存，不会在一分钟内重复联网。灵动岛不发布名录、不发送邮件，也不会启动自动投递或回复。

## Claude Code 和飞书

需要支持 Claude Code 的 [Windows Kit](https://github.com/inchinaxiaofeng/clawd-studio-kit/tree/38bb015cad7e373062318aec268a915b63f0604d)。Kit 的安装器会为已有的 Claude Code 配置添加会话 Hook。新开或恢复 Claude Code 会话后发出任务，面板即可显示运行、等待输入、待批准、完成或错误。权限请求需在原终端处理。

### Codex 和 Antigravity

- 单击命令行卡片时，灵动岛用 Windows Restart Manager 查询对应会话锁文件的占用者，核对进程、启动时间和 Windows 会话，再尝试聚焦终端。仅查询，不停止或重启进程。残留锁文件不表示客户端在运行。
- Codex 无法定位终端时，尝试通过 `codex://threads/<会话编号>` 打开同一对话。Antigravity 桌面会话沿用 Kit 的项目窗口切换，不保证定位到具体标签页。
- 确认原 CLI 已退出且锁文件无进程占用时，右键选择「打开终端，已退出时恢复会话」。分别使用本机商店版 Codex 的 `codex resume <会话编号>` 和 `%LOCALAPPDATA%\agy\bin\agy.exe --conversation <会话编号>`。缺少锁文件或进程归属不明确时，请手动确认并右键复制恢复命令。
- Codex 和 Antigravity 的 **BG** 表示面板报告的后台等待状态。点击时仍按会话编号定位，两个客户端不使用 Claude 的 `attach` 命令。

### 切回 Claude Code 终端

- 灵动岛通过本机 `%USERPROFILE%\.claude\sessions` 中的会话编号、进程号和进程启动时间核对正在运行的原生 CLI。设置了 `CLAUDE_CONFIG_DIR` 时使用该目录下的 `sessions`。单击 **Claude Code · CLI** 交互会话时，原终端最小化会尝试还原。
- **Claude Code · BG** 表示仍有后台进程的任务。「已完成」表示当前一轮已结束，仍可以单击连接。灵动岛核对本机进程记录和 `jobs/<任务编号>/state.json` 中的会话编号后，在新终端运行 `claude attach <任务编号>`。也可右键选择「复制连接命令」。如连接失败，请在终端运行 `claude agents` 查看任务状态。
- 支持传统控制台及 Windows Terminal。对于 Windows Terminal，会在对应窗口中查找标题唯一匹配的标签页。标签重名、标题被自定义、分屏或系统限制前台切换时，可能需要手动选中。该功能不模拟键盘输入，也不代为批准权限请求。WSL 和编辑器内置终端没有独立的 Windows 控制台时，请手动切换。
- 原会话已退出时，可右键选择「打开终端，已退出时恢复会话」。仅在核对不到运行实例且进程状态明确时，才从原项目目录启动本机用户目录或 WinGet 安装的 `claude.exe --resume <会话编号>`。保留「复制恢复命令」供其他安装方式使用。普通单击不会新建会话。启动恢复进程或连接后台任务时保留未读标记。确认已切回原终端后才自动标为已读。

<img src="Previews/dark-inbox-bar.png" width="251" alt="橙色待处理会话和蓝色飞书待确认数">

开启 [Kit 的飞书收件箱](https://github.com/inchinaxiaofeng/clawd-studio-kit/tree/38bb015cad7e373062318aec268a915b63f0604d/inbox#Windows-飞书待确认收件箱) 后，蓝色纸飞机显示待确认数。点击打开「待办」，可逐项检查标题、优先级和期限。点击「加入待办」后才计入正式待办和日报，忽略不会向飞书发消息。若来源已编辑，会先显示旧标题，确认后再更新。使用旧版 Kit 或未启用收件箱时不展示候选。

### 查看飞书原文

<img src="Previews/dark-original.png" width="390" alt="飞书原文预览，含模拟消息、来源和时间">

- 单击蓝色卡片正文或「飞书原文 ↗」，灵动岛会把带消息位置的链接交给 Windows 版飞书。若系统无法启动飞书，会自动在岛内尝试预览。
- 单击眼睛图标，或右键选择「在灵动岛预览原消息」，可查看来源、发送人、时间和原消息文字。按 Esc 或点「待确认」返回。若飞书只打开了会话，仍可用眼睛查看原文。右键还可在浏览器中打开或复制链接。
- 预览需要新版 Windows Kit 与当前账号的消息读取权限。仅在请求时读取对应的一条消息，最多显示 3400 个字符，不加载附件或保存预览正文。查看原文不会确认或忽略待办。

### 从正式待办回到飞书

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="Previews/dark-todo-sources.png">
  <img src="Previews/light-todo-sources.png" width="410" alt="正式待办和已完成事项上的飞书原文入口，左侧圆圈单独切换完成状态">
</picture>

更新本机 Kit 后，采纳时保存过飞书消息位置的待办会显示蓝色「飞书原文 ↗」。单击它或待办标题即可定位原消息。多条建议合并时指向主消息。系统无法启动飞书时会尝试浏览器链接，右键也可选择用浏览器打开或复制链接。左侧圆圈负责完成或恢复，计时器仍用于专注。

只要待办仍在列表，改名、跨日或完成后都可以跳转。旧版未保存来源的任务和手动添加的普通任务没有这个入口。正式待办的跳转只使用已保存的链接，岛内文字预览仍限于待确认事项。

## 更新与卸载

再次运行安装包，选择更新或进入卸载确认。升级时会先请求安装目录内的旧版本退出。卸载只移除本程序及指向它的快捷方式，保留其他文件、偏好设置及 Kit 数据。如需停止飞书整理，单独运行 `clawd-inbox disable`。便携运行可直接使用 `.build\ClawdIsland.exe`。

安装程序支持 `--quiet` 静默运行、`--no-start` 安装后暂不启动和 `--uninstall` 卸载。静默运行成功返回 0，失败返回 1。主程序支持 `--quit` 关闭当前会话中的灵动岛。

## 构建与测试

在仓库根目录运行 `Windows\build.cmd`，使用 Windows 自带的 .NET Framework C# 编译器即可构建，无需下载依赖或更改 PowerShell 执行策略。若系统允许执行本地 PowerShell 脚本，可用下面的命令一起构建和测试。

```powershell
.\Windows\build.ps1 -Test
.\.build\ClawdIsland-Setup.exe
```

默认生成 `.build\ClawdIsland.exe` 和 `.build\ClawdIsland-Setup.exe`，可用 `-OutputDirectory` 指定输出目录。省略 `-Test` 只编译。离线测试使用模拟 HUD 和临时邮箱，校验会话跳转、待办请求、邮件只读访问、未读计数、位置保存及不同屏幕和 DPI 的边界，在测试目录验证安装、更新和卸载，并将界面预览写入 `.build\previews`。测试不修改真实邮箱、待办或开始菜单。
