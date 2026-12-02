# AceCleaner · ACE 进程终止与残留清理

> 立项阶段原型 v0.1 —— 已完成可运行的最小闭环（扫描 → 分级终止 → 卸载驱动 → 删除残留 → 复核）。

---

## 1. 项目目标

| 编号 | 目标 | 状态 |
|---|---|---|
| G1 | 识别并终止所有 ACE / SGuard / AntiCheatExpert 用户态进程 | ✅ 已实现 |
| G2 | 禁用并停止 ACE 服务与内核驱动，阻止被杀后自动拉起 | ✅ 已实现 |
| G3 | 清理 ACE 安装目录、ProgramData 配置目录、System32\drivers 下的残留驱动 | ✅ 已实现 |
| G4 | 对 PPL 保护进程提供内核层兜底（BYOVD 清 `PS_PROTECTION`） | ✅ 框架完成，待接驱动 |
| G5 | 一键还原（服务启动类型恢复 Demand） | ✅ 已实现 |
| G6 | 误删防护（三重白名单 + 其他反作弊排除表） | ✅ 已实现 |

**非目标**：不做 ACE 驱动完整性篡改、不做反检测持久化、不修改游戏文件。目标是"关掉它 + 清干净"，不是"骗过它"。

---

## 2. 为什么不能只 `TerminateProcess`

ACE 是三层结构，杀用户态进程等于捅马蜂窝：

```
┌─────────────────────────────────────────────────────┐
│ L3  游戏进程 (Game.exe)                              │
│        │ 加载                                         │
│ L2  ACE 用户态 (SGuardSvc64.exe / ACE-Service64.exe) │
│        │  ① 服务守护：进程被 kill 后 200ms 内重启      │
│        │  ② 部分版本以 PPL(PsProtectedSignerWinTcb) 运行│
│ L1  内核驱动 (ACE-BASE.sys / ace-game.sys / ACE-CORE*)│
│        │  ③ ObRegisterCallbacks 拦截 OpenProcess      │
│        │  ④ 文件保护：对自身目录加 SYSTEM 所有权      │
│ L0  Boot 驱动 (ACE-BOOT.sys, Start=System)           │
└─────────────────────────────────────────────────────┘
```

对应四条对抗线，缺一条就失败：

| 障碍 | 表现 | 对策 |
|---|---|---|
| ① 服务守护 | 杀了立刻重启 | **先 `ChangeServiceConfig` 置 Disabled，再 Stop**，顺序不能反 |
| ② PPL 保护 | `OpenProcess(PROCESS_TERMINATE)` 返回 5 | 内核写 `_EPROCESS.Protection = 0` |
| ③ Ob 回调 | 非 PPL 也拿不到终止句柄 | `SeDebugPrivilege` + 内核路径 |
| ④ 文件保护 | 删除返回 ACCESS_DENIED | `TakeOwnership` → 重写 DACL → 清属性 → 必要时 `MoveFileEx(DELAY_UNTIL_REBOOT)` |

---

## 3. 分层执行策略

程序内部把终止能力分成 4 个 Tier，逐级降级：

| Tier | 手段 | 权限要求 | 成功率（实测场景） |
|---|---|---|---|
| T0 | `OpenProcess(TERMINATE)` + `TerminateProcess` | 管理员 + SeDebug | 游戏未运行时 ~95% |
| T1 | `OpenProcess(PROCESS_ALL_ACCESS)` 重试 | 同上 | +2% |
| T2 | `NtTerminateProcess` 直调（绕用户态 hook） | 同上 | +1% |
| T3 | 线程全挂起 `SuspendThread`（压制而非杀死） | 同上 | 兜底 |
| T4 | **BYOVD 清 PPL → 回落到 T0** | 可加载签名驱动 | PPL 场景唯一解 |

