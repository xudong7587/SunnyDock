# SunnyDock 独立图标主题包

在已安装 SunnyDock 的 Windows 账户中运行主题包，程序会自动定位当前用户的应用和主题库，无需管理员权限。

- **加入主题库** 保留当前外观。之后可在「设置 → 图标 → 本机主题」选择主题，点击「应用整套」。
- **安装并应用** 适用于 SunnyDock 1.1.22 及以上版本。主题包会请求 SunnyDock 加载刚安装的主题。

重复安装会复用相同的主题并补回缺失的图标。若已有同名主题且内容不同，安装程序会保存带编号的副本。若已有同名图标文件且内容校验失败，程序会停止安装并保留原文件。

## 从工作室导出

在 Windows x64 上使用 Windows PowerShell 5.1 和 .NET Framework 4.8，在仓库根目录运行以下命令。将主题名和输出文件名换成要分发的主题。

```powershell
$out = Join-Path $env:TEMP 'SunnyDock-Soft-Glass-x64.exe'
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\theme-pack\Build.ps1 -ThemeName '柔光玻璃' -Output $out -SkipReleaseTools
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\theme-pack\Test.ps1 -Package $out
```

默认从 `%LOCALAPPDATA%\SunnyDock` 读取工作室中保存的主题。可用 `-Profile` 指定其他数据目录。`-SkipReleaseTools` 排除数据目录下 `release-work` 中的临时测试程序。

安装包只包含主题名称、风格与布局提示词、图标的匹配规则和标题，以及选定的 PNG。构建时会将程序路径转换为文件名或 Windows 应用 ID，校验图片摘要，拒绝携带文本或 EXIF 数据的 PNG。发布前请人工核对这些公开字段和所选图片的内容与分发授权。工作室原始文件和构建成品应保留在仓库外。

构建会调用成品的 `/test` 校验内嵌资源，输出文件大小与 SHA-256。`Test.ps1` 会执行并加载指定文件，仅用于测试可信的本地构建。测试在临时目录使用模拟客户端，覆盖版本识别、损坏文件、重复安装、同名冲突、配置保留和应用请求。
