# PLAN44 Windows S4U 低权启动

## 目标

让 Windows daemon 仅以安装期预创建、非管理员本地 app 用户启动业务进程。daemon 通过 LSA S4U 获取无密码令牌，worker 使用该令牌创建业务进程；不接受用户密码、域帐户、任意 SID 或管理员身份。

## 实施

1. 安装脚本创建禁用交互登录、无管理员组成员资格的 `netpanel-app-*` 本地用户；运行身份必须匹配受限 app 用户命名规则。
2. worker 启动请求继续只携带经过 daemon 验证的 `RunAsIdentity`，并拒绝 `Administrator`、`SYSTEM`、域格式及任意非预期名称。
3. worker 通过 `LsaLogonUser` 的 S4U/Kerberos 本地登录包请求令牌；失败时拒绝启动并仅报告非敏感 Win32/NTSTATUS 摘要。
4. 使用 `CreateProcessAsUser` 启动业务进程，保留结构化参数、工作目录、受限环境、stdout/stderr 管道和 Job Object 归属；daemon 不直接持有业务进程。
5. Windows VM 验证 daemon 服务账户的 `SeTcbPrivilege`、S4U 令牌 SID、app 非管理员身份、控制台/GUI 停止、secret ACL 和失败路径。

## 门禁

- 业务进程 token 用户为配置的预创建本地 app 用户，且不属于 Administrators。
- 不存储或传输 app 用户密码；不接受域用户、管理员、SYSTEM 或任意 SID。
- S4U 或 `CreateProcessAsUser` 失败时不回退为 worker/daemon 身份启动。
- app 仍由独立 worker/Job Object 管理，且不启用 `KILL_ON_JOB_CLOSE`。
- 本地构建和模拟测试通过；实际令牌与特权行为仅在 Windows VM 验收后标记为已验证。