T4 需要自备具备任意内核读写原语的驱动，放入产物目录的 `drivers\` 下，默认路径 `drivers\RTCore64.sys`。

### 3.1 T4 的 EPROCESS 字段定位

内核路径必须知道 `_EPROCESS` 中四个字段的偏移，而微软每次重新编译 ntoskrnl 都会让结构体整体位移。因此**不再维护版本偏移表**，改为运行时从内存特征自行推导（`Core/KernelBridge.cs` → `RuntimeEprocessResolver`）：

| 字段 | 定位锚点 |
|---|---|
| `UniqueProcessId` | System 进程 PID 恒为 4，在 System EPROCESS 块内扫描 `qword == 4` |
| `ActiveProcessLinks` | 先试 `pidOff + 8` 快速路径（历史布局均为此），未命中再在 0x200 范围内按链自洽性验证 |
| `Protection` | **正负样本矩阵**：所有 PPL 进程在该位置等于各自保护级别，所有普通进程该位置必须为 0 |
| `ImageFileName` | System 块内搜索 `"System\0"`（要求后跟 NUL，避免命中 `SystemRoot`） |

**Protection 是唯一会被写入的字段，所以校验最严**：必须恰好存在一个候选偏移同时满足全部样本。任何一步不满足都返回失败，内核兜底直接中止——写错偏移的代价是蓝屏，宁可放弃。

**前置条件：必须管理员权限。** `lsass` / `csrss` 的 DACL 只放行 Administrators，普通权限拿不到 PPL 正样本，此时解析会明确报「无 PPL 正样本」并拒绝执行。

验证方式：

```bash
# 管理员命令行
acecli.exe --samples
```

正常应看到若干正样本（`lsass` 为 `0x41`、`csrss` 为 `0x61` 之类的 PPL 字节）。若「正 0」，说明权限不足或系统未启用 RunAsPPL。

> 实测记录（Windows 11 Build 26100，`RunAsPPL=2` 已由 UEFI 锁定）：
> 管理员下 lsass(1636)/csrss 可提供正样本；普通权限下 OpenProcess 被 DACL 拒绝，采样只剩负样本——这是预期的权限边界，不是缺陷。

---

## 4. 目录结构

```
AceCleaner/
├── AceCleaner.slnx
├── build.cmd
├── README.md
├── tools/
│   ├── make-icon.ps1             # 生成 app.ico（7 个尺寸的 PNG-in-ICO）
│   ├── mklnk/                    # 创建 .lnk 快捷方式的小工具（IShellLink）
│   ├── shot/                     # 真实抓屏工具（CopyFromScreen，正确处理 WndProc 自绘控件）
│   └── ui-preview.png            # 界面快照
└── src/
    ├── AceCleaner/                 # WinForms GUI（requireAdministrator）
    │   ├── AceCleaner.csproj
    │   ├── app.manifest
    │   ├── app.ico                 # 应用图标
    │   ├── Program.cs              # 单实例 + 提权 + 异常兜底
    │   ├── MainForm.cs             # 主窗口：顶栏/卡片/页签/日志/操作区
    │   ├── Ui.cs                   # 自绘控件：StatCard / FlatActionButton / PillLabel
    │   ├── CliRunner.cs            # --scan 等命令行入口
    │   ├── drivers/                # BYOVD 驱动存放位置
    │   ├── Core/
    │   │   ├── AceCatalog.cs       # 特征库（进程名/服务前缀/驱动前缀/路径/排除表）
    │   │   ├── ElevationHelper.cs  # UAC 提权重启 + TestSigning 检测
    │   │   ├── Logging.cs          # 双通道日志（UI 事件 + 文件）
    │   │   ├── PrivilegeHelper.cs  # 6 个关键特权启用
    │   │   ├── SecurityHelper.cs   # 夺所有权 + 重写 DACL + 清属性
    │   │   ├── ProcessScanner.cs   # Toolhelp 枚举 + PS_PROTECTION 读取
    │   │   ├── ProcessKiller.cs    # T0~T3 分层终止 + 多轮循环
    │   │   ├── ServiceHelper.cs    # 服务枚举/禁用/停止/删除 + ACL 修复
    │   │   ├── FileCleaner.cs      # 落点扫描 + 递归强删 + 重启删除
    │   │   ├── DeepUninstaller.cs  # 深度卸载：服务注册项 / 注册表 / 快捷方式
    │   │   ├── KernelBridge.cs     # BYOVD 抽象 + EPROCESS 运行时字段定位 + PPL 清除
    │   │   └── CleanupEngine.cs    # 五阶段编排
    │   └── Native/
    │       └── NativeMethods.cs    # 全部 P/Invoke
    └── AceCleaner.Cli/             # 无清单控制台版，共享同一份 Core 源码
        ├── AceCleaner.Cli.csproj
        └── Program.cs
