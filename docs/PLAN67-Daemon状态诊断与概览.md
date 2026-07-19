# PLAN67 Daemon 状态诊断与概览

## 目标

通过既有本机 gRPC 控制面暴露 daemon 只读诊断状态，并在 Web 概览页显示控制面、数据库和受管应用汇总；不新增公网健康端点。

## 十项任务

1. 定义 `GetDaemonStatus` gRPC 契约。
2. 跟踪 daemon 启动时间。
3. 探测 SQLite 连接可用性。
4. 汇总已配置、运行、失败和停止应用数量。
5. 汇总当前平台标识。
6. 注册 daemon 状态服务。
7. 映射诊断状态至本机 gRPC。
8. 概览页显示状态与启动时间。
9. 区分 daemon RPC 失败与数据库不就绪。
10. 增加单元测试并执行本地质量门禁。

## 安全约束

- 仅通过已受 ACL 保护的 Unix Socket 或 Named Pipe 访问。
- 不返回数据库路径、密钥、环境变量、进程命令行或应用 secret。
- 不新增 TCP、HTTP 或公网健康端点。

## 状态

- 代码实施：已完成
- 本地质量门禁：已通过（format、Release warn-as-error build、全量测试 116、文档/部署静态校验）
- 目标机验收：待按 PLAN60 执行
