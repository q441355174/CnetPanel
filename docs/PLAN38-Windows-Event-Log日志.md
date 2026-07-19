# PLAN38 Windows Event Log 日志

## 目标

让每个 Windows worker 异步排空业务应用的 stdout/stderr，并以 app ID、流类型和时间为上下文写入 Windows Application Event Log；避免高日志量阻塞业务进程、无限制事件写入或把 secret 作为日志载体。

## 实施

1. 新增 worker 专属日志写入器，固定使用 `NetPanelWorker` 事件源和 `Application` 日志；安装脚本以管理员权限预注册事件源，worker 运行期不创建事件源。
2. stdout/stderr 保持独立异步读取；每行限制为 8 KiB，超过部分截断并标记；空行不写入。
3. 每个 worker 使用滑动一分钟窗口，最多写入 120 条事件；超额行丢弃，并在下一可写窗口写入一条包含丢弃数量的告警。
4. 事件消息固定包含 app ID、`stdout`/`stderr` 和正文；不处理或回显运行期 secret 文件内容，写入失败只写 worker 标准错误，不能阻塞或终止业务 app。
5. 增加格式、截断、限流、丢弃摘要和 sink 失败隔离测试；Windows VM 验证 Event Log source ACL、实际事件记录及高日志量下业务进程不阻塞。

## 门禁

- worker 不将业务 stdout/stderr 直接遗留在 daemon 控制台；日志可按 app ID 和流类型在 Application Event Log 检索。
- 单条事件不超过 8 KiB，超过速率的日志不会无限增长或阻塞业务进程。
- Event Log 写入失败不会停止 worker 或业务 app。
- 事件源仅由安装流程注册，worker 运行期不执行管理员级事件源创建。
- 本地构建和测试通过；Event Log 权限、容量与负载行为仅在 Windows VM 验收后标记为已验证。
