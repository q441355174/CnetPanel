# PLAN8 面板认证与部署验收

## 目标

将 Web 面板从开发骨架提升为默认仅本机可访问、经认证授权才能操作的管理入口，并提供可执行的部署前验收脚本。

## 范围

1. Web 默认绑定回环地址；非开发环境拒绝未明确配置的公网监听。
2. 使用 ASP.NET Core Identity cookie 会话与角色授权，持久化 Data Protection 密钥到独立目录；cookie 配置 HttpOnly、Secure、SameSite=Strict。
3. 建立管理员初始化流程：仅在尚无用户时允许使用一次性启动配置创建管理员；密码采用 Identity 哈希，不写入日志或审计详情。
4. 实现登录、登出、锁定计数与审计记录；所有管理页面及 SignalR 端点要求已认证用户。
5. Web 调用 daemon 仅使用本机 IPC 客户端抽象，不添加 SQLite/EF Core 依赖或系统调用。
6. 添加部署验收清单和脚本：验证 Web 监听地址、Data Protection 密钥目录、daemon 数据库与主密钥分域、配置文件权限及四个 RID 产物校验清单。

## 不包含

- 真实 gRPC Unix Domain Socket/Named Pipe 传输实现。
- 两步验证、外部身份提供商、远程管理、多租户角色模型。
- 在当前开发机执行 Ubuntu/RHEL/Windows 特权 VM 验收。

## 实施步骤

1. 引入 Identity/EF Core 存储实体，将用户模型映射到现有 Users 表或受控 Identity 表，并生成迁移。
2. 配置 Data Protection 与 cookie，锁定默认 URL 到 127.0.0.1；添加安全头与认证/授权中间件。
3. 提供初始化管理员、登录、登出和访问拒绝页面；记录登录成功、失败和锁定审计事件，绝不保存明文密码。
4. 为管理路由、日志/指标 hub 和高风险操作声明角色策略。
5. 新增部署验收 PowerShell/POSIX 脚本及 CI 静态校验；覆盖配置默认值和拒绝错误监听的测试。
6. 执行 format、warn-as-error build、全部测试、文档与发布检查。

## 门禁

- 未认证请求不能访问管理页面、日志流或变更入口。
- Web 默认不监听 0.0.0.0，cookie 与 Data Protection 密钥跨重启有效。
- Web 项目无 SQLite/EF Core/平台适配项目引用。
- 密钥、凭证和密码不出现在响应、日志、审计或测试输出。
- CI 与本地质量门禁全部通过。