```

---

## 5. 构建与运行

> **构建产物不在项目目录内**。`obj` / `bin` 统一输出到 `%LOCALAPPDATA%\AceCleaner\build`，
> 因为 OneDrive 客户端无法排除同步目录下的子文件夹（设置里只能选桌面/文档这类顶层文件夹），
> 把产物移出去是唯一可靠的做法。相关配置写在各个 `.csproj` 的 `BaseOutputPath` / `BaseIntermediateOutputPath`。

```bash
# 一键：编译 + 刷新 dist（推荐）
deploy.cmd

# 只编译，不刷 dist
build.cmd
```

产物位置：

| 项目 | 路径 |
|---|---|
| GUI | `%LOCALAPPDATA%\AceCleaner\build\bin\AceCleaner\Release\net8.0-windows\win-x64\AceCleaner.exe` |
| CLI | `%LOCALAPPDATA%\AceCleaner\build\bin\AceCleaner.Cli\Release\net8.0-windows\acecli.exe` |

```bash
# 命令行用法（无需 UAC 即可只读扫描）
acecli.exe --scan-only
acecli.exe --dry               # 全流程演练，不实际修改
acecli.exe --dry --uninstall   # 演练深度卸载，预览会删哪些服务/注册表
acecli.exe                     # 真实执行（一键清理）
acecli.exe --uninstall         # 真实执行深度卸载（不可逆）
acecli.exe --deep              # 加全盘游戏目录扫描
acecli.exe --kernel            # 启用 BYOVD 兜底
```

### 5.1 界面

四块区域，从上到下：标题栏（版本 / 权限徽标）→ 四张统计卡片（服务、进程、落点、占用）→ 三页签明细表（进程 / 服务驱动 / 文件落点）→ 执行日志；底部为选项行 + 操作按钮组，主操作「一键清理」独立成红色实心按钮。

启动即自动扫描一次。所有耗时操作在后台线程执行，界面不阻塞。

> 界面快照见 `tools/ui-preview.png`（快照为降权预览版，徽标显示「受限」；正常启动时显示绿色「管理员」）。

界面元素说明：标签栏与列表均为自绘。`AceTabControl` 在 `WndProc` 里覆盖绘制整条标签带（`TabControl.BackColor` 对原生控件无效、`DrawItem` 时序不可靠），`ThemedListView` 用 `OwnerDraw` 实现列头底色、隔行浅色、整行选中高亮与单元格内边距。

> **抓屏调试注意**：用 `Form.DrawToBitmap` 截不到上述 `WndProc` 自绘的内容——它走 `WM_PRINT` 而非 `WM_PAINT`。需要真实外观时用 `tools/shot`（`CopyFromScreen`，已声明 DPI 感知，否则 125% 缩放下会被裁掉右下角）。

### 5.2 部署到桌面

```
桌面/
├── AceCleaner.lnk          # 双击即启动（自动请求管理员权限）
└── AceCleaner/
    ├── deploy.cmd          # 编译 + 刷新 dist
    ├── build.cmd           # 仅编译
    ├── dist/               # 可直接运行的产物
    │   ├── AceCleaner.exe  # GUI
    │   ├── acecli.exe      # 命令行版
    │   └── drivers/        # BYOVD 驱动存放位置
    ├── src/                # 源码（无 bin / obj）
    ├── tools/              # 图标生成、快捷方式生成
    └── README.md
