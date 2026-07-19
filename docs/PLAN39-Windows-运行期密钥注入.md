# PLAN39 Windows 运行期密钥注入

## 目标

让 Windows worker 仅从 daemon materialize 的运行期环境文件加载密钥到业务进程环境，避免将密钥置于命令行、worker 控制管道、状态文件、日志或 gRPC 响应中。

## 实施

1. worker 仅接受已由 daemon 传入的绝对 `SecretEnvironmentFile` 路径；拒绝 reparse point、目录、非 `.env` 文件和不存在的路径。
2. 使用受限 `NAME=value` 格式读取文件：名称只允许 ASCII 字母、数字、下划线，值支持现有反斜杠、换行转义；不允许重复名、NUL、未转义换行或任意 shell 语法。
3. 在 `ProcessStartInfo.Environment` 设置解析后的密钥，且不将环境值或源文件路径写入状态、控制命令、审计或 worker 输出。
4. `RuntimeSecretMaterializer` 保持 Linux 权限路径；Windows ACL、app 用户令牌和 daemon/service SID 授权依赖低权启动计划完成后实施。此计划不宣称 Windows NTFS ACL 已完成。
5. 增加环境文件格式、重复键、转义、链接拒绝和 `ProcessStartInfo` 环境传递测试；Windows VM 验证 worker/app 用户对 secret 目录的实际 ACL。

## 门禁

- Windows app 可通过环境变量读取已加密存储、运行期 materialize 的 secret，且 secret 不出现在命令行或控制协议。
- 非法路径、链接、重复名称和非法环境格式全部拒绝。
- worker 写入 Event Log、状态文件和错误输出时不包含 secret 值或环境文件路径。
- Windows ACL 和低权用户可读性在对应计划与 VM 验收前不标记为已完成。
- 本地构建与测试通过。
