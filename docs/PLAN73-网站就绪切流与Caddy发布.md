# PLAN73 网站就绪切流与 Caddy 发布

## 目标

补齐网站反代闭环：应用未就绪时 Caddy 返回 503 维护响应；就绪后切到 `reverse_proxy`。支持 `EnableHttps=false` 的本地 HTTP 验收，避免强制公网证书。

## 十项任务

1. Caddy 站点地址尊重 `EnableHttps`。
2. 未就绪且 Maintenance 模式生成 503。
3. 就绪时生成 `reverse_proxy`。
4. website 启动后发布代理配置。
5. website 停止/重启后发布代理配置。
6. 补充 Caddy 503 / HTTP 站点测试。
7. 补充 lifecycle 触发代理发布测试。
8. 发布 `linux-x64` 产物。
9. Ubuntu 验收 503 → 200 切流。
10. 更新 PLAN60/73 并清理验收环境。

## 验收标准

- 未就绪 website：Caddy 返回 503。
- 就绪 website：Caddy reverse_proxy 返回上游 200。
- `EnableHttps=false` 时使用 `http://domain`，不触发自动 HTTPS。
- format、Release warn-as-error build、全量测试、文档/部署静态校验通过。

## 状态

- 代码实施：已完成
- 本地质量门禁：已通过（format、Release warn-as-error build、全量测试 131、文档/部署静态校验）
- Ubuntu 验收：已通过（2026-07-19）
  - 未就绪：`http://site.acceptance.local` 返回 503 `Service unavailable`
  - 就绪切流：`reverse_proxy 127.0.0.1:39280` 返回 200 `upstream-ok`
  - `EnableHttps=false` 使用 `http://` 站点地址，避免自动 HTTPS