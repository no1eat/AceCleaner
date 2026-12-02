# AceCleaner

关闭并清理腾讯 ACE 反作弊（AntiCheatExpert / SGuard）的 Windows 小工具。

打完游戏后不想让它在后台常驻？卸载游戏后发现它还在占空间？这个工具用四个按钮解决这两件事。

> 只处理 ACE。EasyAntiCheat、BattlEye、Vanguard、GameGuard 等其他反作弊一律跳过，不会被误删。

---

## 什么时候用得上

**场景一：打完游戏，ACE 还在后台跑**

ACE 的服务和驱动会常驻，占用内存、持续扫盘。退出游戏后点一下「终止进程」，AI 立刻关干净，下次开游戏 ACE 照常拉起，不影响正常游玩。

**场景二：卸载游戏后，ACE 残留上百 MB**

很多游戏卸载时不会带走 ACE。工具扫描后能定位并删除安装目录、日志缓存和内核驱动，通常能回收 160 MB 左右。

**场景三：ACE 和其他软件冲突**

模拟器、录屏、Mod 工具经常和 ACE 打架。需要临时让 ACE 停一会儿时，「终止进程」就是为此准备的。

---

## 下载

### 方式一：安装包（推荐）

1. 打开本仓库右侧的 **Releases** 页面
2. 下载 `AceCleaner-0.1.2-win-x64.msi`
3. 双击运行，按向导完成安装（会请求管理员权限）
4. 装好后从**开始菜单**或**桌面快捷方式**启动

安装包已经内置 .NET 运行时，**不需要额外装任何东西**。

卸载：`设置 → 应用 → 已安装的应用 → AceCleaner → 卸载`，会一并清掉快捷方式和安装目录。

### 方式二：绿色版（免安装）

同样在 **Releases** 页面下载 `AceCleaner-0.1.2-win-x64-portable.zip`，解压到任意目录，
双击里面的 `AceCleaner.exe` 即可，不写注册表、不留痕迹，删掉文件夹就等于卸载。

适合放在 U 盘里带走，或者不想让系统里多一条安装记录的情况。

> 建议解压到**非系统盘的普通目录**（如 `D:\Tools\AceCleaner`）。放在桌面或 OneDrive 目录里也能用，
> 只是 OneDrive 会尝试同步这 69 MB 的文件。

### 方式三：从源码构建

需要先装 [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)。

```cmd
git clone https://github.com/no1eat/AceCleaner.git
cd AceCleaner

:: 一键编译并把产物收集到 dist 目录
deploy.cmd
```

产物在 `dist\`，双击 `dist\AceCleaner.exe` 即可运行。

想自己打安装包（需要 [WiX 5](https://wixtoolset.org/)）：

```cmd
deploy.cmd
dotnet publish src\AceCleaner\AceCleaner.csproj -c Release -r win-x64 ^
  --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true ^
  -p:EnableCompressionInSingleFile=true -p:DebugType=none -o publish

