# PLAN37 Windows 运行期资源约束

## 目标

让 daemon 对已运行 app 的资源调整通过其 worker 控制管道应用到对应 Job Object，避免 daemon 直接持有业务进程句柄或忽略 `ApplyResourceLimitsAsync`。

## 实施

1. 将 worker 控制协议扩展为固定 `limits <cpu-or-dash> <memory-or-dash>` 命令；格式固定、字段数量受限，CPU 仅为 1–100，内存仅为正整数 MB。
2. `WindowsPlatformAdapter.ApplyResourceLimitsAsync` 只接受既有 `ResourceLimits` 数据；读取已验证 worker 状态并委托 launcher，不向 gRPC 或 Web 公开 Job Object 属性。
3. worker 复用同一个 Job Object，收到有效更新后重新设置 CPU rate 和进程内存上限；缺省值清除其对应的先前限制，不生成零值限额或任意内核参数。
4. 控制管道继续只允许枚举的 `graceful`、`force`、`limits`；更新确认前不报告成功，非法命令返回拒绝并继续等待后续有效命令。
5. 增加适配器和 launcher 管道协议测试；Windows VM 验证运行中 CPU/内存限额的设置、收紧、放宽和清除。

## 门禁

- 运行期更新不使用 daemon 直接操作业务进程，也不重启 worker/app。
- 只能更新 CPU 和内存限制；命令注入和任意 Job Object 属性均被拒绝。
- 缺省 CPU/内存可清除同类既有限制，不产生零值或无效限额。
- 更新请求必须命中当前存活、已验证的 worker 状态。
- 本地构建和测试通过；Windows 内核限额效果仅在 VM 验收后标记为已验证。
