# PLAN57 Windows secret 路径完整性

## 目标

在 Windows secret ACL 设置前拒绝缺失路径和 ReparsePoint，避免把 daemon 的密钥权限错误应用到 junction 或 symlink 指向的其他目录/文件。

## 实施

1. `RestrictDirectory` 检查目录存在且不是 ReparsePoint。
2. `RestrictFile` 检查文件存在且不是 ReparsePoint。
3. 部署静态校验强制检查上述保护逻辑。

## 验收

- Runtime secret 正常 materialize 流程保持通过。
- 缺失路径返回明确异常，重解析点路径拒绝设置 ACL。
- format、Release `warnaserror` build、全量测试和部署静态检查通过。
- Windows VM 仍需验证真实 junction/symlink 拒绝行为。

## 状态

- 代码修复：已完成
- 本地质量门禁：已通过（format、Release warnaserror build、全量测试 100、部署静态检查）
- Windows VM：未完成
