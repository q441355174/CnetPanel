# PLAN26 安装与服务注册

## 目标

补齐 Linux / Windows 的安装准备、服务注册和部署验收说明，使发布产物具备落地到目标机的脚手架。

## 已实现内容

1. Linux 安装脚本：`scripts/install.sh`
   - 创建程序、配置、数据、日志、运行时目录
   - 生成 `master.key` 与 Data Protection 目录
   - 安装并启用 `netpanel-daemon.service`
   - 在支持 SELinux 的系统上执行 `restorecon`
2. systemd unit 模板：`scripts/netpanel-daemon.service`
   - 使用 `ExecStart=__PREFIX__/daemon/Supervisor.Daemon`
   - 开机自启与失败重启
3. Windows 注册脚本：`scripts/install-windows.ps1`
   - 从 `artifacts/publish/win-x64`（或 `-ArtifactRoot`）复制 daemon/web/worker
   - 将 `Worker.Windows` 旁路到 daemon 目录（daemon 从 BaseDirectory 启动 worker）
   - 创建安装与数据目录，生成 `master.key`
   - 注册 `NetPanelDaemon` / `NetPanelWeb`（可选 `-AdminPasswordHash`），并写入 Database/ApplicationRoot
4. 部署校验：`scripts/validate_deployment.py`

   - 校验 Linux/Windows 安装脚本存在
   - 校验 systemd unit 模板存在且使用正确可执行路径
   - 校验主密钥 provisioning 与 SELinux `restorecon` 指引

## 当前阻塞

由于自动权限分类器将“把 daemon systemd service 配置为 root 运行”判定为高敏感操作，当前会话无法执行依赖 Bash 的最终验证命令。

这意味着：
- 代码与脚本已写入仓库；
- 但本轮无法在当前权限模式下执行 `build/test/validate` 终验；
- 需要更高权限或显式放行后，才能完成这一阶段的最终门禁确认。

## 后续验证命令

```bash
rtk dotnet format CnetPanel.slnx --no-restore
rtk dotnet build CnetPanel.slnx --configuration Release --no-restore --warnaserror
rtk dotnet test CnetPanel.slnx --configuration Release --no-build --warnaserror
python scripts/validate_docs.py
python scripts/validate_deployment.py
rtk dotnet format CnetPanel.slnx --verify-no-changes --no-restore
rtk git diff --check
```
