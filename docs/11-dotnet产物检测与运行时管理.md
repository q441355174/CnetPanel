# 11 .NET 产物检测与本机运行时管理

本篇合并两件强相关的事：**A. 判定业务 app 是不是可在本机跑的 Linux .NET 产物**
（产物检测），**B. 检测/安装/卸载本机的 .NET Runtime/SDK**（运行时管理）。
二者联动：A 判定「FDD 缺 runtime」时，B 提供「去安装」的能力。

---

# A. 业务 App 类型检测与校验

daemon 在管理一个 .NET app 前，必须先回答：**它是不是当前目标平台的 .NET 发布产物？
是哪种发布模式？本机能不能跑？该用什么命令拉起？** 本篇以 Linux 检测流程为主；Windows 复用
runtimeconfig/架构/runtime 校验，但必须接受 Windows PE、拒绝 Linux ELF，并校验 `win-x64` / `win-arm64` RID。

如果不做这层检测，最常见的翻车是：用户上传了 Windows 版发布包、或 framework-
dependent 包但目标机没装 runtime、或架构不匹配（x64 包丢到 arm64 机），
daemon 拉起就失败，且报错晦涩。

## 一、.NET 在 Linux 上的几种发布模式

| 模式 | 产物特征 | 是否需目标机装 runtime | 拉起命令 |
|------|----------|------------------------|----------|
| 框架依赖（FDD） | `MyApp.dll` + `MyApp`(apphost) + `.runtimeconfig.json` + `.deps.json` | **需要** | `dotnet MyApp.dll` 或 `./MyApp` |
| 自包含（SCD） | 原生 `MyApp` + 大量 `.so`（`libcoreclr.so` 等） | 不需要 | `./MyApp` |
| 单文件（Single-file） | 单个大 `MyApp`（运行时解压/内嵌） | SCD 单文件不需要 | `./MyApp` |
| Native AOT | 纯原生 ELF，**无 `.dll` 托管入口**，通常无 `.runtimeconfig.json` | 不需要 | `./MyApp` |
| ReadyToRun(R2R) | 是优化开关，非独立模式；叠加在 FDD/SCD 上 | 视底座而定 | 同底座 |

> 结论：**自包含 / 单文件 / AOT** 都是直接 `./MyApp`；**框架依赖**要判断 runtime。
> 面板推荐引导用户用自包含单文件发布（见 [02-前置需求.md](02-前置需求.md)），
> 但 daemon 仍需能识别并支持框架依赖包。

## 二、检测流程（daemon 拿到目录后逐步判定）

### 步骤 1：是不是 .NET 发布产物？
- 找 `*.runtimeconfig.json`：存在 → 基本确定是 FDD 或 SCD（非 AOT）。
- 找与目录同名、无扩展名的可执行文件（apphost）+ 读其 **ELF 魔数**（`0x7F 45 4C 46`）
  确认是 Linux ELF（**而非 Windows PE，魔数 `MZ`**）。
  - Linux 上若是 PE → 拒绝并明确提示需要 Linux 产物；Windows 上则反向要求 PE，并拒绝 ELF。
- 都没有 `.runtimeconfig.json` 但有 ELF 可执行 → 可能是 **Native AOT**，走 AOT 分支。

### 步骤 2：FDD 还是 SCD？——读 `.runtimeconfig.json`
```jsonc
// 框架依赖：引用共享框架，靠 runtime 提供
{ "runtimeOptions": {
    "tfm": "net10.0",
    "framework": { "name": "Microsoft.AspNetCore.App", "version": "10.0.0" },
    "rollForward": "Minor"
} }

// 自包含：内嵌框架
{ "runtimeOptions": {
    "tfm": "net10.0",
    "includedFrameworks": [ { "name": "Microsoft.NETCore.App", "version": "10.0.0" } ]
} }
```
- 有 `framework`/`frameworks` 且无 `includedFrameworks` → **FDD**。
- 有 `includedFrameworks` 或目录里带 `libcoreclr.so`/`libhostfxr.so` → **SCD**。
- 记录 `tfm`（如 `net10.0`）与所需框架版本、`rollForward` 策略备用。

### 步骤 3：架构是否匹配本机？——读 ELF 头
- 读 apphost/native 可执行的 ELF header `e_machine` 字段：
  - `0x3E` = x86-64；`0xB7` = AArch64。
- 与本机架构比对（`uname -m`：`x86_64` / `aarch64`）。不匹配 → 拒绝并报错。

