# PLAN60 目标机 MVP 验收

## 目标

在受控的 Ubuntu、RHEL、Windows Server 2022 或 Windows 11 虚拟机上，验证本地自动化测试无法证明的服务宿主、低权进程、IPC ACL、日志、资源限制与部署行为。任一失败平台不得标记为 MVP 已完成。

## 前置条件

- 使用隔离 VM、快照和专用测试域名；不得在生产主机首次执行。
- 从 CI 或本地发布目录取得对应 RID 的带 `SHA256SUMS` 产物，并先验证校验和。
- 准备一个仅监听 `127.0.0.1` 的测试 .NET 应用；它应输出日志、响应健康检查，并可被手动终止。
- 记录 OS 版本、.NET/Caddy/systemd 版本、安装账户、命令输出和失败日志。

## Linux：Ubuntu 与 RHEL

1. 执行 `scripts/install.sh`，确认 daemon systemd unit 已启用，Web 保持回环监听，SQLite 与主密钥不在同一目录。
2. 在 Ubuntu 和 RHEL（SELinux enforcing）各创建一个受管应用，填入受限 app 用户、绝对路径、回环端口和健康检查地址。
3. 尝试 root 用户、shell 路径、越界路径、重复端口、已监听 IPv4/IPv6 端口；全部必须被拒绝。
4. 启动应用并验证 `systemctl status netpanel-app-<id>.service`、`ps` 用户、`journalctl` 日志、CPU/内存限制与应用详情页状态一致。
5. 终止业务进程，确认退避重启、重启计数和审计日志；重启 daemon 后确认业务服务未被意外杀死且可被重新对账。
6. 停止应用，确认优雅停止超时后才升级强制终止，并清理运行期 secret 文件。
7. 以不同的本地账户访问 Unix Socket，确认仅安装脚本配置的 IPC 组拥有访问权限。
8. 配置一个测试站点，验证 Caddy 配置校验、失败回滚、未 ready 时不切流，以及 HTTPS 证书申请与 IPv4/IPv6 路径。

## Windows：Windows Server 2022 或 Windows 11

1. 执行 `scripts/install-windows.ps1`，确认 `NetPanelDaemon` 与 `NetPanelWeb` 服务注册、Web 只绑定回环、主密钥不位于 SQLite 目录。
2. 创建受管应用并验证 app 本地账户存在、无交互/远程交互登录权限，应用以非管理员身份运行。
3. 检查应用目录和 secret 目录 ACL：app 身份具有运行所需读/执行或 secret 读取权限，Users/Everyone 不具有写入或读取 secret 的权限。
4. 启动应用，确认 Worker、Job Object、状态文件、Named Pipe DACL、Event Log 和面板状态一致；验证日志洪泛不阻塞业务进程。
5. 在运行期修改 CPU/内存限制，确认 Job Object 指标与面板指标变化；优雅停止和强制停止均终止整个 Job。
6. 终止 worker 或业务进程，确认状态被标记失败、监督策略符合预期；重启 daemon 后确认不重复启动或错误认领。
7. 以非 `NetPanelWeb` 服务账户尝试访问 daemon Named Pipe，必须被拒绝；验证 `NetPanelWeb` 的授权访问可用。
8. 对 junction/symlink secret 路径、端口冲突、无效 S4U 身份和 Caddy 失败回滚执行拒绝路径验证。

## 通过标准

- 每个平台的步骤均有命令输出、截图或结构化日志留档。
- 低权身份、IPC ACL、secret ACL、生命周期恢复和日志来源均由实际 OS 行为验证。
- 所有发现的问题创建后续 PLAN；修复后重新执行受影响平台的完整清单。

## 状态

- 验收手册：已完成
- Ubuntu 24.04 SSH：部分通过（2026-07-19 PLAN71 + PLAN72 + PLAN73）
  - 通过：自包含 `linux-x64` SHA-256、systemd daemon 启动、Unix Socket/密钥权限、inotify 配额修复后 Ready、Caddy validate/reload/非法配置拒绝与回滚、UFW IPv4/IPv6 TCP 规则创建与删除、enabled 业务 service 在 daemon 重启后保留、disabled 业务 service 被对账停止、网站未就绪 503 与就绪后 reverse_proxy 200 切流
  - 遗留：公网 HTTPS/证书申请未验；UFW 现保持启用并仅放行 OpenSSH
- RHEL VM：跳过（用户决定，2026-07-19）
- Windows 11 本机：部分通过（2026-07-19 PLAN74 + PLAN75 + PLAN76）
  - 通过：`win-x64` 自包含发布；隔离安装与 `NetPanelDaemon`/`NetPanelWeb` 服务；Web 回环监听；主密钥/SQLite 分域；Named Pipe DACL（用户拒绝、SYSTEM/Web 可用）；`netpanel-app-*` 账户与目录 ACL；Worker/S4U/状态文件/Event Log；daemon 重启后业务保留与认领；防火墙规则创建与清理；InstallRoot/apps 校验与启动短复验
  - 已补：安装脚本复制发布产物/worker 旁路；`Deployment:ApplicationRoot` 并入校验根；HTTP 回环 cookie Secure 策略
  - PLAN76 已补/复验：隔离 Caddy 2.11.4；启动前/停止 503；就绪 reverse_proxy 200；validate 拒绝非法配置；reload 失败保留 last-known-good；daemon 需显式 `Caddy:ExecutablePath/ConfigurationPath`
  - 遗留：公网 HTTPS/证书未验；`win-arm64` 未做实机验收
