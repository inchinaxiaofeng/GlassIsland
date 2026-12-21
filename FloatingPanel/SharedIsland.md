# 共用一个灵动岛

Clawd Float 管理位置、吸附和收起态。Agent Mail Float 保留自己的窗口和草稿。两个应用通过 macOS 用户会话内的 `DistributedNotificationCenter.default()` 交换状态，使用 `object: nil`、属性列表格式的 `userInfo` 和即时投递。

| 通知名 | 发送者 | 字段 |
|---|---|---|
| `local.clawdstudio.island.host.v1` | Clawd | `frame` 为 AppKit 全局坐标的 `NSStringFromRect`，`visible`、`expanded` 为布尔值，`mailReplacesIsland` 为可选布尔值 |
| `local.clawdstudio.island.mail.v1` | Agent Mail | `unread` 为非负整数，`expanded`、`online` 为布尔值 |
| `local.clawdstudio.island.command.v1` | Clawd | `target` 固定为 `mail`，`action` 只允许 `show`、`hide`，`frame` 为收起后的岛坐标，`mailReplacesIsland` 为可选布尔值 |

## 窗口与消息

- 两端每 2 秒报告一次，状态改变时立即更新。六秒以上没有收到对端消息，在下一次检查时解除共享。宿主隐藏或退出时主动报告不可见。
- 宿主的心跳和两种显隐命令都带 `mailReplacesIsland: true`。支持该能力的邮箱对齐原收起条顶边。旧宿主缺少此字段时，邮箱沿用下方 6 pt 间距。
- 邮箱展开时宿主窗口暂时让位，继续发布 `visible: true`、`expanded: false` 以及原收起条的 `frame`。未读数变化不会弹窗。可用菜单栏「展开面板」切回 Clawd。
- 邮箱收起时恢复共享条。邮箱退出且未发送收起状态时，宿主在心跳超时后恢复单岛。手动隐藏宿主或退出时才发布 `visible: false`，收起和超时均不撤销手动隐藏。
- 常驻计数占固定位置，超过 99 显示 99+。瞬时提示每项 3 秒，去重后最多另排 4 项，队列满时保留最新项。邮箱展开时不增加岛高度，避免遮挡或挪动邮箱。
- 分布式通知对同一用户的其他进程可见，不能验证发送者。只传递显示状态和计数，不传邮件、任务内容、身份凭据或链接。通知不得触发读信、发信、确认、删除或任意命令。
- 新接入的工具应复用宿主的位置和展开规则。增加入口时优先保持现有点击区稳定，次要入口放在展开视图中。当前版本提供 Clawd 和 Agent Mail 两个入口。

运行 `./FloatingPanel/build.sh --test` 会在进程内模拟邮件状态和显隐请求，不发送真实跨进程通知，不连接用户邮箱。
