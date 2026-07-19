# PLAN46 Windows Job Object 指标

## 目标

让 Windows 指标流从 worker 持有的业务进程读取 CPU 时间和工作集内存，通过受限控制管道返回给 daemon；daemon 将累计 CPU 时间转换为两次采样间的 CPU 百分比。

## 实施

1. 增加固定 `metrics` 控制命令和严格 `metrics <cpu-ns> <memory-bytes>` 响应，仅允许 worker 返回非负十进制整数。
2. worker 读取其业务进程的 `TotalProcessorTime` 与 `WorkingSet64`；进程已退出时拒绝指标请求而不返回伪造数据。
3. launcher 通过现有受限 Named Pipe 请求和解析指标，不接受客户端自定义命令、PID 或 Event Log 查询。
4. adapter 为 app 保存上次 CPU 时间和采样时间；以逻辑 CPU 数归一化计算百分比，首个样本和无效时间差返回 0。
5. 控制通道继续只允许 `graceful`、`force`、`limits`、`metrics`；指标响应不写入状态文件、审计、日志或 gRPC 以外的持久化介质。
6. 添加 worker 协议、launcher、CPU 计算和 adapter 测试；Windows VM 验证 Job Object/进程指标、CPU 高负载、进程退出竞态与访问权限。

## 门禁

- Windows `StreamMetrics` 返回实际 CPU 百分比和内存字节数，不再固定 CPU 为 0。
- daemon 不直接长期持有业务进程句柄，指标经 worker 控制管道返回。
- 指标协议不能执行任意命令、选择任意 PID 或泄露 secret/控制管道。
- 首样本、进程退出和无效采样间隔不会导致异常或虚假 CPU 峰值。
- 本地构建和测试通过；真实 Windows 指标精度和权限在 VM 验收后标记为已验证。
