# PLAN12 Windows Named Pipe gRPC

## 目标

在 Windows 上让 daemon 与 Web 使用 HTTP/2 Named Pipe 传输，不暴露 TCP 控制端口。

## 实施

- daemon 根据 `LocalIpcEndpoint` 选择 Unix Domain Socket 或 Named Pipe Kestrel listener。
- Web gRPC channel 对 Named Pipe 使用 `NamedPipeClientStream` 作为 HTTP/2 连接流。
- 非 Windows 系统拒绝 Named Pipe 端点；Windows 不回退到 TCP。
- 既有服务契约和 `SupervisorGrpcService` 在两种本机传输上保持相同。

## 门禁

- Unix Socket 与 Named Pipe channel 工厂均可创建。
- 非 Windows Named Pipe 调用明确失败。
- daemon 不监听 TCP；Web 不访问 SQLite 或平台适配层。
