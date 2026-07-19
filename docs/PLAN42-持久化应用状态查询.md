# PLAN42 持久化应用状态查询

## 目标

让 `GetStatus` 优先使用平台实况，但在应用未运行时回退到 daemon 持久化的 `AppRuntimeState`，使控制面能区分首次创建、已停止、退避和失败，而不是将所有非运行应用报告为不存在。

## 实施

1. `AppControlService` 查询平台实况；命中时保留其为 liveness 权威来源。
2. 平台未命中时读取对应 App 及其 `AppRuntimeState`；应用配置不存在才返回 NotFound。
3. 将持久化 `RuntimeState`、PID、资源名、启动/就绪时间、重启次数和退出码转换为 `ManagedProcess`；无运行态记录时返回 `Stopped` 的零值运行信息。
4. gRPC `GetStatus` 继续使用现有契约，不暴露 secret、控制管道、worker 状态文件或其他平台内部数据。
5. 增加首次创建、显式停止、失败/退避以及平台实况优先的测试。

## 门禁

- 已配置应用的状态查询不因未运行而返回 NotFound。
- 平台实况覆盖陈旧持久化状态。
- 失败与退避状态可被 Web 和 gRPC 稳定读取。
- 未配置 app 仍返回 NotFound。
- 本地构建和测试通过。
