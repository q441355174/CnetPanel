# PLAN36 Windows worker 存活对账

## 目标

让 daemon 仅认领由存活 worker 和存活业务进程共同证明的 `Running` 状态；检测到 worker 或业务进程消失时，将状态文件原子标记为 `Failed`，交由既有生命周期监督按退避策略恢复，而非把陈旧 JSON 当作运行实例。

## 实施

1. 为 `WindowsPlatformAdapter` 引入可替换的进程存活检查器；生产实现只检查 PID 是否存在且未退出，测试使用确定性替身。
2. 查询时验证 state 文件名、`AppId`、worker PID、业务 PID、状态和控制管道名称；不匹配或无效 JSON 不认领为受管实例。
3. 对 `Starting`/`Running`/`Stopping` 状态，只要 worker 或业务进程已消失，就用同一 state 文件原子写入 `Failed`、保留诊断 PID 和启动时间，并设置确定的非零退出码。
4. 查询返回 `Failed` 的跨平台运行态，使生命周期监督将其纳入既有退避恢复；不在 adapter 中自行重启或删除状态文件，避免 worker 已失联但业务进程仍存活时发生重复拉起。
5. 覆盖健康认领、worker 消失、业务进程消失、App ID/文件名不匹配和无效控制管道状态；Windows VM 验证真实 PID 重用、worker 崩溃和 daemon 重启后的恢复。

## 门禁

- 陈旧 `Running` JSON 不能阻止失败检测，也不能被当作健康实例。
- worker 或业务 PID 消失后，失败状态可持久化并进入既有生命周期退避。
- 无效状态文件不触发启动、停止或业务进程直接操作。
- adapter 不擅自删除状态文件或绕过生命周期策略重启应用。
- 本地构建和测试通过；真实 Windows 进程与权限行为仅在 VM 验收后标记为已验证。
