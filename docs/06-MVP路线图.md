# 06 MVP 路线图

先跑通闭环，别一上来全做。

> **安全底线（贯穿所有迭代，不可后置）**：业务进程一律降权运行（P0-1）、
> 加密密钥与密文分域（P0-3）、面板不裸奔（P0-5）。这些在 MVP 第一版就要做对。

## 第一迭代（MVP：跑通最小闭环）

目标：能通过面板安全地管住一个 .NET app 的生死并看到日志。Linux 与 Windows 各自完成同等验收闭环。

1. **Daemon 核心（混合方案，见 [01](01-架构设计.md)/[04](04-跨平台适配.md)/[08](08-Daemon状态机与重启策略.md)）**
   - Linux：`systemd-run --unit=netpanel-app-<id>` 创建 transient `.service`，以 `User=` 降权；日志读 journald。
   - Windows：独立 worker + Job Object 承载 app，以预创建低权本地用户启动；日志写 Windows Event Log。
   - 两端均实现优雅停止、超时强杀、崩溃自动重启、指数退避、reconcile 与 readiness。
   - `ExecPath` 白名单、结构化参数与路径规范化，禁止 shell / `cmd.exe` / PowerShell 注入（P0-1）。
2. **平台服务托管**：Linux 以 systemd unit 托管 daemon；Windows 以 Windows Service 托管 daemon/worker（开机自启 + 崩溃拉起）。
3. **Blazor 面板**
   - 登录认证（含 CSRF/安全 cookie）、面板经 Caddy 反代不绑 0.0.0.0（P0-5）
   - app 列表、启停按钮、查看日志
   - **端口唯一性校验**（P1-4）
4. **单站点反代**：一个网站的 Caddy 反代 + 自动 HTTPS
   - Caddyfile 生成先 `caddy validate` 再 reload，失败回滚，原子写（P1-2）
   - **就绪探针通过（`Running`）才切流**，防 502（P1-1）
5. **数据层**：daemon 为 SQLite 唯一写者 + WAL + EF Core Migrations（P1-3）

## 第二迭代

- CPU / 内存监控图表（读 `/proc` 或 cgroup）
- 日志轮转与清理
- 面板与 daemon 拆分部署（权限隔离落地）
- 多 app / 多站点管理
- 环境变量、工作目录、运行用户等属性配置

## 第三迭代（进阶）

- cgroup v2 资源限制（CPU/内存配额）
- SELinux 策略模块（RHEL）
- 多用户 / 角色权限 + 2FA
- 部署/更新流程：上传发布包、版本管理、一键回滚
- 防火墙自动开端口（ufw / firewalld 适配）

## 里程碑验收标准（MVP）

功能：
- [ ] 主机重启后，daemon 自动起来并据 systemd transient service（Linux）或 worker/Job 状态（Windows）恢复/认领应管理的 app
- [ ] 手动 kill 掉业务进程，daemon 能在退避后自动拉起
- [ ] 面板停掉不影响业务进程继续运行
- [x] **重启 daemon 本身也不杀业务进程**（自升级前提，P0-2/P1-6）
- [ ] 通过面板能启停 app 并实时看到日志
- [ ] 一个绑定域名的网站可通过 Caddy 自动获得 HTTPS 访问，且启动期间不返回 502

安全（MVP 即验收，非二期）：
- [x] 业务进程确以低权身份运行（Linux 用 `ps` 确认非 root；Windows 确认非管理员本地用户）
- [x] ExecPath 填入 shell 解释器/越界路径被拒绝
- [ ] 加密密钥不与 DB 同域；面板重启后会话/加密数据仍有效
- [ ] 面板未监听公网 0.0.0.0，经反代访问且走 HTTPS
- [x] Caddyfile 写坏时能被 `validate` 拦下并回滚，不影响其他站点

> 注：本清单按目标机实测更新；Ubuntu/Windows 已部分验收，RHEL 已跳过，公网 HTTPS 与开机后恢复仍待实测。
