# 09 gRPC 接口契约（面板 ↔ Daemon）

面板不直接操作系统或 SQLite；所有读写和特权操作均通过 daemon。服务监听本机 IPC：Linux 为 Unix Domain Socket（如 `/run/netpanel/daemon.sock`），Windows 为受 ACL
保护的 Named Pipe；均非 TCP。`.proto` 是 [07](07-数据模型.md) 的公开契约：
可写配置、只读状态与敏感字段必须分离。

## proto 草案

```proto
syntax = "proto3";
package netpanel;

service Supervisor {
  // App 管理。expected_version 用于乐观锁；0 仅用于创建。
  rpc ListApps(Empty) returns (AppList);
  rpc GetApp(AppId) returns (App);
  rpc UpsertApp(UpsertAppRequest) returns (App);
  rpc DeleteApp(DeleteAppRequest) returns (Empty);
  rpc ReplaceAppSecrets(ReplaceAppSecretsRequest) returns (App);

  // 每 app 的生命周期操作由 daemon 串行化。
  rpc StartApp(AppId) returns (OpResult);
  rpc StopApp(StopRequest) returns (OpResult);
  rpc RestartApp(AppId) returns (OpResult);

  // 状态、日志与指标。
  rpc GetStatus(AppId) returns (AppStatus);
  rpc StreamLogs(LogRequest) returns (stream LogLine);
  rpc StreamMetrics(AppId) returns (stream MetricSample);

  // Caddy 配置。仅 Running 的网站路由到真实 upstream；其他状态按 unavailable_route_mode 返回 503 或移除路由。
  rpc ApplyProxyConfig(AppId) returns (OpResult);

  // 发布产物预检。
  rpc InspectArtifact(InspectRequest) returns (ArtifactInfo);

  // Runtime/SDK 管理。
  rpc ListDotnetInstalls(Empty) returns (DotnetInventory);
  rpc InstallDotnet(InstallDotnetRequest) returns (stream LogLine);
  rpc UninstallDotnet(UninstallDotnetRequest) returns (OpResult);

  // DDNS 管理。
  rpc ListDdns(Empty) returns (DdnsList);
  rpc UpsertDnsProvider(UpsertDnsProviderRequest) returns (DnsProvider);
  rpc DeleteDnsProvider(DeleteDnsProviderRequest) returns (Empty);
  rpc UpsertDdns(UpsertDdnsRequest) returns (DdnsRecord);
  rpc DeleteDdns(DeleteDdnsRequest) returns (Empty);
  rpc TriggerDdnsSync(DdnsId) returns (OpResult);
  rpc GetDetectedIp(Empty) returns (DetectedIp);
}

message Empty {}
message AppId { string id = 1; }
message DdnsId { string id = 1; }

message App {
  string id = 1;
  int64 version = 2;
  string name = 3;
  AppType type = 4;
  bool enabled = 5;
  string exec_path = 6;
  repeated string args = 7;
  string working_directory = 8;
  map<string, string> environment_vars = 9; // 仅非敏感值
  repeated SecretReference secret_refs = 10; // 不包含密文
  string aspnetcore_environment = 11;
  int32 listen_port = 12;
  string run_as_user = 13;
  string dotnet_root = 14;
  RestartPolicy restart_policy = 15;
  int32 max_restarts = 16;
  int32 restart_backoff_base_ms = 17;
  int32 restart_backoff_max_ms = 18;
  int32 graceful_stop_timeout_sec = 19;
  string health_check_url = 20;
  int32 health_check_interval_sec = 21;
  int32 readiness_failure_threshold = 22;
  optional int32 cpu_limit_percent = 23;
  optional int32 mem_limit_mb = 24;
  repeated string domains = 25;
  bool enable_https = 26;
  string upstream_target = 27;
  UnavailableRouteMode unavailable_route_mode = 28;
  ArtifactMetadata artifact = 29; // 只读
}

message SecretReference { string id = 1; string name = 2; string file_name = 3; }
message SecretInput { string id = 1; string name = 2; string value = 3; } // 只允许写入请求，绝不回传
message UpsertAppRequest { App app = 1; int64 expected_version = 2; }
message DeleteAppRequest { string id = 1; int64 expected_version = 2; }
message ReplaceAppSecretsRequest {
  string app_id = 1;
  int64 expected_version = 2;
  repeated SecretInput secrets = 3; // 完整替换集合；daemon 加密后保存
}
enum AppType { APP_TYPE_SERVICE = 0; APP_TYPE_WEBSITE = 1; }
enum RestartPolicy { RESTART_POLICY_ALWAYS = 0; RESTART_POLICY_ON_FAILURE = 1; RESTART_POLICY_NEVER = 2; }
enum UnavailableRouteMode { UNAVAILABLE_ROUTE_MAINTENANCE = 0; UNAVAILABLE_ROUTE_DISABLED = 1; }

message AppStatus {
  string id = 1;
  string unit_name = 2;            // netpanel-app-<id>.service
  State state = 3;
  int32 main_pid = 4;
  int32 restart_count = 5;
  int32 last_exit_code = 6;
  int64 last_started_at_unix_ms = 7;
  int64 last_ready_at_unix_ms = 8;
  double cpu_percent = 9;
  int64 mem_bytes = 10;
}
enum State { STATE_STOPPED = 0; STATE_STARTING = 1; STATE_RUNNING = 2; STATE_CRASHED = 3; STATE_BACKOFF = 4; STATE_STOPPING = 5; STATE_FAILED = 6; }

message StopRequest { string id = 1; bool force = 2; } // force=true 时 daemon 调用 systemd 强制终止
message OpResult { bool success = 1; string message = 2; }
message LogRequest { string id = 1; bool follow = 2; int32 tail_lines = 3; }
message LogLine { int64 ts_unix_ms = 1; Stream stream = 2; string text = 3; }
enum Stream { STREAM_STDOUT = 0; STREAM_STDERR = 1; }
message MetricSample { int64 ts_unix_ms = 1; double cpu_percent = 2; int64 mem_bytes = 3; }
message AppList { repeated App apps = 1; }

message InspectRequest { string path = 1; }
message ArtifactInfo {
  bool is_dotnet = 1;
  bool is_linux = 2;
  PublishMode mode = 3;
  string rid = 4;
  string tfm = 5;
  string arch = 6;
  bool arch_matches_host = 7;
  bool libc_matches_host = 8;
  bool runtime_satisfied = 9;
  bool executable_bit = 10;
  string suggested_exec = 11;
  repeated string suggested_args = 12;
  repeated string problems = 13;
}
message ArtifactMetadata { PublishMode mode = 1; string rid = 2; string tfm = 3; string arch = 4; int64 inspected_at_unix_ms = 5; }
enum PublishMode { PUBLISH_MODE_FDD = 0; PUBLISH_MODE_SCD = 1; PUBLISH_MODE_SINGLE_FILE = 2; PUBLISH_MODE_AOT = 3; }

message DotnetInventory { repeated DotnetComponent runtimes = 1; repeated DotnetComponent sdks = 2; }
message DotnetComponent { string name = 1; string version = 2; string install_root = 3; DotnetSource source = 4; }
enum DotnetSource { DOTNET_SOURCE_UNKNOWN = 0; DOTNET_SOURCE_PACKAGE_MANAGER = 1; DOTNET_SOURCE_SCRIPT = 2; DOTNET_SOURCE_MANUAL = 3; }
message InstallDotnetRequest { DotnetKind kind = 1; string channel = 2; InstallMethod method = 3; }
enum DotnetKind { DOTNET_KIND_ASPNETCORE_RUNTIME = 0; DOTNET_KIND_RUNTIME = 1; DOTNET_KIND_SDK = 2; }
enum InstallMethod { INSTALL_METHOD_PACKAGE_MANAGER = 0; INSTALL_METHOD_SCRIPT = 1; }
message UninstallDotnetRequest { string name = 1; string version = 2; }

message DnsProvider {
  string id = 1;
  string name = 2;
  DnsProviderType type = 3;
  int64 version = 4;
  bool has_credentials = 5; // 凭证永不返回
}
message UpsertDnsProviderRequest {
  DnsProvider provider = 1;
  int64 expected_version = 2;
  string credentials = 3; // 只允许写入请求；daemon 加密存储
}
message DeleteDnsProviderRequest { string id = 1; int64 expected_version = 2; }
enum DnsProviderType { DNS_PROVIDER_ALIYUN = 0; DNS_PROVIDER_DNSPOD = 1; DNS_PROVIDER_CLOUDFLARE = 2; }
message DdnsRecord {
  string id = 1;
  int64 version = 2;
  string provider_id = 3;
  string domain = 4;
  string rr = 5;
  repeated DnsRecordType types = 6;
  int32 ttl = 7;
  bool enabled = 8;
  string last_ipv4 = 9;
  string last_ipv6 = 10;
  int64 last_updated_at_unix_ms = 11;
  string last_status = 12;
}
enum DnsRecordType { DNS_RECORD_TYPE_A = 0; DNS_RECORD_TYPE_AAAA = 1; }
message DdnsList { repeated DnsProvider providers = 1; repeated DdnsRecord records = 2; }
message UpsertDdnsRequest { DdnsRecord record = 1; int64 expected_version = 2; }
message DeleteDdnsRequest { string id = 1; int64 expected_version = 2; }
message DetectedIp { string ipv4 = 1; string ipv6 = 2; bool ipv4_cgnat_suspected = 3; }
```

