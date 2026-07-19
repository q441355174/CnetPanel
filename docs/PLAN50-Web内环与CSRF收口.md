# PLAN50 Web 内环与 CSRF 收口

## 目标

对齐文档中“Caddy 对外提供 TLS，Web 仅回环监听”的部署模型，并让登录、登出表单具备可验证的 antiforgery 令牌。

## 实施范围

1. Web 默认监听 `http://127.0.0.1:8443`，仍拒绝所有非回环地址。
2. 移除 Web 对 `UseHttpsRedirection` 的强制依赖，避免内部 HTTP 被错误重定向或在未配置证书时启动失败；外部 HTTPS 由 Caddy 负责。
3. 登录 GET 生成并存储 antiforgery token，表单提交隐藏 token。
4. 登录和登出 POST 通过 `IAntiforgery.ValidateRequestAsync` 显式校验，并将无效请求映射为 400。
5. 增加默认回环地址和非回环地址拒绝测试。

## 不在本次范围

- Caddy 自动安装、证书申请和真实反代 VM 验收。
- Windows S4U/`CreateProcessAsUser` 低权启动（PLAN44）。
- SignalR/Caddy 的真实代理头和跨域部署验收。

## 验收标准

- 默认 Web 地址为回环 HTTP。
- 配置公网或局域网监听地址时启动配置校验失败。
- 登录/登出请求没有有效 antiforgery token 时被拒绝。
- `dotnet format`、Release `warnaserror` build 和全量测试通过。

## 状态

- 代码修复：已完成
- 本地质量门禁：已完成（format、Release warn-as-error build、84 项测试）
- 静态部署约束：已用 PowerShell 复核；当前会话无法启动 Python 校验器，待 CI 执行原脚本
- Caddy/目标机验收：未完成
