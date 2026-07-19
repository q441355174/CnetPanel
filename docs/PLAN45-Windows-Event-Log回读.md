# PLAN45 Windows Event Log 回读

## 目标

让 Windows 平台日志流从 Application Event Log 回读 worker 写入的 `NetPanelWorker` 事件，并严格按 app ID 过滤，替代仅返回 worker 状态描述的占位日志。

## 实施

1. 定义可替换事件读取器，只读取固定 `Application` 日志和固定 `NetPanelWorker` source；不接受客户端提供日志名、source 或 Event Log XPath。
2. 解析固定 `app=<app-id> stream=<stdout|stderr> <message>` 格式，仅返回 app ID 完全匹配的事件；格式错误、未知流或其他 source 全部忽略。
3. `WindowsPlatformAdapter.StreamLogsAsync` 先验证 worker 状态，再读取并按时间升序返回有限历史事件；本切片不实现实时 Event Log subscription。
4. 限制回读数量为最近 500 条，避免单个 gRPC 请求遍历无限 Event Log；cursor 仅保留作后续续读扩展，不透传任意 Event Log 查询。
5. 增加 source、app ID、格式、排序和数量上限测试；Windows VM 验证事件源 ACL、实际写入和 gRPC 回读。

## 门禁

- Windows `StreamLogs` 返回对应 app 的 Event Log 条目，不暴露其他 app 或系统事件。
- 客户端不能选择 Event Log、事件源或任意查询表达式。
- 恶意或格式错误事件不进入 gRPC 输出。
- 回读有固定上限，且不泄露 secret、控制管道或内部路径。
- 本地构建和测试通过；真实 Event Log 权限与容量行为待 Windows VM 验收。
