# PLAN68 应用环境变量管理

## 目标

在应用编辑器中管理非敏感环境变量，同时收紧服务端边界，禁止通过普通变量保存 credential、password、secret 或 token。

## 十项任务

1. 识别并拒绝敏感环境变量名称。
2. 维持 secret 仅通过 write-only secret 注入接口配置。
3. 增加服务端变量名称回归测试。
4. 添加逐行 `KEY=VALUE` 编辑区。
5. 解析时保留值中的等号。
6. 无等号、空名称或重复名称在本地拒绝。
7. 编辑已有应用时稳定加载变量。
8. 保存时清空并重建 gRPC map。
9. 显示本地格式错误，不发送远程请求。
10. 更新安全文档并执行本地门禁。

## 安全约束

- 普通环境变量只能容纳非敏感运行配置。
- 名称含 `secret`、`password`、`token`、`credential`、`apikey` 或 `api_key` 的变量必须使用 Secret 区域。
- UI、gRPC 响应、审计和日志均不返回 secret 明文。

## 状态

- 代码实施：已完成
- 本地质量门禁：已通过（format、Release warn-as-error build、全量测试 122、文档/部署静态校验）
- 目标机验收：待按 PLAN60 执行
