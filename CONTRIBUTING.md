# 开发与发布说明

代码与资产保留版权。许可确定前暂不接收第三方代码。请只提交脱敏的问题描述。

## 目录与约束

| 路径 | 责任 |
|---|---|
| src/WindowsProbe.cs、PowerStore.cs | 单次设备识别、电源 API、覆盖层读取 |
| src/Model.cs、Formats.cs、Advisor.cs | 设置白名单、数据解释、平台判定与推荐 |
| src/Transaction.cs、Calibration.cs | 核对、回滚、可替换时钟与 EPP 对照 |
| src/DeepPolicy.cs、DeepTrial.cs | 多参数候选、复核门槛、重放和筛选 |
| src/Pulse.cs、DeepPage.cs | 仅供实际确认后执行的计算线程与校准向导，离线测试不链接这两项 |
| src/App.cs、Pages.cs、Shell.xaml | WPF 界面、用户授权与进度 |
| src/RecoveryBook.cs、Bundle.cs | 恢复历史、程序文件替换与回退 |
| src/Compatibility.cs、SafetyPage.cs | 兼容性白名单、恢复和续航预算界面 |
| setup/Setup.cs | 当前账户安装器兼独立恢复工具，内嵌同一次编译的便携程序 |
| tests | 隔离的模拟后端、可控时钟、静态检查 |

增加一种机型时，应先给出脱敏的拓扑和能力样例，测试缺少字段、覆盖层歧义、原值变更、部分失败和撤销。未经验证时保持通用规则。不要仅凭型号给出固定 MHz 或自动写入。新增写入项必须有明确的推荐依据、边界检查、回读和恢复流程。

## 发布前检查

- 在干净的 Windows x64 环境运行 ` .\build.ps1 -Test `。CI 使用 [checkout](https://github.com/actions/checkout) 和 [upload-artifact](https://github.com/actions/upload-artifact)。构建产物会保留在对应运行中，不自动创建 Release。
- 先核对版权、发布权限、漏洞反馈渠道。核对 Git 历史，排除用户数据、绝对路径、凭据和旧版归档。构建时仅提交源码和必要资产。
- 发布稳定版前，在获授权的独立测试设备上验证安装、DPI、键盘导航、重复启动、模拟模式与卸载。分平台验证插电与离电预览、拒绝访问、取消、恢复及厂商覆盖。测试应由设备使用者主动发起。
- 检查中英文系统下 powercfg 的输出。有条件再扩展其他语种。核实实际界面与文档一致。
- 视发行需要签名，签名后重新生成 SHA-256。发布页明确版本、架构、校准范围、已验证机型和已知限制。使用新版本号时同步更新窗口、程序集、安装器和变更记录。
