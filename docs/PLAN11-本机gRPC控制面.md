# PLAN11 本机 gRPC 控制面

## 目标

让 Web 通过生成的 `netpanel.proto` 客户端调用 daemon，而不是直接访问数据库或平台适配层。

## 实施

- daemon 以 HTTP/2 Unix Domain Socket 监听 `/run/netpanel/daemon.sock`，不创建 TCP listener。
- 实现 `StartApp`、`StopApp`、`RestartApp` 与 `GetStatus` gRPC 映射，调用现有 `AppControlService`。
- Web 使用 `SocketsHttpHandler.ConnectCallback` 建立 Unix Socket gRPC channel，并注入生成的 `SupervisorClient`。
- Windows Named Pipe gRPC 明确抛出未实现异常，不静默回退到 TCP。

## 门禁

- Web 不引用 SQLite、EF Core、platform adapter 或 daemon 项目。
- Unix Socket 通道不使用网络地址或 TCP listener。
- 无效 app ID 返回 gRPC `INVALID_ARGUMENT`；未运行 app 返回 `NOT_FOUND`。
- 格式、构建、单元测试、文档和部署校验通过。
