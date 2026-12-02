# 内核兜底驱动存放目录

AceCleaner 在需要清除 PPL 保护（`KernelProcessTools.ClearProtection`）时，
会从这里加载一个具备任意内核读写原语的驱动。

默认约定路径：

```
drivers/RTCore64.sys        # 服务名 AceCleanerByovd，临时注册 → 用完即删
```

## 要求

驱动必须是 **已签名** 的 `.sys`，且暴露以下任一原语：

| 原语 | 说明 |
|---|---|
| 任意内核读 | 给定内核虚拟地址，返回 N 字节 |
| 任意内核写 | 给定内核虚拟地址，写入 N 字节 |

`RtcCore64Memory` 已按 `RTCore64.sys` 的 IOCTL 协议实现：
- 读 `0x80002048`
- 写 `0x8000204C`
- 请求包 `0x48` 字节：`{u64 Unknown; u64 Address; u32 Size; u32 Pad; u8 Data[0x30]}`

若使用其他驱动，只需新写一个 `IKernelMemory` 实现并在 `CleanupEngine.RunKernelFallback` 中替换即可，其余逻辑（EPROCESS 遍历、保护位清除）无需改动。

## 加载条件

- Windows 需允许加载该驱动：`bcdedit /set testsigning on`（自签驱动），
  或使用仍在微软允许列表内的签名驱动。
- Win11 22H2+ 默认开启内存完整性（HVCI），易受攻击驱动黑名单会直接拒载，
  此时 `ByovdLoader.Load` 返回 `StartService 失败 err=577`，属于预期行为。

## 没有驱动时会不会影响主功能

不会。T0~T3（禁用服务 → 停驱动 → 终止进程 → 删除文件）在
ACE 未运行或进程非 PPL 的情况下已能完成全部清理，
只有进程处于 `PPL-Full` 且拒绝终止时才需要本目录的驱动。
