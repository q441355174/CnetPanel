# PLAN62 DDNS 配置与双栈收口

## 目标

收紧 DDNS 配置边界，修正 gRPC 记录类型缺失，并让面板可安全管理 A/AAAA 双栈记录。

## 十项任务

1. 验证 DNS 提供商名称和凭证。
2. 验证 DDNS provider、域名、RR、TTL 和记录类型。
3. 保存记录前确认 provider 存在。
4. 禁用记录不执行手动同步。
5. 禁用同步状态明确写为 `Disabled`。
6. `ListDdns` 返回完整 A/AAAA 类型。
7. 领域校验错误映射为 gRPC `INVALID_ARGUMENT`。
8. 面板支持 A 与 AAAA 复选。
9. 面板增加刷新、成功和明确同步失败反馈。
10. 增加领域/同步回归测试并运行本地门禁。

## 不在本次范围

- 真实 DNS 提供商 API 和公网 IP probe 配置。
- 后台定时同步、A/AAAA 独立退避和目标机网络验收。
- 目标机验收仍遵循 [PLAN60](PLAN60-目标机MVP验收.md)。

## 验收标准

- 无效或不完整 DDNS 配置不写入数据库。
- 禁用记录不会修改 DNS 提供商，双栈类型不在 gRPC 往返中丢失。
- 管理员能选择至少一个记录类型，并看见明确操作结果。
- format、Release warn-as-error build、全量测试、文档与部署静态校验通过。

## 状态

- 代码实施：已完成
- 本地质量门禁：已通过（format、Release warn-as-error build、全量测试 107、文档/部署静态校验）
- 目标机验收：待按 PLAN60 执行
