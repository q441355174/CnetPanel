# PLAN30 生命周期监督与退避重启

## 目标

将现有状态机接入 daemon 监督循环：应用异常退出或 readiness 连续失败后，按重启策略、指数退避和最大次数恢复；失败期间保持代理撤流。

## 范围

1. 新增生命周期监督服务，使用平台实况作为 liveness 权威来源，并读取/更新 `AppRuntimeState` 的状态、退出码、重启次数、启动与就绪时间。
2. 对已启用但平台已不再承载的应用，根据 `RestartPolicy` 计算 `Stopped`、`Backoff` 或 `Failed`；不把管理员主动停止误判为崩溃。
3. 对 readiness 服务标记为 `Failed` 的应用进入同一退避逻辑；达到退避时间后才调用 `AppControlService.StartAsync`。
4. 使用 `TimeProvider` 计算退避到期与稳定运行时长；稳定运行达到 60 秒后重置重启计数。此次不加入随机抖动，确保单机行为和测试可重现；抖动留待多节点设计。
5. 对 Website 进入 Backoff、Failed、Stopped 或重启 Starting 时发布既有 Caddy 服务，确保不生成真实 upstream 路由。
6. 调整启动对账：仅处理首次认领和孤儿清理，缺失应用交由生命周期监督按策略恢复，避免绕过退避。

## 测试

- OnFailure 对异常消失进入 Backoff，Never/正常退出不重启，Always 可重启。
- 退避未到期不启动，到期只启动一次；超过上限进入 Failed。
- 稳定运行后重启计数清零。
- readiness 失败进入 Backoff 并撤销 Website 路由。
- 管理员显式停止后不触发自动重启。

## 门禁

- 自动恢复完全遵循策略和退避，不能被对账循环绕过。
- 业务应用在 Backoff/Failed/Stopped 期间不接收 Caddy 流量。
- daemon 重启后基于平台实际状态和持久化运行状态继续监督，不重复启动健康应用。
- 本地质量门禁与 SSH Linux 编译、测试、发布验证通过。
