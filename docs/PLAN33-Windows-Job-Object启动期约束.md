# PLAN33 Windows Job Object 启动期约束

## 目标

将 daemon 已验证的 CPU、内存和优雅停止超时随 `WindowsWorkerLaunchRequest` 固化到独立 worker；worker 在业务进程加入 Job Object 前应用内核级限额，停止时先给业务进程一个受限的优雅退出窗口，超时后仅终止该 app 的 Job。

## 实施

1. 保持 `AppLaunchSpec` 和 `WindowsWorkerLaunchRequest` 仅接收 daemon 从 `ManagedApp` 映射的 `ResourceLimits`、`GracefulStopTimeoutSeconds`；gRPC 和 Web 不增加 Job Object 或任意内核属性输入。
2. `WindowsPlatformAdapter` 透传启动期约束，且继续拒绝不安全的应用 ID、路径和管理员身份。
3. `WindowsJobObject` 在分配业务进程前使用 `JOBOBJECT_EXTENDED_LIMIT_INFORMATION` 配置进程内存上限，使用 `JOBOBJECT_CPU_RATE_CONTROL_INFORMATION` 配置硬 CPU 上限；无对应配置时不设置零值或无效限制，且不设置 `KILL_ON_JOB_CLOSE`。
4. worker 将请求的优雅停止超时写入 worker 状态，供受 ACL 保护的 worker 控制通道消费；本切片先实现状态/契约和 Job Object 内核配置，实际 daemon↔worker 停止控制通道在独立计划完成前不得把强制终止伪称为优雅停止。
5. 为共享契约、Windows adapter 与 Windows-only Job Object 增加测试；Windows VM 集成测试验证限额在 Job Object accounting 中可观测。

## 门禁

- 应用被加入 Job Object 前已配置非空 CPU、内存限额；未配置项不生成零值内核限制。
- 启动请求中的约束只能来自 daemon 已验证的 `ManagedApp` 配置。
- Job Object 不设置 `KILL_ON_JOB_CLOSE`，daemon 也不直接长期持有业务进程。
- 优雅停止的控制语义在 worker IPC 落地前保持明确受限，不能以立即杀死 worker 冒充已完成。
- Windows 专属测试与本地构建、单元测试均通过；内核行为仅在 Windows VM 验收后标记为已验证。
