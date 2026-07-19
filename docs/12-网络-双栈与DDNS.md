# 12 网络：IPv4/IPv6 双栈 与 DDNS 动态域名解析

本篇合并两件网络相关的事：**A. IPv4/IPv6 双栈支持**（含最隐蔽的 localhost 反代 502
坑），**B. DDNS 动态域名解析**（定时把本机公网 IP 更新到阿里云等 DNS）。二者都围绕
「本机 IP 与地址族」，且 DDNS 直接依赖 A 部分的 IPv6/地址选择结论。

---

# A. IPv4 / IPv6 双栈支持

结论：**支持**。Caddy 与 Kestrel 均原生支持双栈。但双栈引入若干必须显式处理的坑，
其中「`localhost` 解析歧义导致反代 502」是全设计最隐蔽、最该重视的一处。

涉及的层面（自外向内）：面板监听 → Caddy 对外监听 → 反代到业务 app 的上游连接 →
业务 app 自身绑定 → 健康探针 → 端口校验 → 防火墙 → 审计 IP 记录。

---

## ⚠️ 头号坑：反代上游用 `localhost` 的双栈歧义（会 502/间歇性）

**现象**：Caddy 配 `reverse_proxy localhost:5000`，业务 .NET app 只监听了
IPv4（`0.0.0.0:5000`，即 `ASPNETCORE_URLS=http://+:5000` 在某些配置下）。而
`localhost` 在双栈机上可能**优先解析到 `::1`（IPv6）**——Caddy 连 `[::1]:5000`
被拒，表现为 502 或连接失败；有时因解析顺序/重试偶尔走到 IPv4 又能通，于是变成
「**时好时坏**」的幽灵故障，极难排查。

**根因**：`localhost` 同时有 `127.0.0.1` 和 `::1` 两条记录，客户端选哪条不确定；
而上游进程未必两个地址族都在监听。

**对策（本项目强制约定）**：
- 生成 Caddyfile 时**不写 `localhost`，写明确的回环地址**，且与业务 app 实际绑定的
  地址族一致。默认用 IPv4：`reverse_proxy 127.0.0.1:{ListenPort}`。
- 或让业务 app **双栈都监听**（`ASPNETCORE_URLS=http://127.0.0.1:{port};http://[::1]:{port}`），
  上游再写 `localhost` 才安全。
- [07-数据模型.md](07-数据模型.md) 的 `UpstreamTarget` 默认值从 `localhost:{port}`
  改为 **`127.0.0.1:{port}`**，并允许用户按需改为 `[::1]` 或双栈。
- 健康探针（[08](08-Daemon状态机与重启策略.md) 就绪检查）用**同一个明确地址**，
  避免探针走 IPv4 通过、Caddy 走 IPv6 失败的不一致。

---

## 1. 面板自身监听（Kestrel）

- 默认只绑回环（P0-5），双栈下要注意 `127.0.0.1` 与 `::1` 是两个地址。
- 若面板经 Caddy 反代（推荐），面板绑 `127.0.0.1:xxxx` 即可，同样避免 `localhost`。
- 直接对外时（不推荐）可 `http://0.0.0.0:port` + `http://[::]:port` 双栈。

## 2. Caddy 对外监听与网站域名

- Caddy 默认同时监听 IPv4 与 IPv6，对外基本零配置。
- 网站要 IPv6 可达，需 DNS 同时有 **A（IPv4）与 AAAA（IPv6）记录**；这属于用户 DNS
  配置，面板可在「域名」界面**提示检测** A/AAAA 是否齐备。
- Let's Encrypt HTTP-01 校验：若配了 AAAA，CA 可能从 IPv6 来访，需确保 IPv6 入站
  可达，否则签发失败——面板报错要能指向这一点。

## 3. 业务 app 绑定地址（ASPNETCORE_URLS）

- app 监听哪些地址族由其 `ASPNETCORE_URLS`/`Kestrel` 配置决定，面板通过环境变量
  ([07](07-数据模型.md) 的 `EnvironmentVars`) 可统一注入。