```

改了代码后跑一次 `deploy.cmd`，会自动编译并把产物刷进 `dist/`。

### 5.3 各按钮到底做了什么

五阶段流程是「禁用服务 → 停止服务/卸载驱动 → 终止进程 → 删除文件 → 复核重扫」，
不同按钮只是选择执行其中几个阶段：

| 按钮 | 禁用服务 | 停服务/卸驱动 | 终止进程 | 删除文件 | 删服务注册项 | 清注册表 | 保留卸载器 | 复核 |
|---|---|---|---|---|---|---|---|---|
| **一键清理** | ✅ | ✅ | ✅ | ✅ | ❌ | ❌ | ✅ | ✅ |
| **终止进程** | ❌ | ✅ | ✅ | ❌ | ❌ | ❌ | ✅ | ✅ |
| **删除文件** | ❌ | ❌ | ❌ | ✅ | ❌ | ❌ | ✅ | ✅ |
| **深度卸载** | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ | ❌ | ✅ |
| **还原服务** | 把 ACE 服务的启动类型改回「手动（Demand）」 | | | | | | | |

四个删除型操作的差别只在「要不要改服务启动类型」「要不要删文件」「要不要抹系统痕迹」：

- **一键清理**：把启动类型改成 `Disabled` 再停 → **重启后也不会再加载**，但服务注册项还在，可用「还原服务」恢复。
- **终止进程**：只 `ControlService(STOP)` 停服务 + 卸载驱动 + 杀进程，**启动类型保持 `Demand`** → 打完游戏点一下能立刻关干净，下次开游戏 ACE 照常自动拉起。
- **删除文件**：只删落点，服务与进程都不动。官方 `Uninstaller.exe` 始终保留。
- **深度卸载**：一键清理 + `DeleteService` 删服务注册项 + 清 `Uninstall` 卸载条目与厂商注册表键 + 删快捷方式，**连 `Uninstaller.exe` 一并删除**。不可逆。

#### 深度卸载具体做什么

在阶段 4（删文件）之后插入阶段 4b，由 `Core/DeepUninstaller.cs` 执行：

| 动作 | 实现 |
|---|---|
| 删服务注册项 | `DeleteService()`，12 个键全部移除（不是改 `Disabled`） |
| 删「应用和功能」条目 | `HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\AntiCheatExpert` |
| 删厂商注册表主键 | `HKLM/HKCU\SOFTWARE\AntiCheatExpert`、`...\WOW6432Node\AntiCheatExpert`、`SGuard`、`ACEGuard` |
| 删快捷方式 | 开始菜单 `AntiCheatExpert` 目录、桌面 `*AntiCheat*.lnk` |
| 不保留卸载器 | `PreserveUninstaller = false`，`Uninstaller.exe` 一起删 |

演练可以完整预览要删的东西（`--dry --uninstall`）：

```
── 阶段 4b：深度卸载（不可逆）─────────────
[演练] 删除服务注册项: ACE-ADVT
...（共 12 个）
[演练] 删除卸载项: HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\AntiCheatExpert (AntiCheatExpert)
深度卸载统计：服务注册项 12 / 注册表项 1 / 快捷方式 0
```

> 本机实测：快捷方式为 0，因为 ACE 通过游戏安装时不创建开始菜单/桌面快捷方式。

**注意**：深度卸载后 `Uninstaller.exe` 已删除，「应用和功能」条目也不存在了，
想重装只能由游戏启动器重新下发。这是刻意的——深度卸载的语义就是「当作从没装过」。

对应代码：`Core/CleanupEngine.Run()` 里按 `CleanupOptions` 的四个布尔开关分段执行；
`MainForm.OptKillOnly()` = `{ DisableServices=false, StopServices=true, DeleteFiles=false }`；
`MainForm.OptFilesOnly()` = `{ DisableServices=false, StopServices=false, KillProcesses=false, DeleteFiles=true }`。

#### 非系统盘安装的定位

ACE 有两种分发方式：独立安装（固定在 `C:\Program Files\AntiCheatExpert`），
以及随游戏分发（装在游戏目录下，可在任意盘）。后者靠固定路径清单找不到。

因此扫描阶段会从**服务注册项的 `ImagePath`** 与**进程映像路径**反推安装目录
（`FileCleaner.InferFromImagePath`）：去掉 `\??\` / `\SystemRoot\` 前缀后向上最多 6 层，
取**最上层**的 `AntiCheatExpert` / `ACEGuard` / `SGuard` 目录。

服务注册项存的是绝对路径，与盘符无关，所以装 D/E/Z 盘都能定位；
而且这是纯字符串处理，毫秒级完成，不需要全盘扫描。

去重按**包含关系**判定（`IsCoveredByExisting`）。反推很容易产出现有目录的子路径
（如 `...\AntiCheatExpert\SGuard`），若只做「完全相同」去重，会虚增统计体积
并让同一批文件被重复删除。

```bash
# 验证反推逻辑
acecli.exe --infer "\??\D:\Games\X\AntiCheatExpert\ACE-BASE.sys"
# 输出：D:\Games\X\AntiCheatExpert  (目录，整包都会被清理)
```

> 实测（Windows 11 26100）：在 `D:\AceTest\AntiCheatExpert` 造 3 个假文件后，
> 默认扫描仍报 5 个落点——反推只认**已注册服务**指向的路径，不会误扫无关目录；
> 传入伪造的 `ImagePath` 时能正确定位到该目录，深层 `SGuard\x64` 下的路径也能上溯到根。

#### 「删除文件」的具体含义

**不是只删旧版本残留**，而是删掉扫描到的**全部** ACE 文件落点——包括当前正在使用的版本：

- `C:\Program Files\AntiCheatExpert`（约 138 MB，含 `ACE-Service64.exe`、`SGuard\x64\plugins\*` 等）
- `C:\ProgramData\AntiCheatExpert`（约 18 MB，日志与 boot 缓存）
- `C:\Windows\System32\drivers\` 下的 `ACE-BASE.sys`、`ace-game.sys`、`ACE-ADVT.sys` 等

**例外：官方卸载器会被保留。**

`C:\Program Files\AntiCheatExpert\Uninstaller.exe` 在删除时被跳过（见 `AceCatalog.PreservedFileNames`），
目录因此不会被删空，程序会记一条「保留目录（内含官方卸载器）」而不是「残留」。
保留它的目的是让「应用和功能」里的卸载项仍然可用，之后可以走官方卸载器收尾服务注册项。

演练模式（`--dry`）能预先看到保留结果：

```
[演练] 删除 系统路径: C:\Program Files\AntiCheatExpert (138.57 MB, 27 文件)
  [演练] 将保留: C:\Program Files\AntiCheatExpert\Uninstaller.exe
