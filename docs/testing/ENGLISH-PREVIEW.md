# 英文快照预览版 · 历史说明

Windows x64 本地试用版 · 0.1.0-preview.1。按一次快捷键，把主显示器上的英文翻译成简体中文，显示在原文位置。鼠标可以穿过译文操作下方的窗口。

**想先看模型怎样翻译游戏对白？** 独立的[茶屋对白实验 02](../testing/DIALOGUE-LAB.md)会在本机试译六句英日对白，支持自动播放和回看，只读取内置台词。[质量、内存与日文识别实测](../benchmarks/2026-12-16-hymt2.md)说明了尚未通过的场景。下文的操作方式适用于英文预览版。

## 开始使用英文预览版

1. 把试用 ZIP 完整解压到一个新文件夹，双击其中的 `ScreenTranslate.Prototype.exe`。应用目录包含 .NET 运行时、OCR、Python 和英译中模型。
2. 切到主显示器上的英文软件或打开一张英文图片，也可以在控制窗口点击「打开英文示例」。
3. 按 **Ctrl + Shift + F9** 翻译当前画面。页面滚动或内容更新后，再按一次即可刷新。
4. 按 **Ctrl + Shift + F8** 取消正在处理的任务或清除译文。切换前台窗口、移动或调整目标窗口大小也会清除覆盖。
5. 在控制窗口查看识别行数、耗时和错误。双击通知区域图标可返回控制窗口。关闭控制窗口即退出程序并释放快捷键。

示例里的 `Apply changes` 是可以点击的按钮。让中文盖住它，再点一次，观察旁边的 `Button clicks` 计数。把光标放在 `Display name` 输入框，按翻译键后可以继续输入。

## 数据和兼容范围

程序在按下翻译键时截取一次主屏。截图在内存中交给 Tesseract，识别出的文本通过本机子进程交给 CTranslate2 和 Argos 的 OPUS-MT 模型。应用不需要账号或 API Key，不上传截图和文字，也不保存翻译历史。

本版面向 Windows 11 x64 的普通桌面窗口。手动刷新适合静态界面、图片和扫描文档。低清小字、复杂背景和混合语言会降低识别质量。长译文会缩小以容纳在可用区域内。受保护画面、独占全屏和多屏联动不在本次试用范围。若提示本地翻译引擎启动失败，请先确认已完整解压，再检查 Microsoft Visual C++ x64 运行库。[微软运行库说明](https://learn.microsoft.com/cpp/windows/latest-supported-vc-redist)

## 从源码运行

使用 Windows x64、.NET 10 SDK、7-Zip 和带 pip 的 Python。在仓库根目录运行以下 PowerShell 命令。初始化脚本准备离线组件时需要联网。

```powershell
.\scripts\Initialize-Ocr.ps1
.\tools\setup-translation.ps1
$env:SCREEN_TRANSLATE_TESSERACT = (Resolve-Path .\artifacts\ocr\tesseract.exe).Path
$env:SCREEN_TRANSLATE_DEV_ROOT = (Get-Location).Path
dotnet run --project .\src\ScreenTranslate.Prototype\ScreenTranslate.Prototype.csproj
```

已有完整的 `artifacts/ocr` 和 `artifacts/translation-runtime` 时可复用。需要指定工具位置时分别传 `-SevenZipPath` 和 `-PythonPath`。使用 `--demo` 启动参数可单独运行最初的固定译文交互演示。

## 构建试用包

以下命令专门构建英文预览版。源码目录另有独立的[英日识别与轻量翻译实验](../benchmarks/2026-12-16-m2m.md)，附复测和打包步骤。该候选有关键误译，仅供本地验证。试用方法见[实验包说明](../testing/BILINGUAL-TRIAL.md)。

```powershell
.\tools\publish.ps1 -PackageName 'ScreenTranslate-0.1.0-preview.1'
```

脚本在 `artifacts` 生成 ZIP 和 SHA-256。用 `Get-FileHash <ZIP路径> -Algorithm SHA256` 可核对文件。第三方组件说明在包内的 `licenses`、`ocr` 和 `translation-runtime` 目录。试用反馈请附 Windows 版本、显示缩放、使用场景和复现步骤。

[上线计划](../../ROADMAP.md)