- **约定**：业务 app 只需监听回环（由 Caddy 反代对外），面板默认注入
  `ASPNETCORE_URLS=http://127.0.0.1:{ListenPort}`，与上游地址族对齐（见头号坑对策）。
- 若 app 需直接对外或双栈，用户可覆盖此变量。

## 4. 端口唯一性/占用校验的地址族维度（补充 P1-4）

- [07](07-数据模型.md)/[13](13-设计坑点与风险.md) 的端口校验需考虑地址族：
  `127.0.0.1:5000` 与 `[::1]:5000` 是不同 socket，但 `0.0.0.0`/`[::]` 通配会与
  具体地址冲突。
- 扫占用时同时查 `/proc/net/tcp`（IPv4）与 `/proc/net/tcp6`（IPv6）。

## 5. 防火墙（补充 [04](04-跨平台适配.md)）

- **ufw**：规则默认同时作用 v4/v6（受 `/etc/default/ufw` 的 `IPV6=yes` 控制）。
- **firewalld**：多数规则对两族生效，但 rich rule 指定 `family="ipv4"`/`"ipv6"` 时
  要分别加。
- **Windows Defender Firewall**：规则需明确 TCP、端口、配置文件及地址族；仅在用户确认对外暴露时创建。
- 适配层开端口时确保 v4/v6 都放行（或按需），别只开了一族导致 IPv6 访问不通。

## 6. 审计 / 登录来源 IP（补充 [07](07-数据模型.md)）

- `AuditLogs.SourceIp` 与 `LoginAttempts.SourceIp` 必须能存 **IPv6**（最长 45 字符，
  含 IPv4-mapped 形式 `::ffff:192.0.2.1`）。列宽/类型要留够。
- **规范化**：经反代后拿到的客户端 IP 可能是 IPv4-mapped-IPv6（`::ffff:a.b.c.d`）。
  防爆破（P1 登录限速）按 IP 聚合时要先规范化，否则同一 IPv4 客户端的 v4 与
  mapped 形式会被当成两个来源，绕过限速。
- 反代后取真实 IP 依赖 `X-Forwarded-For`/`X-Real-IP`，需在面板信任 Caddy 并解析
  （否则记录到的全是回环地址）。

## 7. 不受影响的部分

- 面板 ↔ daemon 走**本机 IPC**（[09](09-gRPC接口契约.md)：Linux 为 Unix Domain Socket，Windows 为 Named Pipe），
  与 IPv4/IPv6 无关，天然规避地址族问题——这也是不使用 TCP 的原因。

---

## A 部分落地清单

- [x] Caddyfile 上游默认 `127.0.0.1:{port}`，不用 `localhost`（头号坑）
- [ ] 业务 app 默认注入 `ASPNETCORE_URLS=http://127.0.0.1:{port}`，地址族与上游对齐
- [x] 就绪探针用与上游一致的明确地址
- [x] 端口校验同查 `/proc/net/tcp` 与 `tcp6`，处理通配符冲突
- [x] 防火墙适配层 v4/v6 都放行
- [x] `SourceIp` 字段容纳 45 字符；限速前规范化 IPv4-mapped
- [ ] 域名界面提示检测 A/AAAA 记录齐备性

---

# B. DDNS 动态域名解析

需求：本机公网 IP 会变（家宽拨号、云主机弹性 IP、IPv6 前缀轮换）时，由 daemon
**定时检测当前 IP 并更新到阿里云 DNS / DNSPod / Cloudflare 等**的 A/AAAA 记录，
让域名始终指向本机。这是「管理带域名网站」的配套：IP 一变网站即失联，证书也会
续签失败。DDNS 是 **daemon 的定时任务**，面板负责配置与状态展示。

## B1. 真正的难点：拿到「正确的」IP（比调 API 难）

调服务商 API 改记录是简单一步，难在先拿到**该写进 DNS 的那个 IP**：

- **IPv4 不能直接读网卡**：家宽本机网卡多是私有地址（`192.168.x.x`），公网 IP 在
  路由器上。必须通过**外部回显服务探测公网 IPv4**，且多端点取多数值防劫持/单点故障。
  云主机网卡直接是公网 IP 则可直接读。
