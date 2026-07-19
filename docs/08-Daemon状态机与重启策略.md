# 08 Daemon 状态机与重启策略

进程管家的核心逻辑。这一篇把「怎么管一个进程」讲到可编码粒度。

## 单个 App 的状态机

```
        start()                    进程退出(code=0, policy≠Always)
 Stopped ───────▶ Starting ──▶ Running ──────────────────────────▶ Stopped
   ▲                 │             │
   │            拉起失败      进程异常退出 / 健康检查失败
   │                 │             │
   │                 ▼             ▼
   │              Backoff ◀──── Crashed
   │                 │
   │      退避计时到 & 未超 MaxRestarts
   │                 │
   │                 └────────▶ Starting
   │
   │  stop() 在任意状态
   └──────────────────────────  Stopping ──(SIGTERM→SIGKILL)──▶ Stopped
```

### 状态定义
| 状态 | 含义 |
|------|------|
| `Stopped` | 未运行，且不该运行（用户停止或从未启动） |
| `Starting` | 正在拉起，尚未确认存活 |
| `Running` | 正常运行中 |
| `Crashed` | 异常退出，等待判定是否重启 |
| `Backoff` | 已排程重启，等待退避计时 |
| `Stopping` | 收到停止指令，正在优雅关闭 |
| `Failed` | 超过 MaxRestarts，放弃并告警（需人工介入） |

## 重启退避算法（指数退避 + 抖动）

```csharp
// 第 n 次重启（n 从 0 计）
delay = min(BaseMs * 2^n, MaxMs)
delay += random(0, delay * 0.1)   // 加抖动，避免多 app 同时重启形成尖峰
```

- `RestartCount` 在进程**稳定运行超过阈值**（如 60s）后清零，避免长期运行偶发
  崩溃被误判为「崩溃循环」。
- 超过 `MaxRestarts` 进入 `Failed`，停止自动重启并产生审计/告警记录。
- 只有 `RestartPolicy` 允许时才重启（`Always` 总重启；`OnFailure` 仅非零退出码
  重启；`Never` 不重启）。

## 拉起机制：通过 systemd 瞬态单元（不直接 fork）

> 落实 [01-架构设计.md](01-架构设计.md) 的混合方案，解决
> [13-设计坑点与风险.md](13-设计坑点与风险.md) 的 P0-1/P0-2/P0-4。

daemon **不用 `Process.Start` 直接拉起业务进程**，而是为每个 app 创建一个命名的
systemd transient `.service`。必须使用不带 `--scope` 的 `systemd-run`，或 D-Bus
`StartTransientUnit`；scope 不能承载 `User=`、`WorkingDirectory=` 与停止超时等执行语义。

```
systemd-run --unit=netpanel-app-<id> \
  -p User=<RunAsUser> -p Group=<group> \
  -p WorkingDirectory=<dir> -p TimeoutStopSec=<GracefulStopTimeoutSec>s \
  -p MemoryMax=<MemLimitMb>M -p CPUQuota=<CpuLimitPercent>% \
  --setenv=ASPNETCORE_ENVIRONMENT=<env> ...(其余非敏感 env) \
  <ExecPath> <Args>
```

敏感值不通过 `--setenv` 注入：daemon 在 `/run/netpanel/app-secrets/<id>/` 创建由
`RunAsUser` 持有、权限 `0600` 的临时文件，再以 service 的 `EnvironmentFile=` 或应用约定
文件路径引用；停止/删除 app 时清理该目录。

由此获得：
- **降权运行**（`User=`）→ 业务进程不再是 root，杜绝 P0-1 提权。
- **脱离 daemon 生命周期** → daemon 重启/升级不杀业务进程（P0-2 存活、P1-6 自升级）。
- **资源限制**（`MemoryMax`/`CPUQuota`）→ 复用内核 cgroup，省掉自研（P2-1）。
- **日志入 journald** → 免去自研管道排空（P0-4）与日志轮转（P2-2）。

