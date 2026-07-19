# PLAN1：工程骨架与质量门禁

- **对应流程**：[14-开发流程.md](14-开发流程.md) 阶段一。
- **目标**：建立跨 Linux/Windows 的可编译、可测试、可发布工程骨架；不实现任何特权进程管理或外部系统变更。
- **完成定义**：四种 RID 的 self-contained 发布、gRPC 契约生成、迁移基础设施、fake 平台后端与跨平台 CI 全部通过。

## 范围

### 包含

1. 创建 solution 与项目边界：
   - `Shared`：领域抽象、生成的 gRPC 契约、跨平台值对象。
   - `Supervisor.Daemon`：应用编排与 daemon 宿主，不包含真实平台调用。
   - `Web`：Blazor Server 宿主与 gRPC 客户端，不连接 SQLite。
   - `Platform.Linux`、`Platform.Windows`：只提供未实现的 adapter 外壳和依赖注入注册。
   - `Worker.Windows`：Windows worker 宿主外壳，不启动 Job Object。
   - `Tests.Unit`、`Tests.Integration.Linux`、`Tests.Integration.Windows`：测试分层。
2. 从 [09-gRPC接口契约.md](09-gRPC接口契约.md) 固化 `netpanel.proto`，配置 C# 代码生成。
3. 定义 [04-跨平台适配.md](04-跨平台适配.md) 要求的抽象：`IPlatformAdapter`、`ManagedProcess`、`AppLaunchSpec`、`ResourceLimits`、`LogCursor`、`FirewallRule`、`AppIdentitySpec` 与 `PlatformKind`。
4. 配置 SQLite、EF Core、首个空 migration、WAL 初始化、UTC 时间约定和迁移前备份接口。
5. 创建 fake adapter，供 daemon 单元测试使用，确保业务层不依赖 systemd、Windows API、`/proc`、Event Log 或 shell。
6. 建立统一工程质量规则、发布脚本和 CI 矩阵。

### 不包含

- Apps/Users/Secrets/DDNS 的实际表、业务验证器和认证。
- systemd transient `.service`、journald、cgroup、SELinux。
- Windows Service、Named Pipe、Job Object、Event Log、ACL。
- Caddy、Runtime 安装、DDNS、上传包与防火墙修改。
- Web 管理页面与真实 gRPC 服务端实现。

## 实施顺序

### P1.1 初始化 solution 与依赖边界

1. 创建 `.sln` 和上述项目。
2. 启用 `Nullable`、隐式 using、分析器、TreatWarningsAsErrors、确定的 SDK/包版本。
3. 规定依赖方向：

```text
Shared
  ↑          ↑
Daemon     Web
  ↑
Platform.Linux / Platform.Windows / Worker.Windows
  ↑
Tests
```

`Shared` 不得引用平台项目；`Web` 不得引用平台项目、EF Core DbContext 或 SQLite 驱动。

**验收**：空 solution 在 Windows 与 Linux `dotnet build -warnaserror` 通过。

### P1.2 固化共享契约与平台抽象

1. 将文档中的 proto 落盘到 `Shared/Protos/netpanel.proto`。
2. 配置 server/client 代码生成并在 daemon、Web 引用生成类型。
3. 在 `Shared` 定义平台无关的请求与结果模型；`ManagedProcess` 只携带稳定 app ID、平台资源标识、PID、状态、时间、指标，不暴露 Job handle 或 systemd 细节。
4. 为 adapter 定义异步 API 与取消令牌；禁止同步阻塞的外部进程调用接口。
5. 添加 fake adapter，模拟启动、停止、查询、日志与指标。

**验收**：生成的 proto 类型可被 daemon 与 Web 引用；fake adapter 测试能完成一次“启动→查询→停止”状态转换。

### P1.3 数据与迁移基础设施

1. 在 daemon 创建独占 `NetPanelDbContext`，但仅保留迁移历史/健康检查所需最小实体。
2. 实现启动时 migration 协调器：迁移前备份数据库，迁移后设置 WAL，失败时保留原库和结构化错误。
3. 提供临时 SQLite 文件夹具，测试进程间不共享数据库文件。
4. 所有持久化时间统一 `DateTimeOffset` UTC；禁止使用本地时间作为存储值。

**验收**：全新数据库可初始化；重复初始化幂等；人为失败 migration 不覆盖原数据库；WAL 被验证已启用。

### P1.4 宿主与本机 IPC 外壳

