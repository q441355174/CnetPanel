# PLAN65 平台防火墙端口放行

## 目标

实现经上层显式调用的 TCP 入站端口放行能力；不在安装、应用创建或面板启动时自动开放任何端口。

## 十项任务

1. 验证端口与 IPv4/IPv6 地址族规则。
2. Linux 优先使用参数化 `firewall-cmd` permanent 规则并 reload。
3. firewalld 不可用时使用参数化 `ufw`。
4. 无支持 Linux 后端时返回明确错误。
5. Windows 实现受限 `netsh advfirewall` 调用。
6. Windows 平台适配器接入可替换防火墙管理器。
7. Linux 覆盖 IPv4、IPv6、双栈和后端选择测试。
8. Windows 覆盖委派与输入校验测试。
9. 文档明确仅 TCP、仅显式调用、需管理员权限。
10. 执行本地质量门禁。

## 安全约束

- 仅允许端口 1–65535 的 TCP 入站规则。
- 规则至少启用 IPv4 或 IPv6；无 shell 拼接。
- 不自动开放 Web、daemon、应用或 Caddy 端口。
- 真实 OS 防火墙状态仍必须在目标机按 [PLAN60](PLAN60-目标机MVP验收.md) 验收。

## 状态

- 代码实施：已完成
- 本地质量门禁：已通过（format、Release warn-as-error build、全量测试 113、文档/部署静态校验）
- 目标机验收：待按 PLAN60 执行