cd installer
wix build installer.wxs -o AceCleaner-0.1.2-win-x64.msi
```

---

## 使用

打开后先点「重新扫描」，等列表出来再决定做什么。

界面分三块：

- **上方四个卡片**：进程数、服务数、文件落点数、可回收空间
- **中间三个标签页**：进程 / 服务驱动 / 文件落点，列出扫到的所有目标
- **下方执行日志**：每一步操作都有记录，失败原因也会写清楚

普通操作直接点中间那排按钮；不确定就先跑演练：

```cmd
acecli.exe --dry
```

演练会完整走一遍流程并打印每一步打算做什么，但**不会真的删除任何东西**。

---

## 四个按钮的区别

这是本工具最容易搞混的地方。它们做的阶段不一样：

| 按钮 | 停服务 | 改启动类型 | 删文件 | 删注册表 | 适用场景 |
|---|---|---|---|---|---|
| **终止进程** | ✅ | ❌ | ❌ | ❌ | 打完游戏临时关掉，下次开游戏自动恢复 |
| **删除文件** | ❌ | ❌ | ✅ | ❌ | 只想回收磁盘空间，服务配置不动 |
| **一键清理** | ✅ | ✅ 禁用 | ✅ | ❌ | 不想再玩了，重启也不会加载（可用「还原服务」救回来） |
| **深度卸载** | ✅ | ✅ | ✅ | ✅ | 当作从没装过，不可逆 |

几个细节：

- **终止进程**会真正停止服务（不只是杀进程）。只管杀进程的话，ACE 的守护机制会在几百毫秒内把它拉起来，等于没做。
- **删除文件**会保留官方 `Uninstaller.exe`，方便之后从「应用和功能」里走正规卸载。
- **深度卸载**会连 `Uninstaller.exe` 一起删，并清掉「应用和功能」里的条目和注册表主键。删完无法还原。
- 想反悔就用「还原服务」，它把 ACE 服务的启动类型改回「手动」，下次开游戏照常加载。

---

## 命令行版

不想用 GUI，或者想写进脚本，可以用 `acecli.exe`：

```cmd
acecli.exe --scan-only            :: 只扫描，不做任何修改（不需要管理员）
acecli.exe --dry                  :: 演练完整流程，不实际执行
acecli.exe                        :: 执行一键清理
acecli.exe --uninstall            :: 执行深度卸载
acecli.exe --deep                 :: 额外全盘扫描游戏目录（慢，10~60 秒）
acecli.exe --kernel               :: 启用内核兜底（需要自备驱动，见下）
```

---

## 安全性说明

**会不会封号？**

工具只做两件事：停服务、删文件。**不修改 ACE 的任何可执行文件内容，不做内存注入，不伪造签名**。

但这仍然是"对反作弊的干预行为"。如果你在游戏运行期间操作，或者游戏本身要求 ACE 必须在线，可能被判定为异常环境。**建议只在游戏完全退出后使用。**

**会不会误删别的软件？**

有三重防护：

1. 删除前校验目标路径必须命中 ACE 特征（`AntiCheatExpert`、`SGuard`、`ACE-*.sys`）
2. 系统目录、盘符根目录、用户主目录一律拒绝
3. 内置排除表，命中 EasyAntiCheat / BattlEye / Vanguard / GameGuard / mhyprot 等直接跳过

**删错了怎么办？**

「一键清理」和「深度卸载」之外的操作都可逆。「还原服务」能恢复启动类型。文件删了就没了，需要重新开游戏让它自动重装。

**需要管理员权限吗？**

停服务、删系统目录里的驱动都需要。GUI 启动时会自动请求 UAC。命令行的 `--scan-only` 可以普通权限运行。

---

## 常见问题

**Q：扫描说找不到 ACE，但我明明装了**

默认只查系统盘的标准安装位置。如果 ACE 是随游戏装在 D/E 盘的，会自动从服务注册项反推真实路径。如果还是找不到，加 `--deep` 做全盘扫描。

**Q：清理后游戏进不去，提示反作弊初始化失败**

这是预期的——ACE 被删了。重新启动游戏，启动器会自动重新下载安装 ACE。

**Q：停服务的时候报拒绝访问**

ACE 的某些驱动注册了保护，普通管理员权限也停不掉。这时才需要「内核兜底」（`--kernel`），它需要你自备一个具备任意内核读写能力的驱动，放到 `drivers\RTCore64.sys`。**没有驱动就别开这个选项**，程序会直接跳过。

**Q：内核诊断里显示「无 PPL 正样本」**

说明当前不是管理员权限。读取 `lsass.exe` 这类受保护进程需要管理员，普通权限下拿不到样本，内核兜底会自动放弃（不会乱写，安全）。

**Q：支持 Windows 10 吗？**

支持 1809 及以上。已在 Windows 11 Build 26100 实测通过。

---

## 系统要求

| 项目 | 要求 |
|---|---|
| 系统 | Windows 10 1809+ / Windows 11，64 位 |
| 运行时 | .NET 8 Desktop Runtime（用自包含版本则不需要） |
| 权限 | 管理员（扫描可不需要） |

---

## 技术原理

想了解实现细节可以看这几处：

**五阶段流程**（`Core/CleanupEngine.cs`）

```
扫描 → 禁用服务 → 停止服务/卸载驱动 → 终止进程 → 删除文件 → 复核
```

不同按钮只是选择执行其中几个阶段。

**进程终止分级降级**（`Core/ProcessKiller.cs`）

从小到大依次尝试，失败才降级：

| 级别 | 手段 | 能杀什么 |
|---|---|---|
| T0 | `TerminateProcess` | 普通进程 |
| T1 | `OpenProcess(ALL_ACCESS)` 再终止 | 权限受限的进程 |
| T2 | `NtTerminateProcess` | 绕过部分用户态钩子 |
| T3 | 挂起全部线程后终止 | 有线程守护的进程 |
| T4 | BYOVD 清 `_EPROCESS.Protection` 后回到 T0 | PPL 保护进程 |

**EPROCESS 字段定位**（`Core/KernelBridge.cs`）

内核路径需要知道进程结构体里字段的偏移，而微软每个 Windows 版本都会改变这个偏移。本工具不维护版本对照表，而是在运行时从内存特征推导：

- 系统进程 PID 恒为 4 → 定位 `UniqueProcessId`
- 活动进程链表是双向链表，可自校验 → 定位 `ActiveProcessLinks`
- 受保护进程（lsass/csrss）与普通进程的保护字节不同 → 矩阵比对定位 `Protection`

任一步无法唯一确定就放弃，**宁可内核兜底不可用，也不拿猜测的偏移去写内核**（写错就是蓝屏）。

**防误删**（`Core/FileCleaner.cs`）

删除前逐项校验路径特征、内容特征、目录层级，任一项不过就跳过并记录原因。

---

## 从源码构建（开发向）

```cmd
build.cmd          :: 仅编译
deploy.cmd         :: 编译并收集产物到 dist
```

构建产物输出到 `%LOCALAPPDATA%\AceCleaner\build`，**不在项目目录内**——这样即使项目放在 OneDrive 同步目录里，也不会把几十兆的中间文件同步上去。

```
src/
├── AceCleaner/          # GUI（WinForms）
│   ├── Core/            # 扫描、终止、清理、内核桥接
│   ├── Native/          # P/Invoke 声明
│   └── MainForm.cs      # 主窗口
└── AceCleaner.Cli/      # 命令行版
tools/
├── shot/                # 界面截图工具
└── mklnk/               # 快捷方式生成工具
```

---

## 许可证

[MIT License](LICENSE) —— 可以自由使用、修改、分发，包括商业用途，保留版权声明即可。

软件按「现状」提供，不附带任何担保。使用本工具造成的任何后果（包括但不限于文件丢失、游戏账号受限）由使用者自行承担。

---

## 免责

本工具用于清理自己电脑上的软件残留。请仅在你拥有管理权限的设备上使用。

在游戏运行期间干预反作弊可能导致游戏异常退出或账号风险，请自行判断使用时机。