```

实际后果取决于 ACE 当前状态：

| ACE 状态 | 结果 |
|---|---|
| 服务和驱动都没加载（刚开机、没开游戏） | 大部分文件可立即删除，最干净的场景 |
| 驱动仍加载中（`ACE-BASE.sys` 等） | 该 `.sys` 删不掉 → 自动登记为「重启后删除」 |
| 进程在运行 | 被句柄占用的文件删不掉 → 登记「重启后删除」，空闲文件正常删掉 |

**什么时候用它**：只想回收磁盘空间（本机约 165 MB）、不想改服务配置、
或者打算继续用 ACE 只是清理旧版本残留。删完下次启动游戏时 ACE 会自动补齐缺失文件。

**什么时候别用它**：想彻底关掉 ACE —— 那要用「一键清理」，
因为单独删文件会让 ACE 处于半残状态，游戏启动时可能报完整性校验失败。
只想省内存/CPU、完全不想动文件，用「终止进程」。

### 5.4 版本管理

仓库已初始化（分支 `main`），首次提交记录了 v0.1.0 的完整状态。

```bash
git status                 # 查看改动
git add -A                 # 暂存
git commit -m "说明"        # 提交
git log --oneline          # 历史
git diff                   # 未暂存的差异
```

**`.gitignore` 策略**

| 规则 | 原因 |
|---|---|
| `dist/`、`bin/`、`obj/`、`*.exe`、`*.dll`、`*.pdb` | 构建产物，可由 `deploy.cmd` 重建，不入库 |
| `*.sys` | BYOVD 驱动体积大且涉及签名，需要时手动放入 `src/AceCleaner/drivers/` |
| `*.log`、`logs/` | 运行时日志 |
| `.vs/`、`*.user`、`*.suo` | IDE 与用户配置 |

入库的小体积二进制：`src/AceCleaner/app.ico`（图标）、`tools/ui-preview.png`（界面快照）。

**`.gitattributes`**：`.cmd` / `.cs` / `.csproj` / `.manifest` 固定为 CRLF（避免 cmd.exe 解析异常），
`.md` 与 git 自身配置用 LF，`.exe`/`.dll`/`.ico`/`.png` 标记为 binary 不参与换行转换。

> 注意：仓库位于 OneDrive 同步目录内。单机使用没问题，但**多设备同时改同一个仓库容易产生冲突副本**。
> 如需多机协作，建议只保留一份本地仓库，或把 `.git` 排除出 OneDrive 同步。

---

## 6. 实测记录（本机 Windows 11 Build 26100）

`acecli.exe --scan-only` 输出：

```
进程 0 | 服务/驱动 11 | 文件落点 5

