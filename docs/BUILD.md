# 从源码构建 Windows 对白语境实验版 08

在 Windows x64 上从仓库根目录执行以下命令。只想看界面或检查源码时，完成第 1 步即可。需要本地识别和翻译时，再准备依赖并生成本机试用包。

## 1. 编译应用

安装 [Windows x64 的 .NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) 和 PowerShell 7.2 或更高版本。打开 `pwsh`。首次还原可能访问 NuGet。`dotnet --list-sdks` 应能列出 `10.0.x`。只安装桌面运行时无法编译。

```powershell
dotnet --list-sdks
dotnet build .\src\ScreenTranslate.WindowLab -c Release -warnaserror
dotnet run --project .\tests\TextPolicyChecks -c Release
dotnet run --project .\tests\SubtitleChecks -c Release
dotnet run --project .\tests\StrokeChecks -c Release
```

以上命令不需要下载翻译模型。运行 `dotnet run --project .\src\ScreenTranslate.WindowLab -c Release --no-build -- --motion --showcase` 可以单独播放 80 秒英日字幕原画面。只看英文问答时，把 `--showcase` 换成 `--context-cues`。要检查换行前停顿 1.8 秒的逐字对白，用 `--slow-typing-cues`。

还可以换成 `--typewriter-cues`、`--wrap-cues`、`--dual-cues`、`--fast-cues`，分别查看普通逐字对白、长句折行、两句独立对白和快速切句。只传 `--motion` 可看单行字幕移位。以上模式只播放测试素材，完整试译见第 4 步。

## 2. 准备模型与识别器

本地试用包需要约 1.2 GB 的上游依赖。建议为缓存、临时文件、ZIP 和解压目录预留 6 GB 空间，另计 .NET SDK。以下两种方式选一种即可。应用自身不调用准备脚本。

### 联网准备

