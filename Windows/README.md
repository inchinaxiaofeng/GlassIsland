# Clawd Island for Windows

在屏幕顶端查看 [Clawd Studio Kit](https://github.com/inchinaxiaofeng/clawd-studio-kit/tree/feat/windows-support) 的运行中会话、未读消息和未完成待办。单击展开，拖动调整位置。收起时保持置顶，不激活窗口。Windows 客户端使用 WPF 绘制半透明渐变、内沿高光和阴影，支持浅色和深色外观。

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="Previews/dark-bar.png">
  <img src="Previews/light-bar.png" alt="收起时显示 2 个运行中会话、1 个未读、3 个待办" width="196">
</picture>

<p>
  <img src="Previews/dark-sessions.png" width="390" alt="深色会话列表和运行计时" align="top">
  <img src="Previews/light-tasks.png" width="390" alt="浅色待办列表和专注计时按钮" align="top">
</p>

以上预览使用模拟数据。Windows 版暂未集成 macOS 的 Agent Mail Float 和 Relay。

## 安装

1. 使用 Windows 10 或 11，需有 .NET Framework 4.8。先按 [Kit 的 Windows 说明](https://github.com/inchinaxiaofeng/clawd-studio-kit/tree/feat/windows-support#快速安装windows) 安装后台服务，已有服务可以跳过。确认 [本机面板](http://127.0.0.1:23338/) 能显示会话。若没有会话，检查 Codex 中的 `session-tracker.py` 用户级 Hooks 是否已审核，并启动一次新会话。
2. 双击本地构建的 `ClawdIsland-Setup.exe`，确认后会为当前用户安装并打开灵动岛。安装包未签名，Windows 可能提示未知发布者。请核对来源，也可以按下文从源码构建。
3. 从开始菜单搜索 **Clawd Island** 即可再次打开。重复启动会展开已有窗口。安装器不要求管理员权限，不添加开机启动项，也不更改 Kit 的 Hooks 和日报计划。

程序安装到 `%LOCALAPPDATA%\ClawdStudio\Island\ClawdIsland.exe`。位置和外观分别保存在 `%USERPROFILE%\.config\clawd-studio\island-position.txt` 和 `island-theme.txt`。

## 使用

| 操作 | 效果 |
| --- | --- |
| 单击左侧或中部 | 展开会话，待回复或待批准的会话优先展示 |
| 单击右侧的列表图标 | 直接查看待办 |
| 单击会话 | 优先使用 Codex 的会话链接，其他情况由 Kit 按项目名查找窗口 |
| 右键会话 | 将未读标为已读，或复制支持的终端会话恢复命令 |
| 添加任务 | 可在末尾写入时间，如「提交设计稿 16:30」，可切换 P0、P1、P2 和每天重复 |
| 单击任务 / 右键任务 | 切换完成状态 / 确认后删除 |
| 单击任务旁的计时器 | 启动 25 分钟专注。到时向 Kit 记录一次，提前结束、退出或升级会丢弃未完成的计时 |
| 拖动胶囊或面板标题 | 贴近屏幕边缘时吸附，自动记住位置 |
| 单击标题或按 Esc | 收起面板。编辑中按一次 Esc 先关闭表单 |
| Tab 或 Ctrl+1 / Ctrl+2 | 非编辑状态下切换会话和待办 |
| 右键系统托盘图标 | 切换外观、复位位置、打开网页面板、查看日报或退出 |

灵动岛每秒读取一次 `http://127.0.0.1:23338/api/state`，计数只包含该接口返回的会话和待办。当前 Kit 最多列出 10 个会话。项目名匹配依赖窗口标题，Kit 可能已标记已读，但 Windows 没有切换前台。终端命令只在用户选择时复制，不会被自动执行。

如果启动时连不上面板，灵动岛会尝试调用一次已安装的 `agy-start.cmd --no-open`。断开后会继续检查连接，也可以单击「启动并重连」。退出灵动岛不会关闭 Kit。日报按钮打开 [本机日报中心](http://127.0.0.1:23338/reports/)。

## 更新与卸载

再次运行安装包，选择更新或进入卸载确认。升级时会先请求安装目录内的旧版本退出。卸载只移除本程序及指向它的快捷方式，保留其他文件、偏好设置及 Kit 数据。便携运行可直接使用构建产物 `ClawdIsland.exe`。

安装程序支持 `--quiet` 静默运行、`--no-start` 安装后暂不启动和 `--uninstall` 卸载。静默运行成功返回 0，失败返回 1。主程序支持 `--quit` 关闭当前会话中的灵动岛。

## 构建与测试

在仓库根目录运行 `Windows\build.cmd`，使用 Windows 自带的 .NET Framework C# 编译器即可构建，无需下载依赖或更改 PowerShell 执行策略。若系统允许执行本地 PowerShell 脚本，可用下面的命令一起构建和测试。

```powershell
.\Windows\build.ps1 -Test
.\.build\ClawdIsland-Setup.exe
```

默认生成 `.build\ClawdIsland.exe` 和 `.build\ClawdIsland-Setup.exe`，可用 `-OutputDirectory` 指定输出目录。省略 `-Test` 只编译。离线测试使用模拟 HUD，校验会话跳转、待办请求、位置保存及不同屏幕和 DPI 的边界，在测试目录验证安装、更新和卸载，并将界面预览写入 `.build\previews`。测试不修改真实待办或开始菜单。
