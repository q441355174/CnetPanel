# PLAN72 对账语义与 daemon 重启保留

## 目标

修复 Ubuntu 验收中暴露的对账误杀问题：daemon 重启后不得停止仍属于配置清单的业务 service；仅清理 disabled 或已删除应用的残留进程。

## 根因

`AppReconciliationService` 仅把 `Enabled=true` 的应用视为 desired set，导致验收中无数据库记录的手动 service 被当作孤儿停止。真正生产语义应是：

1. enabled + 运行中：认领，不重启。
2. enabled + 缺失：按策略恢复。
3. disabled + 仍运行：停止。
4. 数据库已删除 + 仍行：停止。

## 十项任务

1. 对账读取全部配置应用，而非仅 enabled。
2. 仅恢复 enabled 且缺失的应用。
3. 停止仍在运行的 disabled 应用。
4. 停止数据库中已删除应用的残留进程。
5. 运行中的 enabled 应用只认领，不重启。
6. 保持失败启动隔离。
7. 更新单元测试覆盖 claim/restore/disabled/orphan。
8. 在 Ubuntu 用数据库记录的 app 复验 daemon 重启保留性。
9. 更新 PLAN60/PLAN71 相关遗留项。
10. 执行本地质量门禁。

## 验收标准

- enabled + 运行中：daemon 重启后 PID/service 保留。
- enabled + 缺失：对账后重新拉起。
- disabled + 仍运行：对账后停止。
- 数据库无此 app 的 managed 进程：对账后停止。
- format、Release warn-as-error build、全量测试、文档/部署静态校验通过。

## 状态

- 代码实施：已完成
- 本地质量门禁：已通过（format、Release warn-as-error build、全量测试 129、文档/部署静态校验）
- Ubuntu 复验：已通过（2026-07-19）
  - enabled 应用在 daemon 重启后 PID 保留（before=after=11582）
  - disabled 应用被对账停止
  - 无数据库记录的孤儿进程仍会被清理（由单元测试覆盖）