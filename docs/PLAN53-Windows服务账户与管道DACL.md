# PLAN53 Windows 服务账户与管道 DACL

## 目标

让 Windows Web 与 Supervisor Daemon 使用不同账户运行，同时只允许固定的 Web 虚拟服务账户访问 daemon Named Pipe。

## 实施范围

1. Web 接入 Windows Service lifetime，服务名固定为 `NetPanelWeb`。
2. 安装脚本使用无密码虚拟账户 `NT SERVICE\NetPanelWeb` 注册 Web 服务。
3. daemon 安装模式显式启用跨账户管道；开发模式继续使用 `CurrentUserOnly`。
4. Named Pipe DACL 只授权 daemon 当前 SID 完全控制，以及固定 Web 服务 SID 读写。
5. Web 服务账户仅获得 Data Protection 目录修改权限，不获得 daemon 主密钥和 SQLite 权限。

## 不在本次范围

- 启动 Web 服务所需的管理员用户名和密码哈希配置下发。
- Windows S4U/`CreateProcessAsUser` 低权业务进程启动（PLAN44）。
- 真实 SCM 服务 SID、DACL 拒绝访问和服务启动 VM 验收。

## 验收标准

- 未启用安装模式时 Named Pipe 保持 `CurrentUserOnly = true`。
- 安装模式关闭 `CurrentUserOnly`，但提供受保护 DACL，不能退化为无 ACL 管道。
- Web 服务使用固定虚拟账户且只获得必要目录权限。
- Release `warnaserror` build、全量测试和格式检查通过。

## 状态

- 代码修复：已完成
- 本地质量门禁：已完成（restore、format、Release warn-as-error build、86 项测试）
- Windows 本机：DACL 构造测试与安装脚本语法检查通过
- Windows VM：未完成
