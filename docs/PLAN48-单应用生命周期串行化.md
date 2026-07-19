# PLAN48 单应用生命周期串行化

## 目标

让同一 app 的 Start、Stop、Restart、对账恢复和监督重启共享 daemon 内单一异步锁，防止并发启动、停止期间重新 materialize secret、或重启与自动恢复相互穿插。

## 实施

1. 在控制层增加按 app ID 分区的异步生命周期锁；不同 app 仍可并行，等待者支持取消。
2. Start、Stop、Restart 在获取同一 app 锁后执行；Restart 在一次持锁区间内完成 Stop→Start，不能递归获取锁。
3. secret materialization、启动失败清理、停止清理和状态更新均位于持锁区间。
4. 既有 reconciliation 和 supervision 通过 `AppControlService` 调用，自动共享该锁，不另行维护并发控制。
5. 锁在无持有者和无等待者时移除，避免长期运行 daemon 的 app ID 字典无限增长。
6. 覆盖同 app 并发启动、重启原子性、等待取消、锁回收和不同 app 可并行；运行全量回归。

## 门禁

- 同一 app 同时最多一个平台 Start/Stop 调用。
- Restart 不会死锁，且 Stop 与后续 Start 之间不能被另一个生命周期操作插入。
- 等待调用可取消，不会中断已经持锁的操作。
- 失败和停止后不残留运行期 secret。
- 本地构建、测试与差异检查通过。