## 契约约定

- `App.environment_vars` 只能携带非敏感值；secret 经 `ReplaceAppSecrets` 完整替换，daemon 加密保存。读取 App 时仅返回 `SecretReference`；secret 和 DNS 凭证仅可在写入请求中出现，明文永不通过 gRPC 响应、日志或审计详情返回。
- `UpsertApp`、`DeleteApp`、`ReplaceAppSecrets`、DNS provider 与 DDNS 更新必须携带上次读取的 `expected_version`。冲突返回 gRPC `ABORTED`；输入校验失败返回 `INVALID_ARGUMENT`；权限不足返回 `PERMISSION_DENIED`。
- `StartApp` 创建 `netpanel-app-<id>.service`；`StopApp` 停止该 service。`force=true` 的精确 systemd 属性由 daemon 固定实现，不允许客户端指定任意信号或 unit 属性。
- `STARTING` 表示 service 已启动但 readiness 未通过；`RUNNING` 表示 readiness 通过。Caddy 只在 `RUNNING` 时路由到真实 upstream。
- `StreamLogs` 读取对应 service 的 journald 记录；`StreamMetrics` 读取该 service cgroup 统计。
- Runtime 安装、卸载、DNS 凭证更新与强制停止均是高风险操作，除 socket 文件权限外还需 daemon 的角色授权与审计。

## .NET 侧实现要点

- Linux 的 daemon 用 `Grpc.AspNetCore`，Kestrel 配置 `ListenUnixSocket("/run/netpanel/daemon.sock")`；socket 归属专用组，面板 service 用 `SupplementaryGroups` 加入该组。Windows 适配器通过受 ACL 限制的 Named Pipe 承载同一 proto；pipe 不能回退到无认证 TCP。
- `optional` 标量字段要求当前的 proto3 C# 代码生成器；若工具链不支持，改用 wrapper 类型而非用 `0` 代表未设置。
- `.proto` 放 `Shared`，两端只引用生成代码，不能复制 DTO 或绕开 daemon 访问 SQLite。
