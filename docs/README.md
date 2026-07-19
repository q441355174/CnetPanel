# .NET 服务/网站管理面板 —— 设计文档

一个运行在 Linux 与 Windows 上的 .NET 应用「控制面板」，用于管理和配置裸跑的 .NET
后台服务与网站（类似 .NET 版的 PM2 + 宝塔面板）。

- **开发语言/运行时**：C# / .NET 10（LTS）
- **管理机制**：自研进程管家（Supervisor Daemon）掌策略层；Linux 通过 transient `.service`，
  Windows 通过独立 worker + Job Object 承载业务进程（见 01、04 的 P0-2 决策）
- **管理对象**：后台服务 + 带域名/HTTPS 的网站
- **界面**：Blazor Web 面板
- **目标平台**：Ubuntu 系、RHEL 系（Rocky/AlmaLinux）、Windows Server 2022+ / Windows 11

## 文档索引

| 文档 | 内容 |
|------|------|
| [01-架构设计.md](01-架构设计.md) | 三层架构、核心洞察、进程管家为什么仍需 systemd |
| [02-前置需求.md](02-前置需求.md) | 开工前要备齐的环境、工具、技术选型 |
| [03-模块设计.md](03-模块设计.md) | Daemon / Web 面板 / 反向代理 三大模块职责 |
| [04-跨平台适配.md](04-跨平台适配.md) | Linux 与 Windows 的进程、权限、日志、IPC 与部署适配层 |
| [05-权限与安全.md](05-权限与安全.md) | 特权最小化、认证、审计、SELinux |
| [06-MVP路线图.md](06-MVP路线图.md) | 分迭代的功能范围与里程碑 |
| [07-数据模型.md](07-数据模型.md) | SQLite Schema + App 完整可配置属性清单 |
| [08-Daemon状态机与重启策略.md](08-Daemon状态机与重启策略.md) | 进程状态机、指数退避、优雅停止、对账、防僵尸 |
| [09-gRPC接口契约.md](09-gRPC接口契约.md) | 面板↔Daemon 的 .proto 契约与通信约定 |
| [10-文件布局与部署.md](10-文件布局与部署.md) | 目标机 FHS 布局、systemd unit、发布与安装 |
| [11-dotnet产物检测与运行时管理.md](11-dotnet产物检测与运行时管理.md) | A. 判定 Linux .NET 产物/发布模式/架构校验；B. 本机 Runtime/SDK 检测与安装 |
| [12-网络-双栈与DDNS.md](12-网络-双栈与DDNS.md) | A. IPv4/IPv6 双栈（含 localhost 致 502 头号坑）；B. DDNS 更新到阿里云等 |
| [13-设计坑点与风险.md](13-设计坑点与风险.md) | ⚠️ 全文档复盘：P0/P1/P2 分级风险 + 处置对照表 |
| [14-开发流程.md](14-开发流程.md) | 分阶段开发顺序、跨平台门禁、测试策略与 MVP 验收矩阵 |
| [PLAN1-工程骨架与质量门禁.md](PLAN1-工程骨架与质量门禁.md) | PLAN1：工程骨架、共享契约、迁移基础设施与 CI 门禁 |
| [PLAN33-Windows-Job-Object启动期约束.md](PLAN33-Windows-Job-Object启动期约束.md) | PLAN33：Windows Job Object 启动期 CPU、内存与停止约束 |
| [PLAN34-Windows-worker优雅停止.md](PLAN34-Windows-worker优雅停止.md) | PLAN34：Windows worker 受限管道优雅停止与 Job 终止 |
| [PLAN35-Windows-worker启动握手.md](PLAN35-Windows-worker启动握手.md) | PLAN35：Windows worker 启动握手与状态写入一致性 |
| [PLAN36-Windows-worker存活对账.md](PLAN36-Windows-worker存活对账.md) | PLAN36：Windows worker 存活验证与陈旧状态对账 |
| [PLAN37-Windows-运行期资源约束.md](PLAN37-Windows-运行期资源约束.md) | PLAN37：Windows Job Object 运行期资源限制更新 |
| [PLAN38-Windows-Event-Log日志.md](PLAN38-Windows-Event-Log日志.md) | PLAN38：Windows worker Event Log 日志采集与限流 |
| [PLAN39-Windows-运行期密钥注入.md](PLAN39-Windows-运行期密钥注入.md) | PLAN39：Windows worker 运行期环境密钥注入 |
| [PLAN40-应用清单配置运行态一致性.md](PLAN40-应用清单配置运行态一致性.md) | PLAN40：应用清单的持久化配置与运行态一致性 |
| [PLAN41-已停止应用详情与恢复.md](PLAN41-已停止应用详情与恢复.md) | PLAN41：已停止应用详情展示与生命周期恢复 |
| [PLAN42-持久化应用状态查询.md](PLAN42-持久化应用状态查询.md) | PLAN42：持久化生命周期状态与平台实况查询合并 |
| [PLAN43-Web应用列表运行信息.md](PLAN43-Web应用列表运行信息.md) | PLAN43：Web 应用列表状态、重启与退出信息 |
| [PLAN44-Windows-S4U低权启动.md](PLAN44-Windows-S4U低权启动.md) | PLAN44：Windows S4U 低权业务进程启动 |
| [PLAN45-Windows-Event-Log回读.md](PLAN45-Windows-Event-Log回读.md) | PLAN45：Windows worker Event Log 安全回读 |
| [PLAN46-Windows-Job-Object指标.md](PLAN46-Windows-Job-Object指标.md) | PLAN46：Windows worker CPU 与内存指标回读 |
| [PLAN47-生命周期错误语义.md](PLAN47-生命周期错误语义.md) | PLAN47：生命周期 gRPC 错误语义与 Web 提示 |
| [PLAN48-单应用生命周期串行化.md](PLAN48-单应用生命周期串行化.md) | PLAN48：单应用启停重启、对账与监督串行化 |
| [PLAN49-MVP收口与平台验收.md](PLAN49-MVP收口与平台验收.md) | PLAN49：持久化运行态与 Linux 观测数据收口 |
| [PLAN50-Web内环与CSRF收口.md](PLAN50-Web内环与CSRF收口.md) | PLAN50：Caddy 前置的 Web 内环与 CSRF 防护 |
| [PLAN51-Daemon服务宿主集成.md](PLAN51-Daemon服务宿主集成.md) | PLAN51：systemd 与 Windows Service 生命周期集成 |
| [PLAN52-本机IPC最小权限.md](PLAN52-本机IPC最小权限.md) | PLAN52：Unix Socket 与 Windows Named Pipe 最小权限 |
| [PLAN53-Windows服务账户与管道DACL.md](PLAN53-Windows服务账户与管道DACL.md) | PLAN53：Windows Web 虚拟服务账户与 Named Pipe DACL |
| [PLAN54-Windows-S4U低权进程启动.md](PLAN54-Windows-S4U低权进程启动.md) | PLAN54：Windows S4U 与 CreateProcessAsUser 低权启动 |
| [PLAN55-Windows应用账户与ACL.md](PLAN55-Windows应用账户与ACL.md) | PLAN55：Windows app 本地账户、登录权利与文件 ACL |
| [PLAN56-Windows应用目录不可写ACL.md](PLAN56-Windows应用目录不可写ACL.md) | PLAN56：Windows app 目录与可执行文件显式不可写 ACL |
| [PLAN57-Windows-secret路径完整性.md](PLAN57-Windows-secret路径完整性.md) | PLAN57：Windows secret ACL 拒绝缺失路径与 ReparsePoint |
| [PLAN58-Daemon-DI与可选DDNS隔离.md](PLAN58-Daemon-DI与可选DDNS隔离.md) | PLAN58：解除可选 DDNS 后端对 daemon gRPC 的 DI 阻断 |
| [PLAN59-端口冲突门禁.md](PLAN59-端口冲突门禁.md) | PLAN59：配置保存、改端口与启动前的 TCP 端口冲突门禁 |
| [PLAN60-目标机MVP验收.md](PLAN60-目标机MVP验收.md) | PLAN60：Ubuntu、RHEL 与 Windows 目标机 MVP 验收手册 |
| [PLAN61-Web管理闭环收口.md](PLAN61-Web管理闭环收口.md) | PLAN61：Web 面板默认模板清理与管理操作反馈收口 |
| [PLAN62-DDNS配置与双栈收口.md](PLAN62-DDNS配置与双栈收口.md) | PLAN62：DDNS 配置边界、双栈记录与面板反馈收口 |
| [PLAN63-审计日志查询收口.md](PLAN63-审计日志查询收口.md) | PLAN63：审计日志稳定分页、筛选、详情与界面收口 |
| [PLAN64-应用编辑器配置收口.md](PLAN64-应用编辑器配置收口.md) | PLAN64：应用编辑器核心配置字段与反馈收口 |
| [PLAN65-平台防火墙端口放行.md](PLAN65-平台防火墙端口放行.md) | PLAN65：Linux 与 Windows 平台 TCP 防火墙显式放行 |
| [PLAN66-防火墙控制面与确认.md](PLAN66-防火墙控制面与确认.md) | PLAN66：防火墙控制面、二次确认与审计 |
| [PLAN67-Daemon状态诊断与概览.md](PLAN67-Daemon状态诊断与概览.md) | PLAN67：Daemon 本机状态诊断与 Web 概览 |
| [PLAN68-应用环境变量管理.md](PLAN68-应用环境变量管理.md) | PLAN68：应用非敏感环境变量编辑与安全边界 |
| [PLAN69-应用配置映射完整性.md](PLAN69-应用配置映射完整性.md) | PLAN69：完整应用配置与 artifact 元数据 gRPC 往返 |
| [PLAN70-Linux-inotify容量诊断.md](PLAN70-Linux-inotify容量诊断.md) | PLAN70：Linux inotify 容量诊断与面板告警 |
| [PLAN71-Ubuntu复验与Caddy防火墙闭环.md](PLAN71-Ubuntu复验与Caddy防火墙闭环.md) | PLAN71：Ubuntu 复验、Caddy 配置与 UFW 闭环 |
| [PLAN72-对账语义与daemon重启保留.md](PLAN72-对账语义与daemon重启保留.md) | PLAN72：对账语义修复与 daemon 重启业务保留 |
| [PLAN73-网站就绪切流与Caddy发布.md](PLAN73-网站就绪切流与Caddy发布.md) | PLAN73：网站就绪切流、503 维护响应与 Caddy 发布 |
| [PLAN74-Windows11本机验收.md](PLAN74-Windows11本机验收.md) | PLAN74：Windows 11 本机 daemon/Web/Worker/S4U 验收 |
| [PLAN75-安装与校验接线.md](PLAN75-安装与校验接线.md) | PLAN75：ApplicationRoot 校验接线与 cookie Secure 策略 |

## 已定架构决策

- **进程拉起用 systemd 瞬态单元（`systemd-run`），daemon 只掌策略层**（见 01、13 的
  P0-2）。这解决了「.NET 无原生 setuid」「daemon 重启杀死业务进程」两个致命问题，
  并连带获得降权运行、资源限制、journald 日志、daemon 自升级能力。
- 全部 P0/P1 风险已回写对应文档，处置对照见 [13-设计坑点与风险.md](13-设计坑点与风险.md)。

## 技术选型速览

- **进程管家**：独立常驻 daemon（.NET Worker Service）掌策略；Linux 使用 transient service，Windows 使用 worker + Job Object
- **面板前端**：Blazor Server
- **面板↔Daemon 通信**：Linux 使用 Unix Domain Socket；Windows 使用 Named Pipe
- **数据存储**：SQLite（EF Core 或 Dapper）
- **反向代理 + HTTPS**：Caddy（自动申请/续期 Let's Encrypt 证书）
- **信号处理**：`PosixSignalRegistration`（.NET 内置，处理 SIGTERM/SIGCHLD）
- **发布方式**：`dotnet publish` self-contained 单文件（目标机免装 runtime）

> 详细取舍理由见各分册文档。
