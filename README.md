# Screen Translate · 屏幕翻译

**在 Windows 窗口里直接读中文。** 切到想看的窗口，按一次 **Ctrl + Shift + F9**，英文和日文会在原文位置换成简体中文。再按一次恢复。识别和翻译都在本机完成。

[从源码构建](docs/BUILD.md) · [试用步骤](docs/testing/MOTION-LAB.md) · [实测记录](docs/benchmarks/2026-12-21-motion.md) · [反馈问题](CONTRIBUTING.md)

![港口列车动画中，原本在画面上方的日文字幕被译为“火车马上就要到了。”](docs/benchmarks/2026-12-21-motion.png)

*图中是独立测试窗口的画面和真实翻译覆盖层。日文原句为「もうすぐ電車が来ます。」。背景中的列车一直在移动。*

## 现在可以试什么

- **看字幕**　画面持续变化时寻找横排字幕。字还在，译文就留在原位。字幕换句或消失时收起旧译文。同一句跳到别处时，尝试复用已有结果。
- **看页面**　画面稳定后逐行翻译。纯色区域尝试匹配背景，鼠标可穿过覆盖层。识别为网址、代码和快捷键的内容尽量保留。
- **切窗口**　各窗口独立记住开关。切回控制窗可回看上一个已启用窗口的字幕。停止翻译或关闭对应窗口后清空记录。

这是 **Windows x64 的早期实验版 04**。仓库发布源码、界面素材和测试，不提供安装器、模型权重或打包好的运行时。已在合成画面和独立 WPF 动画窗口上验证，真实游戏、浏览器视频、独占全屏和受保护画面仍可能无法读取。对白可能生硬或误译，尤其是短句、讽刺和专有名词。

## 本地运行

在 Windows x64 上安装 .NET 10 SDK、PowerShell 7.2+ 和 7-Zip。进入仓库根目录，在 PowerShell 中运行下列命令。第二步会从上游下载约 1.2 GB 的依赖，已有离线副本时可按[构建指南](docs/BUILD.md)导入。

```powershell
dotnet build .\src\ScreenTranslate.WindowLab -c Release -warnaserror
.\tools\prepare-window-runtime.ps1 -Download
.\tools\publish-dialogue.ps1 -WindowLab
```

按[校验与解压步骤](docs/BUILD.md#3-生成和验证本机-zip)核对 `artifacts` 下的 ZIP，解压后启动 `ScreenTranslate.WindowLab.exe`。点击 **试译动态字幕**，让港口列车示例保持在前台。模型首次载入需要一点时间。也可点 **试译静态页面** 体验翻页和模拟登录暂停。

只想看测试动画时，完成第一步后运行 `dotnet run --project .\src\ScreenTranslate.WindowLab -c Release --no-build -- --motion`。单独播放动画不会加载识别器或翻译模型。

## 隐私和使用边界

程序只读取已开启翻译的前台窗口客户区。读不到画面时不会自动改抓整屏。OCR 使用 Tesseract，本机 Hy-MT2 量化模型通过仅监听回环地址的 llama.cpp 运行。字幕历史在内存里按窗口保留，最多 128 条。工具不主动把画面或翻译记录写入文件。

**请先用可公开的内容试验。** 登录和支付暂停依赖窗口标题和识别文字，可能漏判。进入敏感页面前请主动停止翻译。隐私问题请按[安全报告说明](SECURITY.md)处理，避免提交私人截图。

## 项目导航

| 想了解 | 入口 |
| --- | --- |
| 当前窗口翻译实现 | [WindowLab](src/ScreenTranslate.WindowLab) · [识别与跟踪](src/ScreenTranslate.WindowLab/MotionReader.cs) |
| 如何判断译文够不够准确 | [验收用例](docs/testing/ACCEPTANCE.md) · [模型对照](docs/benchmarks/2026-12-16-hymt2.md) |
| 如何复测和参与贡献 | [构建与复测](docs/BUILD.md) · [贡献指南](CONTRIBUTING.md) |
| 下一步计划 | [路线图](ROADMAP.md) · [产品原则](PRODUCT.md) · [需求规格](docs/requirements/SRS.md) |
| 历史原型 | [英文快照](docs/testing/ENGLISH-PREVIEW.md) · [双语 01](docs/testing/BILINGUAL-TRIAL.md) · [对白 02](docs/testing/DIALOGUE-LAB.md) · [窗口 03](docs/testing/WINDOW-LAB.md) |

项目原创代码使用 [MIT 许可证](LICENSE)。模型、运行库和 OCR 组件沿用各自许可，详见[第三方说明](THIRD_PARTY_NOTICES.md)。
