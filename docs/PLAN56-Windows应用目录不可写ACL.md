# PLAN56 Windows 应用目录不可写 ACL

## 目标

补齐 PLAN55 的权限闭环：即使应用目录存在继承 ACL，`netpanel-app-*` 账户也不能写入、删除或修改权限，只能读取并执行应用文件。

## 实施

1. 在工作目录和可执行文件 ACL 中为 app SID 添加显式拒绝写入、删除、改权限和取得所有权规则。
2. 保留已有宿主 ACL 和 app 的 ReadAndExecute 权限，避免影响 daemon 更新和管理员维护。
3. 在部署静态校验中强制检查 ReadAndExecute 与显式 Deny 同时存在。

## 验收

- `WindowsPlatformAdapter.StartAppAsync` 仍在 worker 启动前完成账户和 ACL 准备。
- Windows app ACL 同时包含 ReadAndExecute Allow 与 no-write Deny。
- format、Release `warnaserror` build、全量测试和部署静态校验通过。
- NTFS 实际拒绝写入行为仍需 Windows VM 使用非管理员 app 账户验证。

## 状态

- 代码修复：已完成
- 本地质量门禁：已通过（format、Release warnaserror build、全量测试 99、部署静态检查）
- Windows VM：未完成
