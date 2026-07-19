# PLAN10 本地管理员认证

## 目标

为仅回环监听的 Web 面板建立最小安全登录闭环，不让未认证请求访问管理 UI。

## 范围

- 使用 ASP.NET Core cookie 认证，cookie 固定为 HttpOnly、Secure、SameSite=Strict。
- 管理员凭据通过 `Web:Admin:Username` 与 `Web:Admin:PasswordHash` 配置；仅接受经过 Identity PasswordHasher 生成的密码哈希，不接受或持久化明文密码。
- 所有 Razor 管理路由默认要求认证；仅 `/login` 与登录提交端点匿名可访问。
- 登录成功创建 Administrator 角色 claim；失败不回显原因和配置内容。
- 登录与退出端点启用防伪令牌验证。

## 非范围

- SQLite 用户目录、账号初始化、登录失败持久化、角色管理与两步验证。
- Web 到 daemon 的真实 gRPC IPC 传输。

## 门禁

- 缺少或无效管理员配置时应用拒绝启动。
- 未认证用户被重定向到登录页；认证 cookie 不含密码或哈希。
- Web 不新增 SQLite、EF Core 或平台适配引用。