[SVC ] ACE-BASE                   内核驱动  Demand  \??\C:\WINDOWS\system32\drivers\ACE-BASE.sys
[SVC ] ACE-BOOT                   内核驱动  System  \??\C:\Program Files\AntiCheatExpert\ACE-BOOT.sys
[SVC ] ACE-CORE102706             内核驱动  Demand  \??\C:\Program Files\AntiCheatExpert\ACE-CORE102706.sys
[SVC ] ACE-CORE202706             内核驱动  Demand  \??\C:\Program Files\AntiCheatExpert\ACE-CORE202706.sys
[SVC ] ACE-CORE302706             内核驱动  Demand  \??\C:\WINDOWS\system32\drivers\ACE-CORE302706.sys
[SVC ] ACE-CORE30405              内核驱动  Demand  \??\C:\Program Files\AntiCheatExpert\ACE-CORE30405.sys
[SVC ] ace-game                   内核驱动  Demand  \SystemRoot\System32\drivers\ace-game.sys
[SVC ] ace-game-0                 内核驱动  Demand  \SystemRoot\System32\drivers\ace-game-0.sys
[SVC ] ACE-SSC-DRV64              内核驱动  Demand  \??\C:\Program Files\AntiCheatExpert\SGuard\x64\plugins\ACE-SSC-DRV64.sys
[SVC ] AntiCheatExpert Protection 用户态服务 Demand  "...\ACE-Service64.exe"  -autorun
[SVC ] AntiCheatExpert Service    用户态服务 Demand  "...\SGuard\x64\SGuardSvc64.exe" -autorun
[FILE] 系统路径   138.17 MB  27 个  C:\Program Files\AntiCheatExpert
[FILE] 系统路径    18.63 MB   3 个  C:\ProgramData\AntiCheatExpert
[FILE] 内核驱动     1.11 MB   1 个  C:\WINDOWS\System32\drivers\ACE-ADVT.sys
[FILE] 内核驱动     4.03 MB   1 个  C:\WINDOWS\System32\drivers\ACE-BASE.sys
[FILE] 内核驱动     2.68 MB   1 个  \SystemRoot\System32\drivers\ace-game.sys
```

**实测发现的坑（已修）**：

1. 最初用 `Contains("AntiCheat")` 匹配服务名，把 `EAAntiCheat` / `EAAntiCheatService` / `EasyAntiCheat_EOS` 全部误杀 → 改为**前缀白名单 + 厂商排除表**。
2. `ACE-CORE102706.sys` 这类带版本号后缀的驱动名，精确匹配必然漏 → 改用**前缀匹配**。
3. `ACE-ADVT.sys` 不在任何已有名单里 → 补充前缀 `ace-advt`。
4. `C:\ProgramData\AntiCheatExpert` 内容不含典型 exe/sys，被内容特征校验跳过 → 白名单路径改为**只看非空**。

---

## 7. 立项评估

### 可行性：高

- 用户态部分（G1/G2/G3/G5）纯 Win32 API 即可完成，代码已跑通。
- 内核部分（G4）依赖外部已签名驱动，属工程集成而非算法难题。

### 工作量估算

| 阶段 | 内容 | 人日 |
|---|---|---|
| M1 | 扫描/禁用/终止/删除主链路 | 3（已完成） |
| M2 | 误杀防护 + 白名单策略 + 日志审计 | 2（已完成） |
| M3 | PPL 场景 BYOVD 集成与偏移自动探测 | 4 |
| M4 | 还原/回滚、异常中断恢复、驱动卸载清理 | 2 |
| M5 | UI 打磨、产物签名、安装包 | 2 |

### 主要技术难点

1. ~~**EPROCESS 偏移随 Windows 版本漂移**~~（已解决）。M3 已实现运行时字段定位：`PID=4` 锚点定位 `UniqueProcessId`，链校验（绕回头部 + 全节点 PID 合法）定位 `ActiveProcessLinks`，PPL 进程用户态保护字节做锚定位 `Protection`，解析失败即中止内核兜底，不写未知偏移。
2. **DSE / HVCI 拦截 BYOVD**。Win11 22H2+ 默认开启内存完整性，微软易受攻击驱动黑名单会直接拒载。备选路径：`g_CiOptions` patch 关 DSE（需已有一次内核读写，鸡生蛋问题）、或使用 WHQL 签名的合法驱动原语。
3. **ACE 自更新**。ACE 每次游戏启动会校验并重装组件，本工具的清理由此具备"一次性"特征，需要配合"游戏启动前拦截"或"服务永久禁用 + 启动项清理"才能持久。
4. **文件占用**。`ACE-BASE.sys` 若已被加载，`DeleteFile` 必然失败，只能 `MoveFileEx(MOVEFILE_DELAY_UNTIL_REBOOT)`，因此删除必须分"立即"与"重启后"两段完成。

### 差异化

ACE 官方自带 `C:\Program Files\AntiCheatExpert\Uninstaller.exe`，能干净卸载但需要联网校验且会留下服务项。本工具的定位是**离线、按需、可选择性**（只关进程不删文件 / 只删文件不动服务 / 全清），这是官方卸载器做不到的。

---

## 8. 风险控制（工程层面）

| 风险 | 缓解 |
|---|---|
| 误删系统文件 | `IsSafeToDelete` 三重校验：禁止盘符根与系统目录、必须命中 ACE 特征、`drivers` 下只允许白名单 `.sys` 文件名 |
| 误杀其他反作弊 | `ServiceExcludeHints` 覆盖 EAC / BattlEye / Vanguard / GameGuard / XIGNCODE / mhyprot |
| BSOD | 内核写操作前先 `Read` 校验 `UniqueProcessId == pid`，不匹配立即中止；偏移不确定时只读不写 |
| 驱动残留 | BYOVD 用临时服务名，`finally` 中必卸载并 `DeleteService` |
| 操作不可逆 | GUI 二次确认弹窗 + `--dry` 演练模式 + 完整日志落 `%ProgramData%\AceCleaner\logs` |

---

## 9. 下一步（M3 优先）

- [ ] 接入可用的 BYOVD 驱动并完成 PPL 场景端到端验证
- [x] EPROCESS 偏移自动探测（运行时内存特征定位，见 `RuntimeEprocessResolver`）
- [ ] 增加"游戏启动前自动拦截"：注册表 `Image File Execution Options` 或文件系统过滤
- [ ] 服务禁用持久化：`Start=4` + 计划任务兜底复核
- [ ] 产物代码签名，避免被 ACE 驱动当作可疑进程优先处理
