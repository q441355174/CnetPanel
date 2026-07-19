# PLAN34 Windows worker 优雅停止

## 目标

让 daemon 仅通过每个 app 的 worker 控制通道请求停止。worker 接到优雅请求后先请求业务进程退出，等待配置的停止超时；进程未退出时仅调用其自身持有的 `TerminateJobObject`，不由 daemon 杀死 worker 或直接持有业务进程。

## 实施

1. 由 `WindowsPlatformAdapter` 为每次 worker 启动生成不可预测、仅含受限字符的命名管道名称；名称随 worker 状态持久化，不能从 gRPC 或 Web 输入。
2. `ProcessWindowsWorkerLauncher` 用该管道向 worker 发送严格枚举的 `graceful` 或 `force` 命令；连接/响应设置有限超时且不回退到直接杀进程。
3. worker 创建仅允许启动身份连接的命名管道；`graceful` 使用 `CloseMainWindow` 请求 GUI 进程正常退出并等待 `GracefulStopTimeoutSeconds`，超时后调用 `TerminateJobObject`；`force` 立即调用 `TerminateJobObject`。
4. worker 在停止处理中更新状态为 `Stopping`，退出或强制终止后写入 `Stopped` 状态；命令格式、无效命令、重复连接和超时均不能导致任意命令执行。
5. 补充 launcher 的协议测试和 adapter 的管道名称透传测试；Windows VM 验证 GUI/控制台托管应用的实际退出能力、Job Object 强杀范围和 pipe ACL。

## 门禁

- daemon 的 graceful stop 不调用 `Process.Kill`，也不直接持有业务进程句柄。
- 超时和 force 都只由 worker 调用 `TerminateJobObject`，并且 Job Object 不启用 `KILL_ON_JOB_CLOSE`。
- pipe 名称不可由客户端控制，命令只允许 `graceful`、`force`，并限制至启动身份。
- GUI 应用可在超时前通过正常关闭退出；不支持窗口关闭的控制台应用在超时后由 Job Object 终止，行为在文档和 Windows VM 验收中明确记录。
- 本地构建和测试通过；Windows 内核/ACL 行为仅在 Windows VM 验收后标记为已验证。
