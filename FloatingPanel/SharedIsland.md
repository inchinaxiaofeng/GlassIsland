# 共用一个灵动岛

Glass Island 管理位置、吸附和收起态。Clawd Studio Kit 提供会话和待办，Agent Mail Float 与 Relay 分别维护自己的窗口和界面。各应用通过 macOS 用户会话内的 `DistributedNotificationCenter.default()` 交换状态，使用 `object: nil`、属性列表格式的 `userInfo` 和即时投递。

| 通知名 | 发送者 | 字段 |
|---|---|---|
| `local.clawdstudio.island.host.v1` | Glass Island | `frame` 为 AppKit 全局坐标的 `NSStringFromRect`，`visible`、`expanded` 为布尔值，`mailReplacesIsland` 为可选布尔值 |
| `local.clawdstudio.island.mail.v1` | Agent Mail | 未读数 `unread`、可选的待审总数 `reviews` 和待确认数 `confirmations` 为非负整数，`expanded`、`online` 为布尔值 |
| `local.clawdstudio.island.command.v1` | Glass Island | `target` 为 `mail` 或 `relay`，`action` 只允许 `show`、`hide`，`frame` 为收起后的岛坐标，`mailReplacesIsland` 为可选布尔值，邮箱 `show` 可带 `review: true` |

## 邮箱待审 · 宿主 2.4.24

- `reviews` 是所有待审邮件的总数，其中已收到结果、尚待确认的数量为 `confirmations`。两者分别缺省为 0。计数上限为 2147483647，拒绝布尔值、小数、负数及待确认数超过总数的状态包。待审与未读分开计数。
- 邮箱在线且待审总数大于 0 时，在蓝色信封右侧显示橙色待审入口。显示总数，超过 99 显示 99+。悬停或通过辅助功能可读出准确的待审、待确认数。收到新反馈时只提示，不自动展开或抢焦点。待审归零、断联或收到旧版状态包时撤下橙色入口。
- 点击待审入口或在聚焦的 Clawd Studio Kit 面板按 ⌘4 时，宿主在邮箱展开请求中附加布尔值 `review: true`。普通邮箱入口、⌘3、Tab 切换和收起命令不传此字段。待审沿用邮箱窗口和原有锚点。邮箱已展开时，计数变化不会移动面板。该命令只请求显示列表，不代表任何审批决定。
- 只有 Agent Mail 显示邮件内容、会话和结果。宿主不接收这些内容，不代替用户处理邮件。

## 展开面板拖动

Glass Island 2.4.22 在 host.v1 声明布尔值 `panelDrag: true`。Agent Mail Float 1.5.1 和 Relay 1.2.2 在用户拖动标题时自行移动窗口，松手后仅向 `local.clawdstudio.island.move.v1` 发送一次 `source`（`mail` 或 `relay`）和 `frame`（AppKit 全局坐标的 `NSStringFromRect`）。邮箱同时需要 `mailReplacesIsland: true`。

宿主只接受当前展开面板的有效位置，根据顶边中心所在屏幕吸附并保存相对位置。客户端收到新锚点后重新对齐，独立位置保持不变。旧版宿主未声明能力时仍可拖动收起条。面板内容、按钮和样式由各应用管理，位置通知不携带业务数据。

## 窗口与消息

- 两端每 2 秒报告一次，状态改变时立即更新。六秒以上没有收到对端消息，在下一次检查时解除共享。宿主隐藏或退出时主动报告不可见。
- 宿主的心跳和两种显隐命令都带 `mailReplacesIsland: true`。支持该能力的邮箱对齐原收起条顶边。旧宿主缺少此字段时，邮箱沿用下方 6 pt 间距。
- 邮箱展开时宿主窗口暂时让位，继续发布 `visible: true`、`expanded: false` 以及原收起条的 `frame`。未读数变化不会弹窗。可用菜单栏「展开 Clawd Studio Kit」切回 Clawd Studio Kit。
- 邮箱收起时恢复共享条。邮箱退出且未发送收起状态时，宿主在心跳超时后恢复单岛。手动隐藏宿主或退出时才发布 `visible: false`，收起和超时均不撤销手动隐藏。
- 常驻计数占固定位置，超过 99 显示 99+。瞬时提示每项 3 秒，去重后最多另排 4 项，队列满时保留最新项。邮箱展开时不增加岛高度，避免遮挡或挪动邮箱。
- 分布式通知对同一用户的其他进程可见，不能验证发送者。只传递显示状态和计数，不传邮件、任务内容、身份凭据或链接。通知不得触发读信、发信、确认、删除或任意命令。
- 新接入的工具应复用宿主的位置和展开规则。增加入口时优先保持现有点击区稳定，次要入口放在展开视图中。当前版本支持 Clawd Studio Kit、Agent Mail 和 Relay。

运行 `./FloatingPanel/build.sh --test` 会在进程内模拟邮件状态和显隐请求，不发送真实跨进程通知，不连接用户邮箱。

## 键盘切换 · 宿主 2.4.10、Agent Mail Float 1.3.3、Relay 1.2.1

各窗口只在用户点击选中或从已选面板切入，且自身仍为键盘焦点窗口时响应按键。Tab 和 Shift + Tab 在按下时切换，Esc 按下时收起，忽略自动重复。输入框保留 Tab 导航。鼠标悬停、心跳和位置变化不获取焦点，不注册全局热键。

宿主心跳携带布尔值 `focusNavigation: true`。点击入口或通过键盘切换时，宿主向目标窗口发送带有 `focus: true` 的 show 请求。可见并已接入的对端可用 `local.clawdstudio.island.navigate.v1` 请求切换，`source` 仅允许 mail 或 relay，`direction` 仅允许 next 或 previous。宿主只接受与当前展开面板匹配的来源，并根据已连接的入口决定下一项。Esc 由各面板直接收起，不广播按键或输入内容。旧客户端忽略新增字段。

## Relay · 宿主 2.4.0，客户端 1.1.0

宿主在原 host.v1 中附加 `relaySlot: true` 及 `exiting`。只有支持这一能力的宿主才可让 Relay 切换为共享模式。Relay 收到旧版宿主消息时保持独立。Relay 向 `local.clawdstudio.island.relay.v1` 发送 `visible`、`expanded` 两个布尔值、`calls`、`limit` 两个 0 至 500 的整数以及 `phase`。阶段限定为 idle、running、pausing、paused、stopping、stopped、done、error。从宿主 2.4.16 起，Relay 入口是宽 42 pt 的图标按钮。状态和进度通过悬停提示和辅助功能提供。Relay 仍自行绘制展开面板。

Relay 仅在最近 6 秒内收到可见且支持 Relay 的宿主心跳时，接受 command.v1 中发给 `relay` 的 show/hide。显隐命令不能传递工作台链接、业务请求或执行代码。共享时 Relay 展开占用宿主位置，收起时不再显示第二个浮窗。收到宿主退出消息或心跳中断时，Relay 恢复独立位置。宿主手动隐藏时只隐藏共享界面。Relay 主动隐藏、退出或断联时，宿主移除其入口。两侧继续独立处理邮箱心跳和 Relay 心跳。
