# PLAN51 Daemon 服务宿主集成

## 目标

让 Supervisor Daemon 正确接入 systemd 和 Windows Service 生命周期，使安装脚本注册的服务具备启动、停止和就绪通知语义。

## 实施范围

1. 使用 `Microsoft.Extensions.Hosting.Systemd` 接入 systemd lifetime。
2. 使用 `Microsoft.Extensions.Hosting.WindowsServices` 接入 Windows Service lifetime，并固定服务名为 `NetPanelDaemon`。
3. Linux unit 从 `Type=simple` 改为 `Type=notify`，与 daemon 就绪通知一致。
4. 扩展部署静态校验，防止宿主集成或 `Type=notify` 被移除。

## 不在本次范围

- systemd、SCM 的真实目标机启动和故障恢复验收。
- Unix Domain Socket 权限、Named Pipe ACL 和服务账户创建。
- Windows S4U/`CreateProcessAsUser` 低权业务进程启动（PLAN44）。

## 验收标准

- Daemon 同时配置 `UseSystemd` 和 `UseWindowsService`，普通控制台运行保持可用。
- systemd unit 使用 `Type=notify`。
- Release `warnaserror` build、全量测试和格式检查通过。
- 目标机行为在 VM 验收前不标记完成。

## 状态

- 代码修复：已完成
- 本地质量门禁：已完成（restore、format、Release warn-as-error build、84 项测试）
- 部署静态约束：已用 PowerShell 复核
- Linux/Windows VM：未完成
