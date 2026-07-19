# PLAN55 Windows 应用账户与 ACL

## 目标

为 PLAN54 的 S4U 启动路径提供受控本地账户和文件权限，确保 `netpanel-app-*` 账户预创建、非管理员、不可交互登录，并只能读取执行自身应用目录。

## 实施范围

1. 使用 `NetUserAdd` 幂等创建本地 `netpanel-app-*` 账户，生成一次性随机复杂密码但不存储、记录或传输。
2. 检查账户直接或间接本地组，拒绝 Administrators 成员。
3. 使用 LSA 添加 `SeDenyInteractiveLogonRight` 和 `SeDenyRemoteInteractiveLogonRight`。
4. 在 Windows app 启动前，为账户授予工作目录继承式读/执行权限和可执行文件读/执行权限。
5. Windows 运行期 secret 目录与文件使用受保护 ACL，只允许 daemon 当前 SID、SYSTEM 和 Administrators 完全控制；app 仅通过环境变量接收 secret。

## 安全约束

- 不接受域账户、SID 或任意账户名。
- 不把 app 账户加入任何管理员组。
- 不授予应用目录写权限，不授予 app 账户 secret 文件读取权限。
- 账户创建、组校验、登录权利或 ACL 设置失败时拒绝启动。

## 验收标准

- `WindowsPlatformAdapter.CreateRunAsIdentityAsync` 不再是占位实现。
- `StartAppAsync` 在 worker 启动前完成账户和 ACL 准备。
- Windows secret ACL 有自动化测试且不存在 Users/Everyone 允许规则。
- Release `warnaserror` build、全量测试和格式检查通过。
- 真实账户创建、登录拒绝和 S4U 启动仅在 Windows VM 验收后标记完成。

## 状态

- 代码修复：已完成
- 本地质量门禁：已通过（format、Release warnaserror build、全量测试 99）
- Windows VM：未完成