1. daemon 配置 Generic Host、结构化日志、健康端点和可取消关闭流程。
2. Web 配置 Blazor Server、认证占位中间件和 daemon gRPC 客户端工厂。
3. Linux 仅配置 Unix Domain Socket 地址抽象；Windows 仅配置 Named Pipe 地址抽象。此阶段不得监听 TCP 作为回退。
4. 平台项目仅注册不执行真实调用的 adapter，启动日志明确显示当前平台与 adapter 类型。

**验收**：daemon 和 Web 可独立启动；Web 能通过 fake/in-memory 通道调用一个无副作用 gRPC health/list stub；无 TCP listener 被创建。

### P1.5 测试与质量门禁

1. 单元测试：平台抽象契约、fake adapter、依赖边界、proto 生成、迁移协调器。
2. 集成测试外壳：Linux runner 检查 systemd 可用性后跳过真实进程测试；Windows runner 检查 Windows Service/Job Object 权限后跳过真实进程测试。跳过必须显式报告原因。
3. 配置格式化、静态分析、依赖漏洞扫描、secret 扫描、许可证检查和 Markdown 链接校验。
4. CI 分为快速 PR 检查与受保护分支平台矩阵：
   - 快速：restore、format、build、unit test、proto/migration/doc 检查。
   - Linux：Ubuntu + RHEL 构建与集成测试外壳。
   - Windows：Windows Server 或 Windows 11 构建与集成测试外壳。
5. 发布任务生成 `linux-x64`、`linux-arm64`、`win-x64`、`win-arm64` self-contained 工件，并保存 SHA-256 校验值。

**验收**：任一质量步骤失败阻断合并；四个 RID 均能发布；平台测试跳过不会被误报为通过。

## 工作包与依赖

| 工作包 | 前置 | 主要产物 | 完成判据 |
|---|---|---|---|
| W1 solution 与项目边界 | 无 | solution、项目、分析器配置 | 跨平台严格构建通过 |
| W2 proto 与 Shared | W1 | proto、生成类型、值对象 | daemon/Web 编译使用同一契约 |
| W3 adapter 与 fake | W2 | adapter 接口、fake 实现 | 生命周期单元测试通过 |
| W4 数据基础设施 | W1 | DbContext、迁移协调器、夹具 | 迁移/备份/WAL 测试通过 |
| W5 daemon/Web 宿主 | W2、W3、W4 | 两个宿主、DI、IPC 配置外壳 | 无 TCP 的无副作用联调通过 |
| W6 CI 与发布 | W1–W5 | workflow、发布脚本、质量规则 | 四 RID 工件和矩阵检查通过 |

W2 与 W4 可以并行；W3 依赖 W2；W5 依赖 W2–W4；W6 可从 W1 开始逐步接入，最终依赖全部工作包。

## 风险与处理

| 风险 | 处理 |
|---|---|
| proto 中的平台语义泄漏 | 在 Shared 测试中禁止 `systemd`、`JobObject`、`/proc`、`EventLog` 类型或命名空间引用。 |
| Windows Named Pipe 的 gRPC 承载方案不成熟 | PLAN1 只定义 transport abstraction 与测试替身；在 PLAN4 前用最小可行 PoC 验证具体库。 |
| RHEL CI 缺少 systemd | PLAN1 允许集成测试显式跳过；PLAN3 必须引入真实 systemd VM。 |
| 发布 RID 误被当成可运行性证明 | CI 仅证明可发布；PLAN3/PLAN4 的目标 OS 集成门禁才证明实际可运行。 |
| SQLite 被 Web 意外引用 | 通过项目引用规则和架构测试阻止 Web 引用 DbContext/SQLite 包。 |

## PLAN1 完成门禁

- [ ] solution 包含全部计划项目，依赖方向符合本文。
- [ ] `netpanel.proto` 生成 C#，无手工复制 DTO。
- [ ] `IPlatformAdapter` 与 fake adapter 通过契约测试。
- [ ] daemon 是唯一拥有 DbContext 的项目；Web 不引用 SQLite 或 EF Core 数据访问包。
- [ ] 空 migration、数据库备份和 WAL 初始化通过自动化测试。
- [ ] daemon/Web 不以 TCP 作为本机 IPC 回退。
- [ ] Ubuntu、RHEL、Windows 的 CI 作业均存在并实际执行；四个 RID 的发布工件均生成。
- [ ] format、分析器、单元测试、依赖/secret/许可证检查与 Markdown 链接检查全部通过。

达到全部门禁后，才进入 PLAN2“领域模型、输入校验与安全存储”。
