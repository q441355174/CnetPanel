# PLAN58 Daemon DI 与可选 DDNS 隔离

## 目标

解除未配置 DNS Provider/公网 IP Probe 时对整个 `SupervisorGrpcService` 的依赖注入阻断，使应用管理、登录、日志和维护等非 DDNS RPC 可以正常解析和调用。

## 实施

1. `DdnsManagementService` 将同步后端改为可选依赖。
2. 未配置同步后端时，公网 IP 检测返回空结果，手动同步明确拒绝执行；DDNS 配置 CRUD 仍可用。
3. daemon 开启 `ValidateOnBuild`，在启动阶段发现已注册服务的依赖缺口。
4. gRPC 回归测试不再注入测试 DNS Provider，验证非 DDNS RPC 与可选同步后端解耦。

## 验收

- `DdnsSyncService` 未注册时，`SupervisorGrpcService` 仍可构造并执行 `ListApps`。
- 不引入伪造或静默成功的 DNS Provider。
- format、Release `warnaserror` build、全量测试和部署静态检查通过。
- 真实 DNS Provider 和公网 IP Probe 留给后续独立计划。

## 状态

- 代码修复：已完成
- 本地质量门禁：已通过（format、Release warnaserror build、全量测试 100）
- Linux SSH：已通过（format、Release build、全量测试、文档/部署校验、daemon 启动冒烟）
