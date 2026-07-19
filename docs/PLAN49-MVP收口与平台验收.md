# PLAN49 MVP 收口与平台验收

## 目标

将 PLAN1、PLAN8、PLAN10-12、PLAN26-48 已有实现收敛为可验证的 MVP，明确“代码完成”和“目标系统验收完成”的边界，优先修复运行态查询与 Linux 观测数据语义。

## 本次实施范围

1. `GetStatus` 合并平台实况与持久化运行态，保留重启次数、最近退出码和最近就绪时间。
2. Linux journald 日志解析真实时间戳。
3. Linux `CPUUsageNSec` 使用相邻采样计算 CPU 百分比，首次采样和计数器回退返回 0。
4. 为以上行为补充单元/集成测试，并通过全量质量门禁。

## 延后但不可标记完成的验收项

- Windows S4U/`CreateProcessAsUser` 低权启动（PLAN44）。
- systemd/Windows Service 真实生命周期、IPC ACL、Job Object 和 Event Log 权限 VM 验收。
- Caddy、证书、双栈 DDNS 和四个 RID 产物的目标机部署验收。

## 验收标准

- 持久化运行态字段不会在平台进程存在时被清零。
- Linux 日志返回 journald 中的时间，而不是读取时刻。
- Linux CPU 首次采样为 0，后续采样按处理器数归一化，计数器回退不产生负值。
- `dotnet format`、`dotnet build --warnaserror`、`dotnet test` 全部通过。
- 文档明确记录本地测试通过但平台 VM 尚未完成的项目。

## 状态

- 代码修复：已完成（状态查询、Linux 日志时间戳、Linux CPU 采样）
- 本地质量门禁：已完成（format、Release warn-as-error build、全量测试）
- Linux/Windows VM：未完成
