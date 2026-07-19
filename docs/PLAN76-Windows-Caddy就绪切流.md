# PLAN76 Windows Caddy 就绪切流

## 目标

在 Windows 11 管理员会话上隔离安装 Caddy，验收 website 未就绪 503、就绪后 reverse_proxy 200，以及 daemon 对 Caddyfile 的 validate/reload/失败回滚。

## 十项任务

1. 编写 PLAN76 并固定隔离路径。
2. 下载/放置可移植 `caddy.exe`（不装系统服务）。
3. 安装 NetPanel 到隔离前缀，注入 `Caddy:ExecutablePath` 与 `Caddy:ConfigurationPath`。
4. 准备 website demo（回环 + `/health`）与 hosts 域名。
5. 启动 Caddy 读取 daemon 发布的 Caddyfile。
6. 创建 website 并启动，确认未就绪返回 503。
7. 等待就绪监控切流，确认 reverse_proxy 200。
8. 触发非法配置/reload 失败路径，确认 last-known-good 回滚。
9. 记录 Windows 服务参数与 ACL 是否需要单独调整。
10. 清理 Caddy/NetPanel/hosts/账户并更新 PLAN60/76。

## 安全边界

- Caddy 仅本机隔离目录运行，不注册系统服务。
- 仅用本地 HTTP（`EnableHttps=false`），不申请公网证书。
- 验收结束删除临时域名 hosts、进程、目录与 app 账户。

## 验收结果（2026-07-19）

### 通过

- 可移植 Caddy `v2.11.4`：`C:\NetPanelTest76\caddy\caddy.exe`（本地 zip SHA256 校验）
- daemon binPath 注入：
  - `--Caddy:ExecutablePath=C:\NetPanelTest76\caddy\caddy.exe`
  - `--Caddy:ConfigurationPath=C:\NetPanelTest76\caddy\Caddyfile`
- website `site.acceptance.local` + `EnableHttps=false`
- 停止态 / 维护态：`respond "Service unavailable" 503` → HTTP **503**
- 运行态：`reverse_proxy 127.0.0.1:18080` → HTTP **200** `upstream-ok`
- `caddy validate` 合法配置通过；非法 Caddyfile 拒绝（exit 1）
- Caddy 进程不在时 `reload` 失败：daemon 返回 `FailedPrecondition`，保留 last-known-good

### Windows 参数 / ACL 结论

- **不需要**为 Caddy 单独注册 Windows Service；本用隔离 `caddy run` 足够。
- **需要**在 daemon 服务参数中显式传 `Caddy:ExecutablePath` 与 `Caddy:ConfigurationPath`（默认 `caddy` PATH 与 `BaseDirectory/caddy/Caddyfile` 在隔离验收下不够用）。
- Caddy 目录/ACL：默认 Administrators/SYSTEM Full、Users RX 可用；daemon 以 LocalSystem 写 Caddyfile 无额外 ACL 调整。
- `EnableHttps=false` 时 Caddy 日志有 “HTTP port only, no automatic HTTPS” 警告，符合预期。
- 注意：启动瞬间若业务进程已 listen 可能直接 200，跳过可见 503 窗口；**停止 website 后可稳定复现 503**。

### 清理

- 已删除 `NetPanelDaemon`/`NetPanelWeb`、app 账户、`C:\NetPanelTest76`、`ProgramData\NetPanel`
- 已移除 hosts 中 `127.0.0.1 site.acceptance.local`

## 状态

- 代码/验收实施：已完成（2026-07-19）
- 本地质量门禁：已通过（既有单元测试覆盖 Caddy 503/reload；本轮实机验收通过）
- Windows Caddy 验收：已通过
- 复验（2026-07-19，Caddy 2.11.4）：已通过
  - 启动前 apply-proxy：503 `Service unavailable`
  - 启动后就绪切流：200 `upstream-ok` + `reverse_proxy 127.0.0.1:18080`
  - 停止后：503
  - validate 合法通过 / 非法拒绝；reload 失败保留 last-known-good
