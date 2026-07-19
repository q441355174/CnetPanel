# PLAN52 本机 IPC 最小权限

## 目标

收紧 Web 与 Supervisor Daemon 的本机 gRPC 传输权限，避免 Unix Domain Socket 或 Windows Named Pipe 被无关本地账户访问。

## 实施范围

1. Unix Socket 目录创建后固定为 `0750`。
2. Kestrel 启动并创建 Unix Socket 后固定 socket 为 `0660`。
3. Linux 安装脚本创建专用 `netpanel` 组，并让 daemon 以该组创建运行目录和 socket。
4. Windows Kestrel Named Pipe 显式设置 `CurrentUserOnly = true`，锁定同一账户和相同提权级别访问。
5. 扩展部署静态校验，并增加 Linux 文件模式测试。

## 不在本次范围

- 独立 Web 服务账户与 `SupplementaryGroups=netpanel` unit。
- Windows 跨服务账户 Named Pipe DACL；当前模型要求 Web 与 daemon 使用同一 Windows 服务账户。
- 真实 Unix group、Windows token 和 Named Pipe 拒绝访问 VM 验收。

## 验收标准

- Unix Socket 目录不允许 other 账户访问，socket 不允许 other 账户读写。
- Windows Named Pipe 显式启用 `CurrentUserOnly`。
- Linux 安装脚本创建并使用专用 IPC 组。
- Release `warnaserror` build、全量测试和格式检查通过。

## 状态

- 代码修复：已完成
- 本地质量门禁：已完成（format、Release warn-as-error build、85 项测试）
- 部署静态约束：已用 PowerShell 复核；Linux chmod 测试待 Ubuntu CI 实际执行
- Linux/Windows VM：未完成
