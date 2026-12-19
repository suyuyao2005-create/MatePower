# 内屏刷新率

进入「显示与切换」查看当前桌面逻辑刷新率和活动信号。两者可能不同，例如 60 Hz 桌面仍可使用 120 Hz 信号。读数只说明 Windows 的显示路径，不能据此判断面板实际功耗。

## 如何识别动态刷新率

需要 Windows 11 x64、可识别的电池、单一活动的内置显示路径和标准方向。仅使用与当前信号分辨率一致、方向与色深匹配的驱动模式。多屏、外接显示路径或无法配对内屏时暂停。软件不按品牌、型号或固定分辨率放行。

1. 通过 [QueryDisplayConfig](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-querydisplayconfig) 读取正在使用的显示路径。优先识别 [Windows 的 DRR 标记](https://learn.microsoft.com/en-us/windows/win32/api/wingdi/ns-wingdi-displayconfig_path_info)，保留逻辑刷新率的分数表示和对应的信号档位。
2. 若未启用，检查本机在该内屏和分辨率上保存的回读组合。保存的标识只用于匹配。每次实际写入前重新预检。
3. 缺少已确认组合时，从 [驱动模式标志](https://learn.microsoft.com/en-us/windows-hardware/drivers/ddi/d3dkmthk/ns-d3dkmthk-_d3dkmdt_displaymode_flags) 获取虚拟刷新率，和原生列表取交集。仅在当前或驱动首选信号上，用 [SetDisplayConfig 的 SDC_VALIDATE](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setdisplayconfig) 筛选少量候选。预检不应用配置，也不证明可用。需要用户手动切换并回读到 DRR 标记和匹配的两种刷新率，再保存到自动策略。
4. [Windows DRR 依赖 VRR 和至少 120 Hz 的刷新能力](https://support.microsoft.com/en-us/windows/hardware/display-graphics/change-the-refresh-rate-on-your-monitor-in-windows)。仅有两个固定模式不能证明支持。未确认时仍可选择固定档，也可以先在 Windows 高级显示中启用 DRR，然后重新识别。

## 减少插拔闪黑

| 选择 | 行为 |
|---|---|
| 两侧 DRR | 两边使用同一个动态组合。若已经匹配，任何电源事件都不写入显示模式 |
| 插电同信号 | 如离电 DRR 60/120 Hz、插电固定 120 Hz。仅改变虚拟路径和 DRR 标志。信号不同或驱动拒绝时跳过，不降级为物理切换 |
| 插电更高刷新率 | 如插电 144 Hz。物理时序变化可能短暂黑屏。若驱动首选时序与动态组合匹配，尝试在一次提交中完成切换 |

驱动或厂商服务仍可能在插拔时主动重设屏幕。这里没有无黑屏保证。重复事件会先核对模式，供电不稳定时停止，同一状态下失败后 15 秒内不重复尝试。切换后回读，若未保留目标且模式确实变化，只在原内屏、路径与供电仍匹配时尝试恢复。若提示无法回退，请检查 Windows 高级显示。

新安装默认关闭自动切换。预设按钮只载入草稿，保存偏好不会立即改变屏幕。「切换一次」需确认，并且不替代保存。0.4 的偏好仍能读取，但不含面板绑定。升级后请在 DRR 已启用时重新保存；在尚未确认时，旧的离电自动请求将暂停。卸载或回退前请使用新版维护工具。管理员创建的旧任务可能需要同一账户的管理员权限才能移除。

## 事件任务

安装版勾选自动切换并保存后，当前账户使用低权限交互任务，在电源来源改变、登录和唤醒时短暂启动主程序的 `--display-sync` 入口。任务没有计时轮询，不打开窗口，不启动校准。手动切换时仍以你此刻选的模式为准。保存偏好不会触发切换。暂停后保留事件入口，触发时读取开关即退出。

程序只接管路径与账户均匹配的社区版任务。若个人版任务仍在使用，先备份再完成本机迁移。公共安装包不会覆盖个人版、读取旧实验或替用户迁移。安装器回退程序和卸载时移除匹配的显示任务。请使用新版维护工具回退，勿直接用旧程序覆盖新版。

偏好位于 `%LOCALAPPDATA%\MatePowerCommunity\display-mode.txt`。事件执行失败时仅保留最新一条错误于 `display-error.txt`。系统权限不足时，可使用手动切换。不要为此关闭系统安全设置。
