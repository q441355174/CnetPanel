# PLAN32 启动期服务约束

## 目标

将已校验的 CPU/内存限制和优雅停止超时在应用创建 transient service 时固化为 unit 属性，避免服务在启动后短暂处于无资源限制或默认停止超时状态。

## 实施

1. 扩展内部 `AppLaunchSpec`，仅携带 daemon 从受验证配置读取的 `ResourceLimits` 与 `GracefulStopTimeoutSec`；gRPC 和 Web 不暴露 systemd property 输入。
2. Linux adapter 在参数化 `systemd-run` 调用中固定生成 `TimeoutStopSec=`，并在配置非空时生成 `CPUQuota=`、`MemoryMax=`；继续禁止 scope 和任意 property 透传。
3. Windows worker 请求同步携带等价资源/停止约束，为 Job Object 实现消费；本计划不宣称完成 Windows 内核级限额验证。
4. `AppControlService` 从 `ManagedApp` 映射约束并传入平台层；运行期 `ApplyResourceLimitsAsync` 保留给已启动服务的显式调整。
5. 扩展 Linux/Windows adapter 与控制服务测试，覆盖全部属性、缺省限制、边界值和无 scope 路径。

## 门禁

- Linux 应用启动时即拥有配置的 `TimeoutStopSec`、CPU 和内存约束。
- 限额未配置时不产生无效或零值 unit property。
- 客户端无法提交任意 systemd property，且不出现 `--scope`。
- 本地质量门禁与 SSH Linux 编译、测试、发布验证通过。
