# PLAN47 生命周期错误语义

## 目标

为 Start、Stop、Restart 建立稳定的 gRPC 错误语义，并让 Web 对禁用、缺失和当前状态不允许的操作显示明确且不泄露内部异常的提示。

## 实施

1. 集中映射 `KeyNotFoundException` 为 `NOT_FOUND`、禁用或状态不允许的 `InvalidOperationException` 为 `FAILED_PRECONDITION`，其他生命周期操作失败为 `INTERNAL`。
2. Start、Stop、Restart 均使用同一映射，不向客户端返回路径、systemd、worker、secret 或 Win32 细节。
3. Web 详情页对禁用 app 显示 Disabled，且不显示 Start；运行中显示 Stop/Restart，非运行的已启用 app 显示 Start。
4. Web 生命周期操作按 gRPC 状态码显示安全提示，操作失败后仍刷新状态。
5. 添加 gRPC 映射和 Web 构建覆盖。

## 门禁

- 缺失 app 返回 `NOT_FOUND`。
- 禁用 app 的 Start 返回 `FAILED_PRECONDITION`，Web 不显示 Start。
- 平台细节和 secret 不出现在 gRPC/Web 错误中。
- 本地构建、测试与差异检查通过。