### 步骤 4（仅 SCD/单文件/AOT）：libc 类型是否匹配？
- RID `linux-x64` 依赖 **glibc**；`linux-musl-x64` 用于 Alpine（**musl**）。
- Ubuntu/RHEL 都是 glibc。若产物是 musl 版丢到 glibc 机器 → 会因缺 `libc` 报错。
- 检测本机 libc：查 `ldd --version`（含 "musl" 关键字则 musl），或看
  `/lib/x86_64-linux-gnu/libc.so.6`（glibc 存在）。
- 简易信号：SCD 目录里 `.so` 是否为 musl 链接（可 `ldd` 探测其中一个 `.so`）。

### 步骤 5（仅 FDD）：本机 runtime 是否满足？
- `dotnet` 是否在 PATH（`which dotnet`）。
- `dotnet --list-runtimes` 输出比对：是否有满足 `.runtimeconfig.json` 请求版本 +
  `rollForward` 策略的 `Microsoft.NETCore.App` / `Microsoft.AspNetCore.App`。
  - 例：请求 `10.0.0` + `Minor`，机上有 `10.0.3` → 满足；只有 `9.x` → 不满足。
- 不满足 → 提示用户：装对应 runtime，或改用自包含发布。

### 步骤 6：可执行权限
- apphost/native 可执行需有 **执行位**（`chmod +x`）。
- **常见坑**：从 zip 解压会丢失 Unix 执行位。daemon 应在拉起前检查并（在授权下）
  自动补 `+x`，或明确报错提示。

## 三、检测结果 → 拉起命令决策

```
检测完成
├── PE(Windows) 产物         → 拒绝：不是 Linux 版
├── 架构不匹配               → 拒绝：架构不符（x64/arm64）
├── libc 不匹配(musl/glibc)  → 拒绝或告警
├── AOT / SCD / 单文件       → ExecPath=./MyApp,   Args=用户附加参数
└── FDD
     ├── runtime 满足        → ExecPath=./MyApp 或 dotnet, Args=MyApp.dll ...
     └── runtime 不满足      → 拒绝：缺 runtime，给出安装指引
```

- 优先用 apphost（`./MyApp`）而非 `dotnet MyApp.dll`：apphost 会正确设置环境、
  找 runtime，行为更接近用户本地。两者都可用时默认 apphost。
- 结果回填到 [07-数据模型.md](07-数据模型.md) 的 `ExecPath` / `Args`，并把检测
  出的模式、tfm、RID、架构存为 app 的只读元数据，供面板展示。

## 四、面板中的「预检（pre-flight）」体验

在用户点「启动」前，面板调用 daemon 的检测接口做一次预检，把结论直接展示：

- ✅ 自包含 · linux-x64 · net10.0 · 架构匹配 · 可执行 → 可启动
- ⚠️ 框架依赖 · 需 ASP.NET Core Runtime 10.0（本机已装 10.0.3）→ 可启动
- ❌ 检测到 Windows 版发布（PE 可执行）→ 请用 `-r linux-x64` 重新发布
- ❌ 架构不符：产物为 arm64，本机为 x86_64

> 建议在 [09-gRPC接口契约.md](09-gRPC接口契约.md) 增加一个
> `rpc InspectArtifact(InspectRequest) returns (ArtifactInfo)`，返回
> 模式/RID/架构/tfm/runtime 满足情况/可执行位等，供面板预检展示。

## 五、实现要点（C#）

- **ELF 头解析**：直接读文件前若干字节即可，无需第三方库
  （魔数 `0x7F454C46`，`e_machine` 在偏移 18 处，2 字节小端）。
- **PE 识别**：前两字节 `MZ`（`0x4D5A`）即 Windows。
- **runtimeconfig/deps 解析**：`System.Text.Json` 直接读。
- **runtime 列表**：`Process` 调 `dotnet --list-runtimes` 解析，或读
  `/usr/share/dotnet/shared/` 目录结构。
- **本机架构**：`RuntimeInformation.OSArchitecture`（daemon 自身即 Linux 进程）。
- 把上述封装成 `ArtifactInspector`，输出一个 `ArtifactInfo` 记录，贯穿检测→决策→展示。

---

# B. 本机 .NET 版本管理（Runtime / SDK）

承接 A 部分：框架依赖（FDD）的 app 要靠本机 runtime 才能跑，所以面板应能
**检测、展示、并（可选）安装/卸载**本机的 .NET 版本。

