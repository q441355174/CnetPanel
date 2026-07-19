# PLAN54 Windows S4U 低权进程启动

## 目标

实施 PLAN44 的核心安全路径：Windows Worker 必须以预创建的非管理员本地 app 账户启动业务进程，不能回退为 worker 或 daemon 身份。

## 实施范围

1. 使用 `LsaLogonUser` 和 MSV1_0 S4U 获取无密码本地账户 token。
2. 将 token SID 与 `机器名\netpanel-app-*` 账户 SID 对比，并拒绝 Administrators 成员。
3. 将 S4U token 复制为 primary token。
4. 使用 `CreateProcessAsUser`、Unicode 环境块和 Win32 stdout/stderr 管道启动业务进程。
5. 业务进程以挂起状态创建，加入既有 Job Object 后才恢复主线程。
6. 保留结构化参数、工作目录、运行期 secret 环境变量、日志和指标能力。

## 安全约束

- 不接收、存储或传输 app 用户密码。
- 不接受域账户、SID、Administrator、SYSTEM 或不符合 `netpanel-app-*` 的账户名。
- S4U、SID 校验、管理员校验或 `CreateProcessAsUser` 失败时直接拒绝启动。
- 不保留 `Process.Start` 身份回退路径。

## 验收标准

- 命令行转义和环境构造有自动化测试。
- Worker 编译产物不再通过普通 `Process.Start` 创建业务进程。
- Release `warnaserror` build、全量测试和格式检查通过。
- `SeTcbPrivilege`、真实 token SID、非管理员身份和失败路径仅在 Windows VM 验收后标记完成。

## 状态

- 代码修复：已完成
- 本地质量门禁：已完成（format、Release warn-as-error build、95 项测试）
- Windows 本机：命令行、身份边界和 Win32 导出入口测试通过
- Windows VM：未完成
