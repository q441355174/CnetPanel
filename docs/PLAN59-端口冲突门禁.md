# PLAN59 端口冲突门禁

## 目标

补齐 P1-4：在应用配置创建、端口变更和启动前拒绝已占用 TCP 端口，覆盖系统 IPv4/IPv6 listener 与 NetPanel 应用间冲突。

## 实施

1. 使用 .NET `IPGlobalProperties.GetActiveTcpListeners()` 查询当前系统 TCP listeners，不解析平台私有文本格式。
2. 创建配置和修改端口时检查系统占用与数据库中其他应用的端口。
3. 应用启动前再次检查系统占用，覆盖配置保存到启动之间的竞争窗口。
4. SQLite 唯一索引继续作为并发写入的最终兜底。

## 验收

- 被真实 `TcpListener` 占用的端口会被识别。
- 不可用端口不能保存为应用配置，也不能启动应用。
- 未改变端口的配置更新不因正在运行的自身 listener 被误拒绝。
- format、Release `warnaserror` build、全量测试和部署静态检查通过。

## 状态

- 代码修复：已完成
- 本地质量门禁：已通过（restore、format、Release warn-as-error build、全量测试 106、文档/部署静态校验）
- 发布产物：PowerShell (`pwsh`) 当前环境缺失，`win-x64` 发布待在 Windows CI 或具备 PowerShell 的环境执行
- Linux SSH：部分通过（Ubuntu 24.04；自包含 daemon 启动、systemd transient service 与低权用户路径验证；真实 TCP listener 冲突已由自动化测试覆盖）
- 目标机验收：Ubuntu 已部分完成；仍需按 [PLAN60](PLAN60-目标机MVP验收.md) 执行 RHEL 与 Windows VM，以及 Ubuntu 的 Caddy/TLS/firewall 实测
