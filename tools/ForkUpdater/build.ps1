# 平板端 WOA 更新检查器

该程序只读取 `wt-5783/SharkyWoA-sheng` 的最新正式版，使用 Windows 当前登录用户的权限。通过启动目录快捷方式传入 `/auto`，登录 20 秒后开始检查，随后每 6 小时一次。网络失败后 30 分钟重试。直接打开程序或双击托盘图标可以立即检查。

选择“24 小时后提醒”会暂停本版本的自动提示 24 小时。选择“立即更新”后，程序下载并验证安装包，再请求 Windows 管理员授权，调用 `Update-OnTablet.bat -SkipUefi -NoReboot -NonInteractive`。只有返回码为 0 时才记录安装成功。新驱动可能需要手动重启 Windows 才能生效。日志和状态位于 `%LOCALAPPDATA%\SharkyWoAUpdater`。

首版使用预先核实的 ZIP 哈希，可复用 `C:\WinShengUpdate` 中的本地安装包。后续版本验证本仓库对 `.zip.sha256` 的 RSA 签名、ZIP 的 SHA-256 和驱动证书指纹。更换发布密钥时，需要单独更新检查器中的公钥和证书指纹。程序不会自动替换自身。

在安装 .NET 8 SDK 的 Windows 上使用 `./build.ps1 -Test` 运行测试并构建独立的 ARM64 WinUI 3 程序。部署时复制完整的 `bin/publish` 目录，保留已有的版本记录和提醒设置。测试不安装驱动。退出托盘程序并移除当前用户启动目录中的 WOA 更新快捷方式即可停止自动检查。
# This updater has no WebView. Exclude the SDK's unused x64 native loaders on ARM64.
if ($Arch -eq 'arm64') {
    foreach ($relative in 'runtimes/win-x64/native/WebView2Loader.dll','Microsoft.Web.WebView2.Core.dll') {
        $path = Join-Path $OutputDir $relative
        if (Test-Path -LiteralPath $path) {
            $bytes = [IO.File]::ReadAllBytes($path)
            if ([BitConverter]::ToUInt16($bytes, [BitConverter]::ToInt32($bytes,60)+4) -eq 0x8664) {
                Remove-Item -LiteralPath $path
            }
        }
    }
}
