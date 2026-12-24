# Xiaomi Pad 6S Pro v1.9.3.2

## English

**Full Windows 11 ARM64 installer and update for Xiaomi Pad 6S Pro 12.4 (sheng), 8 / 12 / 16 GB.**

#### Changes since v1.9.3.1

- Correct the CPU name to `Qualcomm(R) Snapdragon(TM) 8 Gen 2` and the manufacturer to `Qualcomm` in SMBIOS.
- Correct the ACPI PPTT description of the shared Cortex-A510 L2 and the L3 shared by all eight cores. The cache totals are 576 KiB L1, 3456 KiB L2 and 8 MiB L3. CI checks the topology and the CPU identification in the firmware images.
- Retain the 3.19 GHz CPU performance rating, DDR information and 128 MiB GPU reservation. Actual CPU speed varies with load. Driver versions are unchanged. This release omits the temporary EL and TPM probes. It does not enable TPM 2.0 or Hyper-V.

#### Updating on the tablet

Back up your data and boot image and have a recovery computer available. Extract the entire ZIP, then run `Update-OnTablet.bat` as administrator from the `SharkyWoA-sheng` folder. Verify the RAM size, select **Y** for UEFI and reboot after the update to apply the CPU changes. Selecting **N** leaves the current firmware in place.

The updater attempts to enable Windows test signing and trusts this fork’s `ZnCl2-Juenfy` test certificate in the machine’s Trusted Root and Trusted Publishers stores. Xiaomi, Qualcomm and the upstream project have not signed this package. The certificate is unchanged since v1.9.3.1.

The CPU identification and cache changes were checked on a 12 GB tablet. The complete installer has not been device-tested. **The 8 GB and 16 GB variants remain untested on hardware.** Firmware updates carry boot and sleep risks.

## 中文

**小米平板 6S Pro 12.4（sheng）Windows 11 ARM64 完整安装及更新包，适用于 8、12、16 GB 机型。**

#### 相比 v1.9.3.1 的变化

- 修正 SMBIOS 中的处理器名称为 `Qualcomm(R) Snapdragon(TM) 8 Gen 2`，厂商为 `Qualcomm`。
- 修正 ACPI PPTT 中 Cortex-A510 的二级缓存共享关系和八核共享的三级缓存。缓存总量为 L1 576 KiB、L2 3456 KiB、L3 8 MiB。构建时会检查缓存拓扑和固件内的 CPU 标识。
- 保留 3.19 GHz 标称频率反馈、DDR 信息和 128 MiB 显存预留，实际频率随负载变化。驱动版本不变。本版不含开发期间临时加入的执行级别和 TPM 检测，未启用 TPM 2.0 或 Hyper-V。

#### 平板端升级

请先备份数据和启动镜像，准备好可用于恢复的另一台电脑。完整解压 ZIP，在 `SharkyWoA-sheng` 文件夹内以管理员身份运行 `Update-OnTablet.bat`。要应用 CPU 信息修正，请核对内存容量，在 UEFI 更新提示处选择 **Y**，完成后重启。选 **N** 会保留当前固件。

更新程序会尝试启用 Windows 测试签名，并将本分支的 `ZnCl2-Juenfy` 测试证书加入本机受信任的根证书和发布者。沿用 v1.9.3.1 的证书。小米、高通及上游项目均未签署此包。

CPU 标识和缓存信息已在 12 GB 平板上核对。本次完整安装包尚未上机安装验证，**8 GB 和 16 GB 版仍未实机测试**。更新固件有启动或休眠异常风险。
