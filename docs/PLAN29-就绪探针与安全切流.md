# PLAN29 就绪探针与安全切流

## 目标

让应用启动后的 `Running` 状态仅由就绪探针确认，并在状态变化时原子发布 Caddy 路由，避免进程存在但服务尚未可用时产生 502。

## 实施

1. 新增由 daemon 周期执行的就绪监控服务；只监控平台报告为 active 的已启用应用，并读取应用配置的 upstream、健康检查地址、检查间隔与连续失败阈值。
2. 启动后的应用保持 `Starting`，首次 HTTP 健康检查成功或同地址族 TCP 连通后才标记为 `Running` 并记录 `LastReadyAtUtc`。
3. 已就绪应用连续失败达到配置阈值时标记为 `Failed`；探针异常本身不向外泄露 URL、响应体或 secret。
4. 运行状态实际变化后为 Website 调用既有串行、验证、原子替换和回滚的 Caddy 发布服务；未就绪时按当前 `UnavailableRouteMode` 输出 503 或禁用路由。
5. 与启动对账服务共用安全的后台循环：单个探针或 Caddy 发布失败仅记录，不中止后续应用；停止 token 立即取消循环。
6. 用 fake readiness probe、SQLite 与 recording Caddy runner 测试：启动不立即切流、首次成功切流、阈值失败撤流、非 Website 不发布、没有状态变化不重复发布。

## 门禁

- `Running` 不再等同于平台进程 active，而只由 readiness 成功进入。
- 未就绪 Website 永不生成真实 `reverse_proxy`。
- 连续失败达到阈值后路由移除或返回 503；未达到阈值不抖动。
- 健康检查使用配置的显式 loopback upstream 或受验证的 HTTP 健康地址，日志不包含响应体和敏感 URL 参数。
- 质量门禁及 SSH Linux 验证通过。
