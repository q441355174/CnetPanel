# PLAN74 Windows 11 本机验收

## 目标

在本机 Windows 11 上以隔离安装前缀完成 daemon、Web、Worker、S4U、Named Pipe、ACL、Event Log 与防火墙的真实验收。

## 十项任务

1. 发布 `win-x64` 自包含验收产物。
2. 安装到隔离前缀并注册隔离服务。
3. 验证 daemon/Web 服务启动与回环监听。
4. 验证主密钥与 SQLite 分域。
5. 验证 Named Pipe 访问边界。
6. 验证 `netpanel-app-*` 账户与目录/secret ACL。
7. 验证 Worker、S4U、Job Object、状态文件与 Event Log。
8. 验证 daemon 重启后业务保留与认领。
9. 验证 Windows 防火墙规则创建与清理。
10. 更新 PLAN60/PLAN74 并清理验收环境。

## 安全边界

- 仅使用隔离服务名、隔离目录与隔离规则，不影响正式系统配置。
- 仅验证 `win-x64`；`win-arm64` 保持 CI 产物路径，不在本轮实机验收。
- 验收结束后移除临时服务、应用账户和防火墙规则。

## 本轮发现并修复

1. Windows SAM 用户名上限 20：`WindowsRunAsIdentity.IsValidAppUser` 从 `<= 128` 收紧为 `<= 20`。
2. Job Object P/Invoke 不能返回抽象 `SafeHandle`：改为具体 `SafeJobHandle`。
3. 无 CPU/内存限制时不要调用 `SetInformationJobObject`（flags=0 会 `ERROR_INVALID_PARAMETER`）。
4. 运行期 secret 文件名为 `.env` 时 `Path.GetExtension` 为空：改为同时接受文件名 `.env` 与扩展名 `.env`。
5. `CreatePipe` 句柄是同步句柄：`FileStream` 必须 `isAsync: false`。

## 状态

- 代码/验收实施：已完成（2026-07-19）
- 本地质量门禁：已通过（format、Release warn-as-error build、全量测试 134、文档/部署静态校验）
- Windows 11 验收：部分通过
  - 通过：`win-x64` 自包含发布；隔离前缀 `C:\NetPanelTest` + `ProgramData\NetPanel`；`NetPanelDaemon`/`NetPanelWeb` 服务启动；Web 回环 `127.0.0.1:8443`；`master.key` 与 SQLite 分域；Named Pipe 普通用户拒绝、SYSTEM/Web 服务可访问；`netpanel-app-demo1` 账户与目录 RX+显式 DENY write ACL；Worker + S4U 低权启动、状态文件、Event Log；daemon 重启后 demo PID/worker PID 保留且可重新认领；防火墙 `NetPanel TCP 18080` 创建与删除；InstallRoot/apps 校验与启动短复验
  - 已补：`scripts/install-windows.ps1` 复制发布产物、worker 旁路 daemon、Database/ApplicationRoot 服务参数、Program Files 引号
  - PLAN75 已补：`Deployment:ApplicationRoot` 并入 `AppValidationOptions`；HTTP 回环 cookie Secure 改为 `SameAsRequest`
  - PLAN76 已补：Windows 隔离 Caddy 503→200 切流与 reload 回滚
  - 遗留：公网 HTTPS/证书未验