## B1. 先厘清：目标机需要的是 Runtime，不是 SDK

| 组件 | 作用 | 目标机（运行宿主）是否需要 |
|------|------|----------------------------|
| **.NET Runtime**（`Microsoft.NETCore.App`） | 跑控制台/服务类 app | FDD app 需要 |
| **ASP.NET Core Runtime**（`Microsoft.AspNetCore.App`） | 跑 Web app（含前者） | FDD 网站需要（装它即含 .NET Runtime） |
| **.NET SDK** | 编译、`dotnet publish` | **通常不需要**（除非在本机构建） |

- 本面板定位是**运行已发布的 app**，核心是**保证 FDD app 需要的 runtime 存在**；
  SDK 管理是低优先级可选项（仅当用户想在本机构建时才涉及，`global.json` 锁的是
  构建 SDK，不影响运行）。
- 若全用**自包含发布**（本项目推荐），目标机可一个 .NET 都不装——runtime 内嵌在 app 里。

## B2. 检测本机已装的 .NET

- 命令：`dotnet --list-runtimes` / `--list-sdks` / `--info`。
- **文件系统方式更可靠**（不依赖 dotnet 在 PATH）：扫 `{dotnet_root}/shared/
  Microsoft.NETCore.App/<ver>/`、`.../Microsoft.AspNetCore.App/<ver>/`、`sdk/<ver>/`。
- `{dotnet_root}` 常见位置：包管理器装在 `/usr/share/dotnet`（Ubuntu）、
  `/usr/lib64/dotnet` 或 `/usr/share/dotnet`（RHEL）；脚本/手动装在 `$HOME/.dotnet`
  或 `DOTNET_ROOT` 指定目录。
- **多安装位置的坑**：一台机可能同时有包管理器装的和脚本装到 `~/.dotnet` 的。daemon
  要扫描所有 root，并明确「业务 app 用哪个」——由拉起时注入的 `DOTNET_ROOT`/apphost
  解析决定（呼应 P2-4）。面板展示实际生效的那个。
- .NET **支持并行安装**多版本，FDD app 按 `.runtimeconfig.json` + `rollForward` 挑选，
  所以展示的是版本列表而非单一版本。

## B3. 安装 / 卸载 runtime（跨发行版，走平台适配层）

安装 .NET 是**修改系统的中/高风险操作**（需 root），经平台适配层
（[04-跨平台适配.md](04-跨平台适配.md)）执行，面板需二次确认（[05](05-权限与安全.md)）。

| 方式 | 示例 | 优点 | 缺点 |
|------|------|------|------|
| **包管理器**（推荐） | `apt/dnf install aspnetcore-runtime-10.0` | 随系统安全更新、可干净卸载 | 版本受源约束，需先配源 |
| **`dotnet-install.sh`** | `--channel 10.0 --runtime aspnetcore --install-dir ...` | 任意版本、免 root、并行灵活 | **无自动安全更新**，要自管 PATH/DOTNET_ROOT |

- **默认走包管理器**（享受安全更新）；包源没有的版本才用脚本，并在面板标注「不受
  系统自动更新覆盖」。
- **卸载前依赖检查**：遍历 `Enabled` 的 FDD app，模拟 rollForward 判断是否命中待卸载
  版本；命中则拒绝或告警，**不能把正在跑的 app 的地基抽掉**。

## B4. 面板功能与 gRPC 接口

- **「.NET 环境」页面**（系统级）：列出所有 runtime/SDK（标注版本、位置、来源）、
  一键安装缺失 runtime（流式回显日志）、带依赖检查的卸载入口。
- 与 A 部分联动：FDD app 预检显示「缺 runtime 10.0」时直接给「去安装」按钮。
- 正式 gRPC 契约已定义于 [09-gRPC接口契约.md](09-gRPC接口契约.md)：
  `ListDotnetInstalls`、`InstallDotnet` 与 `UninstallDotnet`。安装日志通过 `LogLine` server-streaming
  回显；请求以 `DotnetKind` 和 `InstallMethod` 明确类型和来源，避免在本文复制 proto 后产生漂移。

## B5. 实现要点
- 检测优先文件系统扫描得权威列表，`dotnet --info` 交叉验证，识别多安装 root。
- 来源判定：`/usr/share|/usr/lib` 且有 dpkg/rpm 记录 → 包管理器；`~/.dotnet` → 脚本/手动。
- 安装日志用 gRPC server-streaming 实时回显。
