# PLAN71 Ubuntu 复验与 Caddy/防火墙闭环

## 目标

在 Ubuntu 24.04 SSH 目标机上发布并验收含 PLAN70 的新版 daemon，补齐 inotify 诊断复验、Caddy 配置闭环与 UFW 防火墙放行，更新 PLAN60 状态。

## 十项任务

1. 发布含 inotify 诊断的 `linux-x64` 自包含产物。
2. 上传并校验 SHA-256。
3. 安装到隔离前缀并启动 systemd 服务。
4. 验证 daemon 状态中的 inotify 健康等级与配额。
5. 提升 `fs.inotify.max_user_instances` 后确认健康等级恢复。
6. 安装 Caddy，验证 `validate`、原子发布、reload 与失败回滚。
7. 激活隔离 UFW 规则，验证 IPv4/IPv6 TCP 放行。
8. 验证 daemon 重启不杀死独立 transient 业务服务。
9. 清理临时服务、规则、目录和测试用户。
10. 更新 PLAN60/PLAN71 状态与遗留项。

## 不在本次范围

- RHEL SELinux 与 Windows VM 验收。
- 公网 Let's Encrypt 证书申请（无公开域名时用本地 Caddyfile 验证配置路径）。
- 生产环境 sysctl 永久固化；本轮仅做会话级或明确可回滚的调整。

## 验收标准

- 新版 daemon 能报告 inotify 实例数与上限；修复后不再 Critical。
- Caddy 能 validate 合法配置、拒绝非法配置并在失败时回滚。
- UFW 规则可创建、可观察，且仅覆盖验收端口。
- 验收结束后目标机无残留 unit、目录与测试用户。

## 状态

- 代码/验收实施：已完成（2026-07-19）
- 本地质量门禁：已通过（format、Release warn-as-error build、全量测试 128、文档/部署静态校验）
- Ubuntu 复验：部分通过（PLAN72 已补齐 daemon 重启保留）
  - 通过：`linux-x64` 产物 SHA-256、systemd daemon 启动、Unix Socket 权限、主密钥权限、inotify 配额修复后 Ready、Caddy validate/reload/非法配置拒绝与回滚、UFW IPv4/IPv6 TCP 规则创建与删除
  - PLAN72 追加通过：enabled 业务 service 在 daemon 重启后 PID 保留；disabled 业务 service 被对账停止
  - PLAN73 追加通过：网站未就绪 503、就绪后 reverse_proxy 200 切流
  - 遗留：公网 HTTPS 证书申请未验；UFW 现保持启用且仅放行 OpenSSH