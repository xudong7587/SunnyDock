# SunnyDock

适用于 Windows 11 x64 的桌面 Dock。支持悬停放大、窗口预览、拖动排序、托盘、时钟、日历和自定义开始菜单。

**[下载安装程序](https://github.com/xudong7587/SunnyDock/releases/latest/download/SunnyDock-Setup-x64.exe)** · [校验值](release/SHA256SUMS.txt) · [图标使用说明](icons/LICENSE.txt)

## 安装与恢复

1. 在 Windows 11 x64 上双击 `SunnyDock-Setup-x64.exe`，确认后安装到当前用户目录并设置登录时启动。更新前先退出旧版。安装程序未签名，请核对来源及 SHA-256。
2. 运行期间会隐藏系统任务栏，并为最大化窗口预留 Dock 区域。按 **Ctrl + Alt + F12** 或右键 Dock 选择「退出并恢复系统任务栏」。也可运行开始菜单中的「恢复 Windows 任务栏」。
3. 卸载时先退出，在 `shell:startup` 中删除 SunnyDock 快捷方式，删除 `%LOCALAPPDATA%\Programs\SunnyDock` 和 `shell:programs` 下的 SunnyDock 文件夹。个人主题与配置另存于 `%LOCALAPPDATA%\SunnyDock`，请按需保留或备份。

## 使用

- 右键 Dock 进入设置，选择液态玻璃、雾面玻璃或极光玻璃。开始菜单另有深色、浅色和玻璃外观。玻璃根据窗口背后的画面在本机计算，开始菜单每次打开时取景一次。
- 单击最左侧按钮打开开始菜单，拖动应用到常用分组。按住 Ctrl 在对应区域滚动可调整图标大小。
- 全新安装附带 180 张图标。不同电脑的应用标识、程序名和版本可能不同，未匹配时使用系统原图。已有配置不会自动替换。
- 本机主题工作室需要 Microsoft Edge WebView2 Runtime。使用在线绘图须自行配置 API 密钥和可用模型，生成会向服务商发送提示词和相关图片，可能产生费用。配额组件依赖另外安装的 CW 工具。

## 构建

使用 Windows 11 x64、.NET Framework 4.8 和 Windows PowerShell 5.1，在仓库根目录运行 `powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\package.ps1`。编译后安装包位于 `release`。构建过程会校验 WebView2 SDK 1.0.2792.45 的三份运行库。图标是独立数据，程序可在没有这套图标的情况下运行。

## 版权

Copyright © 2026 xudong7587。程序源码和安装器代码按 [GPL-3.0-only](LICENSE) 发布。发布修改版须遵守 GPL 的许可和对应源码提供义务。完整代码见 [SunnyDock 仓库](https://github.com/xudong7587/SunnyDock)。

图标包单独授权，仅许可随 SunnyDock 个人使用，未经授权不得另行打包分发或销售。第三方商标、标志和作品的权利归各自权利人，本项目与相关品牌无隶属关系。微软 WebView2 和玻璃效果的第三方许可与声明见 [webview2](src/webview2/) 和 [appearance](src/studio-web/appearance/)。
