# PLAN75 安装与校验接线

## 目标

消除 Windows/Linux 安装路径与 daemon 校验根不一致，并让 Web cookie Secure 策略匹配实际监听协议。

## 十项任务

1. `AppValidationOptions` 读取 `Deployment:ApplicationRoot`。
2. `DeploymentOptions` 与校验根使用同一绝对路径。
3. 未配置时回退 `BaseDirectory/apps`。
4. Web cookie Secure 在纯 HTTP 回环使用 `SameAsRequest`。
5. 监听 URL 全为 HTTPS 时使用 `Always`。
6. 补充自定义 app 根校验测试。
7. 补充 cookie Secure 策略测试。
8. 更新部署静态校验。
9. 更新 PLAN74/60 遗留项。
10. 执行本地质量门禁。

## 验收标准

- 配置 `Deployment:ApplicationRoot=C:\NetPanel\apps` 后，该根下 ExecPath/WorkingDirectory 可通过校验。
- HTTP 回环监听不再强制 `CookieSecurePolicy.Always`。
- format、Release warn-as-error build、全量测试、文档/部署静态校验通过。

## 状态

- 代码实施：已完成
- 本地质量门禁：已通过（format、Release warn-as-error build、全量测试 134、文档/部署静态校验）
- Windows 短复验：已通过（2026-07-19）
  - InstallRoot/apps 下 Upsert/Start 成功；越界 ExecPath 拒绝；HTTP 回环登录 cookie 无 forced Secure，home 200
