# PLAN70 Linux inotify 容量诊断

## 目标

将 Ubuntu 目标机验收中发现的 inotify watch 耗尽风险暴露到 daemon 状态和 Web 概览，避免 systemd 或文件监控退化被静默忽略。

## 十项任务

1. 定义可替换的 inotify 容量探测接口。
2. Linux 读取 `/proc/sys/fs/inotify/max_user_instances`。
3. Linux 统计 daemon 当前 inotify 实例数。
4. 计算 Ready、Warning、Critical 与 Unsupported 健康等级。
5. 扩展 daemon 状态 gRPC 契约。
6. daemon 状态服务汇总探测结果。
7. DI 注册 Linux 实现与跨平台安全降级实现。
8. Web 概览展示当前使用量和配额。
9. Warning/Critical 在概览显示可操作提示。
10. 补充单元测试并执行本地门禁。

## 不在本次范围

- 自动修改内核 sysctl 参数。
- 统计全系统、跨用户或跨进程 watch 总量；Linux 内核不提供稳定低权限总量接口。
- 目标机修复操作仍由管理员按部署手册执行。

## 验收标准

- Linux daemon 能报告自身 inotify 实例数与用户实例上限。
- 使用率达到 80% 显示 Warning，达到 95% 显示 Critical。
- Windows 和不可读取 procfs 的环境返回 Unsupported，不影响 daemon 可用性。
- format、Release warn-as-error build、全量测试、文档及部署静态校验通过。

## 状态

- 代码实施：已完成
- 本地质量门禁：已通过（format、Release warn-as-error build、全量测试 128、文档/部署静态校验）
- Ubuntu 复验：已执行（2026-07-19）；会话级将 `max_user_instances` 从 128 提升到 1024 后，daemon 自身 inotify 使用为 1/1024（Ready）。系统级 `max_user_watches` 同步提升到 524288 以消除 systemd watch 警告