需有 `curl.exe` 和 [7-Zip](https://www.7-zip.org/)。只在愿意下载依赖时传入 `-Download`。

```powershell
.\tools\prepare-window-runtime.ps1 -Download
```

脚本按固定版本取 [Tesseract 5.5.3](https://github.com/tesseract-ocr/tesseract/releases/tag/5.5.3)、[英日语言包](https://github.com/tesseract-ocr/tessdata_fast/tree/4.1.0)、[llama.cpp b13332 CPU](https://github.com/ggml-org/llama.cpp/releases/tag/b13332) 和 [腾讯 Hy-MT2 1.8B Q4_K_M](https://modelscope.cn/models/Tencent-Hunyuan/Hy-MT2-1.8B-GGUF)。OCR 复用 [Initialize-Ocr.ps1](../scripts/Initialize-Ocr.ps1)，先核对安装包再用 7-Zip 提取，运行一次 `--list-langs` 检查识别语言。不会运行安装器。

若 7-Zip 在其他位置，附加 `-SevenZipPath 'D:\工具\7-Zip\7z.exe'`。模型源可显式切换为 `-ModelSource HuggingFace`，使用[同一权重的仓库](https://huggingface.co/tencent/Hy-MT2-1.8B-GGUF)。两个来源按相同 SHA-256 验证，其他依赖仍由 GitHub 提供。再次运行会跳过校验通过的组件。若缓存中已有异常文件，脚本会退出并打印位置，请先检查来源并将异常项移走。

### 导入离线副本

在已完成准备的机器上，**只复制下列文件与 OCR 目录**。目录位置相对于 `artifacts\benchmarks`。不要复制其他测试产物，其中可能有画面、日志或评测内容。提供给导入命令的根目录应直接包含 `hymt2`、`hymt3` 和 `bilingual`。

```text
bilingual\ocr\                           完整的 42 个文件，含 doc 和 tessdata
hymt2\Hy-MT2-1.8B-Q4_K_M.gguf
hymt2\LICENSE.txt
hymt3\llama-b13332-bin-win-cpu-x64.zip
hymt3\LICENSE-llama.cpp-b13332.txt
```

例如移动介质上的文件是 `E:\WindowInputs\hymt2\LICENSE.txt`，就在目标机器执行以下命令。

```powershell
.\tools\prepare-window-runtime.ps1 -ImportDirectory 'E:\WindowInputs'
```

导入不下载、不运行依赖，只把校验通过的组件写入本仓库 `artifacts\benchmarks`。旧版单英语种 `artifacts\ocr` 缺少日文文件，不能代替双语目录。

### 离线检查

```powershell
.\tools\prepare-window-runtime.ps1
```

不带参数只读取并校验已有缓存。识别器的版本清单包括全部 42 个相对路径和文件散列，发布脚本还会逐一验证。两个脚本均校验模型、CPU 压缩包及两份许可。修改权重或升级组件时需同步复核两个脚本的固定值和适用许可。

## 3. 生成和验证本机 ZIP

在一次全新的构建环境中，先允许 `dotnet publish` 还原 Windows x64 自包含运行包。项目专用依赖已经在第 2 步准备好。

```powershell
.\tools\publish-dialogue.ps1 -WindowLab
```

如需完全离线打包，先在同机、同一 SDK 下联网预备 `dotnet restore .\src\ScreenTranslate.WindowLab -r win-x64 -p:SelfContained=true`，以后可用 `.\tools\publish-dialogue.ps1 -WindowLab -Offline`。断网前请确认匹配的 NuGet 运行包已经缓存。两条打包命令选一条。脚本遇到同名 ZIP 或校验文件会停止，可用 `-PackageName` 指定新名字。`-DotNetPath` 可指向已安装的 `dotnet.exe`。

运行下列命令核对本次构建的校验值，解压至新目录。打包时间、SDK 版本等可能改变 ZIP 的散列。

```powershell
$zip = '.\artifacts\ScreenTranslate-Motion-Lab-08-win-x64.zip'
$expected = ((Get-Content -LiteralPath "$zip.sha256" -Raw) -split '\s+')[0]
if ((Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash -ne $expected) {
    throw 'ZIP SHA-256 mismatch'
}
$app = '.\artifacts\Motion-Lab-08'
if (Test-Path -LiteralPath $app) { throw 'Choose a new extraction directory' }
Expand-Archive -LiteralPath $zip -DestinationPath $app
& "$app\ScreenTranslate.WindowLab.exe"
```

在解压目录启动，确保程序、`engine` 和 `ocr` 同级。开发目录的裸编译输出不含这两个运行目录。引擎启动异常时先核对解压是否完整，再检查系统上的 Microsoft Visual C++ v14 x64 运行库。

## 4. 动态字幕回归

退出其他占用 `Ctrl + Shift + F9` 的实例，也关闭第 3 步启动的主程序。使用空闲的 Windows 桌面，在同一 PowerShell 窗口执行以下命令。

```powershell
.\tests\Test-Motion.ps1 -AppDirectory $app -Typewriter
.\tests\Test-Motion.ps1 -AppDirectory $app -SlowTyping
.\tests\Test-Motion.ps1 -AppDirectory $app -ContextCues
.\tests\Test-Motion.ps1 -AppDirectory $app -Showcase
.\tests\Test-Motion.ps1 -AppDirectory $app -Wrap
.\tests\Test-Motion.ps1 -AppDirectory $app -Dual
.\tests\Test-Motion.ps1 -AppDirectory $app
.\tests\Test-Motion.ps1 -AppDirectory $app -Fast -Seconds 12
.\tests\Test-Window.ps1 -AppDirectory $app -Offscreen
.\tests\Test-Window.ps1 -AppDirectory $app -Natural
.\tests\Test-Window.ps1 -AppDirectory $app -Context
.\tests\Test-Showcase.ps1 -AppDirectory $app
```

测试脚本会构建宿主，临时链接解压目录的识别器和翻译引擎。请逐项运行，避免争用快捷键。

- `Test-Motion.ps1` 用包内程序播放合成动画，检查字幕位置、译文与回看。`-SlowTyping` 检查停顿期间有没有提前显示半句。`-ContextCues` 检查同一句 “It's by the bank.” 在谈船和取款机时能否分别译出河岸和银行。
- `Test-Motion.ps1 -Showcase` 让同一个翻译会话连续经历逐字、双人、折行和问答四段。它在第一轮结束前核对 21 个画面状态与 13 条回看，检查场景切换时有没有丢句或串用译文。
- `Test-Window.ps1 -Offscreen` 在屏幕外验证静态页面及窗口切换，无法据此判断真实鼠标点击是否穿透。
- `-Natural` 和 `-Context` 直接用合成对白调用模型，不读取屏幕。前者比较普通与口语提示，后者给同一句话分别提供两种前文，并与无前文结果对照。实验会主动提供前文，实际应用只对符合条件的英文短回答尝试参考上一句。详见[前文对照记录](benchmarks/2026-12-26-context.md)。
- `Test-Showcase.ps1` 只检查 80 秒演示的原文时间线和循环，无需识别器或模型。

只验证 OCR 时，可跳过模型加载。在仓库根目录生成合成素材，再检查四档缩放下的文字和位置。

```powershell
.\tests\New-JapaneseProbes.ps1
.\tests\New-MixedFrames.ps1
dotnet run --project .\tests\MotionOcrChecks -c Release -- "$app\ocr"
```

也可将最后一个参数换成已准备好的 `artifacts\benchmarks\bilingual\ocr`。真实游戏、视频播放器和硬件兼容性还需单独验证。

本页说明的是**本地构建**。`artifacts` 不进入源码版本库。依赖校验用于固定输入，不能替代对模型、OCR 随附动态库和其他二进制组件再分发条款的审核。
