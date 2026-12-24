适用于小米平板 6S Pro 12.4（sheng）的 Windows 11 ARM64 完整安装与更新包，包含 **8 GB、12 GB、16 GB** 三套 UEFI。请下载下方的 `SharkyWoA-sheng-installer-v1.9.3.zip`。GitHub 自动生成的源码压缩包不包含完整驱动。

#### 本版改动

- **录音**　QcomAudio 2.4.24.0 修正双麦克风的 SoundWire ADC 与通道映射，修复 AudioReach 将时间戳当作 PCM 数据偏移的问题。已在 12 GB 设备的 Windows 录音机中确认电音、杂音问题得到解决。
- **显卡**　Adreno 740 2.19.14.0 支持两种预留地址。8 GB 版使用独立地址，12 GB 和 16 GB 版沿用原地址。三款固件在引导 Windows 时尝试预留 128 MiB，成功后 Windows 可用内存会相应减少。驱动校验 ACPI 表和内存范围后向 DXGI 报告这部分专用显存。预留失败或校验不通过时继续使用共享内存。应用仍使用共享内存，预留不带来性能提升。
- **图形计算**　集成 Adreno OpenCL，补齐 ARM64X 和 x86 WOW64 加载器支持，改进 GPU fence 同步。部分应用的稳定性仍需验证。
- **硬件信息**　更新 ACPI 和 SMBIOS，读取 SMEM 中的 DDR 厂商、类型和频率计划。检测到四通道时写入通道记录。驱动通过 PnP 属性提供 GPU 和内存信息，仓库增加了 Windows 只读检查工具。
- **快捷键和更新**　合入 [上游 PR #57](https://github.com/SharkyWoA/SharkyWoA-sheng/pull/57)，支持配置电源键与音量键组合，改进证书检查。

#### 验证范围与已知限制

- 12 GB 设备已用前一版配套驱动验证 Windows 和 DXGI 显示 128 MiB。8 GB 和 16 GB 已做构建和模拟测试，尚未上机验证。新版完整安装包未逐机实测。
- 驱动固定上报 8448 MT/s 的等效值，依据 4224 MHz 的时钟计划上限推算。该值不反映实时频率，也不会改变内存时钟。CPU-Z ARM64 1.06 可能显示 1056 MHz 或部分空栏。
- Windows 的 CPU 基准速度仍可能显示 2.92 GHz。本版未启用实验性 CPPC 或 CPU 超频。

#### 安装前请读

本分支使用 **ZnCl2-Juenfy 独立测试证书，非上游签名**。更新脚本会将证书导入本机信任存储。请先核对校验值，确认接受测试签名和固件风险，再继续安装。

- 证书名称为 `ZnCl2-Juenfy Sheng Test Signing 2026`，DER SHA-256 为 `babc3e2d89e24f388fd27737cdf7feee9678e32e1513cdee90fef2a8445196bc`。
- 平板端升级请完整解压后运行 `Update-OnTablet.bat`。若要启用新的 DDR 信息与显存预留，需同时更新匹配内存容量的 UEFI。仅更新显卡驱动无法创建预留区。
- 更新前请备份重要数据、原启动镜像和旧驱动，准备外部恢复工具。更新驱动或刷入固件可能黑屏或无法启动。
