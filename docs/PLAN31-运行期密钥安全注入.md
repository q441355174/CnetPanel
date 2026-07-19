# PLAN31 运行期密钥安全注入

## 目标

把已加密保存的应用密钥以运行期文件安全注入实际 Linux transient service，确保密钥不出现在命令行、普通环境变量、gRPC 响应、日志或审计详情中，并在停止或启动失败时清理。

## 实施

1. 扩展 `AppLaunchSpec`，传递由 daemon 生成且已校验的运行期 secret 目录；平台层只消费该受限路径，客户端无法提交 systemd 属性或任意 EnvironmentFile。
2. `RuntimeSecretMaterializer` 对 secret 文件名补充路径分隔符、NUL、重复名和符号链接/reparse point 防护；Linux 保持目录 `0700`、文件 `0600`，失败时清理整个目录。
3. Linux adapter 将固定的 `EnvironmentFile=<secret-directory>/.env` 属性作为参数化 `systemd-run` property 注入；`.env` 由 materializer 使用严格转义格式生成，且只由当前 app 的非 root 用户读取。
4. 启动流程在 platform 启动失败时立即清理运行期密钥；停止、删除和启动失败均清理。应用重启时重新生成文件。
5. Windows 保持 worker 专属运行目录传递，但本计划不实现 NTFS ACL/token 细节；为后续 Windows 实机验证保留相同抽象。
6. 添加单元与 Linux adapter 测试，验证 EnvironmentFile 参数、路径逃逸拒绝、失败清理、停止清理和密钥不出现在命令参数文本之外。

## 门禁

- Linux transient service 使用固定、参数化的 `EnvironmentFile`，且不通过 `--setenv` 传递 secret。
- secret 目录和文件权限分别为 `0700` / `0600`；非法名称、链接和越界路径全部拒绝。
- 启动失败、停止、删除和重启均不残留旧密钥。
- gRPC、审计、异常与 Web 不返回密钥或其实际文件路径。
- 本地质量门禁与 SSH Linux 编译、测试、发布验证通过。