- **⚠️ CGNAT 下 IPv4 DDNS 可能无意义**：ISP 用运营商级 NAT（多户共享一个公网 v4）时，
  探测到的 IP 不独占、无法公网入站，写进 DNS 也访问不了。此时只有 **IPv6 可行**。
  面板应检测并提示「建议仅启用 IPv6（AAAA）解析」——家宽用户最常撞的墙。
- **IPv6 选址有讲究**：一块网卡常有多个 v6——link-local（`fe80::/10`，绝不能写）、
  RFC 4941 临时/隐私地址（会轮换，写了很快失效）、稳定全局单播（**这才是要选的**）。
  过滤掉前两类与 ULA，选稳定 global unicast，可结合外部 v6 回显交叉确认。

## B2. DNS 服务商抽象层

参照平台适配层做 `IDnsProvider`（`ListRecords`/`UpsertRecord`），多服务商可插拔。
**阿里云 DNS**：官方 SDK（AccessKey），`DescribeDomainRecords` 查 →
`UpdateDomainRecord`/`AddDomainRecord` 改，按 `DomainName`+`RR`+`Type`(A/AAAA) 定位。
凭证按 [05](05-权限与安全.md) P0-3 加密存储，并建议用**阿里云 RAM 子账号只授权 DNS**
（凭证权限极大，能改整个域名解析）。

## B3. 更新策略（避免刷爆 API / 限流）

- **只在 IP 变化时更新**：缓存上次成功写入的 IP（SQLite），比对相同则跳过 API。
- **TTL 设短**（如 600s）让变更快生效；失败重试要退避防限流。
- **v4/v6 独立处理**：A 与 AAAA 分别检测、分别更新，一族失败不影响另一族。
- daemon 内置定时器（可配间隔，如 1–5 分钟），重启后从 SQLite 恢复「上次 IP」继续比对。

## B4. 与证书的协同（重要增益）

- DDNS 保证 A/AAAA 指向本机 → Let's Encrypt **HTTP-01** 才能从公网访问到本机。
- **更强协同——DNS-01 挑战**：既已持有 DNS 凭证，可让 Caddy 用 DNS-01 签证书，能签
  **内网域名、无公网入站、泛域名（`*.example.com`）**，不依赖 80/443 入站可达。
  → 复用同一套凭证，对 CGNAT（无 v4 入站）场景尤其有价值。

## B5. 数据模型 / gRPC 契约

正式模型已定义于 [07](07-数据模型.md)：`DnsProviders` 保存加密凭证和版本号，
`DdnsRecords` 保存 A/AAAA 配置、最后成功 IP、状态和版本号。凭证永不返回给面板。

正式 gRPC 契约已定义于 [09](09-gRPC接口契约.md)：`ListDdns`、`UpsertDnsProvider`、
`DeleteDnsProvider`、`UpsertDdns`、`DeleteDdns`、`TriggerDdnsSync` 与 `GetDetectedIp`。更新/删除携带
`expected_version` 以避免管理员并发覆盖；DNS 凭证只允许在 provider 写入请求中出现，不会被读回。

## B6. 坑与注意
- 私有 IP 误写（IPv4 必探测公网）、CGNAT（引导用 v6/DNS-01）、IPv6 临时地址勿写、
  回显服务多端点取多数、凭证用 RAM 子账号最小授权、变更缓存+退避防限流。
- 探测公网 IP、调 DNS API 都是 daemon 出站请求（用户明确启用的功能，允许）。

## B 部分落地清单
- [ ] IPv4 走公网回显探测（多端点取多数），不读私有网卡地址
- [ ] 检测 CGNAT 并提示改用 IPv6 / DNS-01
- [ ] IPv6 选稳定全局单播，排除 link-local/临时/ULA
- [ ] `IDnsProvider` 抽象 + 阿里云实现；凭证加密（P0-3）+ RAM 子账号
- [ ] 仅 IP 变化时更新，缓存上次 IP；失败退避
- [ ] 可选：Caddy DNS-01 复用同凭证，支持内网/泛域名证书
- [ ] 面板展示当前探测 IP、各记录最后同步状态、手动同步按钮
