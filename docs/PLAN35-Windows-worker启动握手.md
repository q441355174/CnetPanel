# PLAN35 Windows worker 启动握手

## 目标

消除 launcher 与 worker 对同一状态文件的竞争写入；仅由 worker 记录已启动状态，launcher 在返回前确认 worker 已创建业务进程、发布 `Running` 状态和控制管道名称。

## 实施

1. `ProcessWindowsWorkerLauncher` 不在 `Process.Start` 后写入临时状态，避免较晚的 `Starting` 覆盖 worker 已写入的 `Running` 状态。
2. launcher 限时轮询 worker 状态文件；仅在状态为 `Running`、worker PID 与已启动 worker 一致、业务 PID 有效且控制管道名称存在时返回。
3. worker 启动失败、异常退出或就绪超时返回明确错误；launcher 不把未就绪 worker 暴露为已成功启动的应用。
4. worker 成功读取启动请求后立即删除请求 JSON，缩短其中运行期 secret 文件路径和控制元数据的落盘时间；删除失败必须记录到标准错误而不能阻止既有启动流程。
5. 增加 launcher 就绪状态判定测试，以及请求文件清理、超时和异常退出的 Windows VM 集成测试。

## 门禁

- `WindowsWorkerStateFile` 的 `Running` 状态只能由对应 worker 写入，launcher 不覆盖它。
- `StartAppAsync` 成功返回时，状态中 worker PID、业务 PID、管道名和 `Running` 状态均已可用。
- worker 未就绪、提前退出或状态伪造均不能被作为成功启动返回。
- 启动请求 JSON 在 worker 读取后不残留；其中任何内容不经 gRPC、审计或日志返回。
- 本地构建和测试通过；Windows VM 验证进程竞争、失败路径和 ACL 后才标记 Windows 行为已验收。