> daemon 用编程方式创建 transient unit（D-Bus `StartTransientUnit`，或封装
> `systemd-run` 命令并**参数化传参、严格转义**防注入）。`ExecPath` 须经白名单/
> 路径规范化校验（见 [05-权限与安全.md](05-权限与安全.md) P0-1 对策）。

## 优雅停止流程

停止 = 停对应的 transient `.service`，语义交给 systemd：

1. 状态转 `Stopping`
2. `systemctl stop netpanel-app-<id>`（systemd 发 `SIGTERM`）
3. 由单元的 `TimeoutStopSec`（映射自 `GracefulStopTimeoutSec`）控制等待
4. 超时 systemd 自动升级为 `SIGKILL`
5. 确认单元 inactive 后转 `Stopped`

> daemon 自身收到 SIGTERM（`PosixSignalRegistration`）时**只落盘状态并退出监控循环，
> 绝不停止业务 transient service**——这正是解耦后 daemon 能安全重启/升级的前提。

## 僵尸/孤儿问题：交给 systemd

- 业务进程的父进程是 systemd（PID 1 侧），**回收由 systemd 负责**，daemon 不再
  背负 `wait()` 义务，从根上消除自研管家的僵尸风险。
- app 自己 fork 的子孙进程也在同一 transient service 的 cgroup 内，`systemctl stop` 会清理整个
  cgroup，不留孤儿。

## daemon 重启后的对账（Reconcile）

daemon 启动时（**依赖 systemd 记录的现存 transient service，可靠性远高于扫 /proc 比对 PID**）：

1. 读 `Apps`（应运行集）+ 查询 `netpanel-app-*.service`（应运行的实况）
2. 逐一比对：
   - 该跑且 service 存在且 active → **认领**（重新挂监控/就绪探针），不重启
   - 该跑但无 service 或已 failed → 按重启策略拉起
   - 不该跑但 service 还在 → 停止并清理
3. `AppRuntimeState` 仅作展示/审计的辅助记录，**权威运行态以 systemd 为准**，
   避免 PID 复用误判。

## Windows 平台执行语义

Windows 复用同一状态机和退避算法，但由 `WindowsPlatformAdapter` 执行：

1. daemon 启动独立 `netpanel-worker-<id>.exe`；worker 创建 Job Object，并以预创建的低权本地用户启动 app。
2. worker 保持受 ACL 保护的 Named Pipe 与状态文件；daemon 重启后连接仍存活的 worker 并重新挂载日志、指标和 readiness 监控。
3. 停止先由 worker 请求 app 优雅退出；超过 `GracefulStopTimeoutSec` 后调用 `TerminateJobObject`。强制停止只终止对应 Job。
4. liveness 以 worker 与 app 进程均可查询为准；日志由 worker 异步写入 Windows Event Log，指标来自 Job Object accounting。
5. worker 不使用 `KILL_ON_JOB_CLOSE`。worker 意外退出时 daemon 先判定 app/Job 是否仍存在，再按 restart policy 认领或重启，避免重复拉起。

## 健康检查：区分存活（liveness）与就绪（readiness）

> 解决 [13-设计坑点与风险.md](13-设计坑点与风险.md) P1-1：「进程活着 ≠ 服务可用」。

- **存活（liveness）**：transient service active、主进程未退出。用于崩溃检测→触发重启。
- **就绪（readiness）**：GET `HealthCheckUrl` 通过，代表端口已 listen、依赖加载完
  （EF 迁移、预热）。

状态机的 `Running` **以就绪探针通过为准**，而非「进程刚拉起」：
- 进程拉起后先进 `Starting`，就绪探针首次通过才转 `Running`。
- **反代切流、判定「启动成功」都等 `Running`**，否则 Caddy 把流量打向尚未 listen 的
  端口会返回 502（见 [03-模块设计.md](03-模块设计.md) 反代联动）。
- 就绪连续失败 N 次 → 视为异常，走 Crashed 分支按策略重启。
- 未配 `HealthCheckUrl` 时退化为：端口可连通即视为就绪（TCP 探测），仍优于「拉起即就绪」。
