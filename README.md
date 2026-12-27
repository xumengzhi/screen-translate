# Screen Translate · 屏幕翻译

**我们想给没有中文版的游戏、视频、网页和软件加一个「中文开关」。**

一句对白只停留两秒，来不及截图查词。我们希望你按一次快捷键，中文就出现在原文的位置。剧情继续播放，字幕跟着更新。切到网页查攻略，同一个快捷键也能翻译正文和菜单，原来的按钮照样能点。

**Windows x64 实验版 08**　·　英语、日语 → 简体中文　·　本机识别与翻译　·　目前仅提供源码

| 原画面 | 开启翻译 |
| :---: | :---: |
| ![列车驶过海湾，上方显示日文字幕「もうすぐ電車が来ます。」](docs/images/harbor-ja.png) | ![同一帧画面，原字幕位置显示「火车马上就要到了。」](docs/images/harbor-zh.png) |
| もうすぐ電車が来ます。 | 火车马上就要到了。 |

*同一帧港口列车测试动画。程序从画面中识别日文，右图是本机模型的实际译文。*

[从源码构建](docs/BUILD.md) · [试用指南](docs/testing/MOTION-LAB.md) · [逐字对白实测](docs/benchmarks/2026-12-27-dialogue.md) · [前文对照](docs/benchmarks/2026-12-26-context.md) · [开发者入口](#开发者从哪里开始) · [反馈问题](https://github.com/xumengzhi/screen-translate/issues/new/choose)

## 按下翻译键之后

启动程序，切到想看的窗口，按 <kbd>Ctrl</kbd> + <kbd>Shift</kbd> + <kbd>F9</kbd> 开启持续翻译。再按一次停止。每个窗口分别记住自己的开关。

- **看对白**　游戏里逐字打出 “Meet me at the” 时，程序会稍等一下。等下一行 “station before sunset.” 出现，再整句显示「日落前在车站见吧。」。两句独立对白分别更新，迟到的上一句只进回看。程序识别画面中的文字，不做语音转写。
- **读页面**　滚动或翻页后，等画面稳定下来再识别。鼠标可以穿过译文，直接点原来的按钮。程序会尽量保留代码、网址和快捷键。
- **切换窗口**　切去查攻略时，游戏上的译文先隐藏。切回游戏后自动恢复识别。想补看漏掉的台词，可以在控制窗展开「回看刚才的字幕」。

**字幕只停两秒，来得及读吗？** 在 [08 版的一次本机动画测试](docs/benchmarks/2026-12-27-dialogue.md)中，首次显示中文用了约 1.96 秒。随后三句各停留两秒，译文分别在 0.77、0.75 和 0.62 秒后出现，留给读者一秒多。真实游戏、浏览器视频和不同配置电脑上的表现还有待验证。

动态画面优先识别对比度高的横排英文和含假名的日文，最多同时处理两行。两行位置接近且语句明显相连时会尝试合并。打字很慢、停顿过长或句中出现句号时，仍可能提前翻译。复杂特效、纯汉字日文和短暂出现的字幕仍可能漏译。独占全屏或受保护的画面可能读不到。

## 怎样才算翻得好

即使你完全不懂原文，也应该能从中文里听出角色的语气，看懂一个按钮会做什么。我们的目标是让程序自己识别语言、结合场景选词，让第一次使用的人也能直接读懂。

**同一句 “It's by the bank.”，说的是河岸还是银行？** 在 08 版的[字幕动画实测](docs/benchmarks/2026-12-27-dialogue.md)里，上一句问「船停在哪儿」，屏幕显示「它在河岸边。」。换成问「在取款机附近把车停在哪儿」，屏幕显示「它在银行旁边。」。

这项尝试仅用于紧接在英文问题之后、出现在原位置的部分短回答。程序只参考上一句原文，不翻查回看记录，也不额外调用模型。日文暂时逐句翻译，试验中加入前文有时会把回答翻成问句。[看 22 组对照和误译](docs/benchmarks/2026-12-26-context.md)

**“别扔地图”和“先别扔地图”差一个字，玩家的决定可能就不同。** 对「まだ地図を捨てないで！」这类请求，程序会提醒模型保留“暂时”的意思。对照中仍有把“关灯”译成“关电”的例子。[看 20 句日文实测和评分方法](docs/benchmarks/2026-12-27-japanese.md)

| 场景 | 旧版普通提示 | 07 对白提示实测 |
| --- | --- | --- |
| 同伴提议一起休息「ここで少し休もう。」 | 在这里稍作休息。 | 我们在这里休息一会儿吧。 |
| 朋友约你碰面 “Meet me at the station.” | 在车站见我。 | 在车站见吧。 |
| 朋友叫住你「ちょっと待ってよ。」 | 请稍等一下。 | 等一下啊。 |

两栏都来自同一个本机模型。程序按内容选择提示，每句只翻译一次。像「等到雨停」这样的条件一旦译反就会误导玩家，因此对部分条件句、短指令和含数字的文字保留普通译法。模型仍可能误解省略的主语和语气。[查看对照中的反例](docs/benchmarks/2026-12-26-natural.md) · [译文验收标准](docs/testing/ACCEPTANCE.md)

## 想自己试试

目前没有现成的安装包。完整试译需要在 Windows x64 上[从源码构建](docs/BUILD.md)，单独准备约 1.2 GB 的模型和识别组件。准备好后，识别和翻译都在本机完成，无需云端 API 密钥。

<details>
<summary><strong>展开构建命令</strong>（PowerShell 7.2+、.NET 10 SDK、7-Zip）</summary>

在仓库根目录运行。第二条命令会下载依赖，已有离线副本可改用[离线导入](docs/BUILD.md#导入离线副本)。

```powershell
dotnet build .\src\ScreenTranslate.WindowLab -c Release -warnaserror
.\tools\prepare-window-runtime.ps1 -Download
.\tools\publish-dialogue.ps1 -WindowLab
```

按[构建指南第 3 步](docs/BUILD.md#3-生成和验证本机-zip)校验并解压 `artifacts` 下的 ZIP，启动 `ScreenTranslate.WindowLab.exe`。

</details>

第一次建议点 **试译动态字幕**，让列车窗口保持在前台。前 20 秒看英日对白逐字出现，随后看两句对白分别更新、同一句话更换时间和地点。第 60 秒开始留意 “bank” 的两种意思。整段 80 秒循环一次。再点 **试译静态页面**，直接点击翻译后的「下一页」。

> [!IMPORTANT]
> **请先用可以公开的内容试用。** 程序只读取已开启翻译的前台窗口，读不到时不会改抓整屏。每个窗口最多在内存里保留 128 条字幕，停止翻译或关窗后清空。登录和支付页面的自动暂停可能漏判，打开私聊、输入密码或付款前请主动停止。涉及隐私问题请按[安全说明](SECURITY.md)私下报告。

## 开发者从哪里开始

[![Windows 构建与测试](https://github.com/xumengzhi/screen-translate/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/xumengzhi/screen-translate/actions/workflows/ci.yml)

当前入口是 [WindowLab](src/ScreenTranslate.WindowLab)（C# / WPF）。程序读取当前窗口，用 Tesseract 找出文字和位置，再通过本机的 llama.cpp 调用 Hy-MT2 1.8B 量化模型。结果返回时，程序会核对原来的字是否还在，避免把旧译文贴到新画面上。

| 想解决的问题 | 从这里读代码 | 如何复测 |
| --- | --- | --- |
| 背景在动时，为什么漏掉一行字幕？ | [字幕识别](src/ScreenTranslate.WindowLab/MotionOcr.cs) | [英日文画面测试](tests/MotionOcrChecks) |
| 一句话被拆成两行，怎样决定要不要合并？ | [折行判断](src/ScreenTranslate.WindowLab/CaptionWrap.cs) | [英日正反例](tests/StrokeChecks/WrapChecks.cs) |
| 下行换句时，上行也闪了一下？ | [分行跟踪](src/ScreenTranslate.WindowLab/CaptionTracker.cs) · [画面更新](src/ScreenTranslate.WindowLab/MotionReader.cs) | [字形与双行测试](tests/StrokeChecks) |
| 上一句话会影响哪些回答？ | [问答筛选](src/ScreenTranslate.WindowLab/TextPolicy.cs) · [上下文绑定](src/ScreenTranslate.WindowLab/CaptionTracker.cs) | [场景隔离](tests/StrokeChecks/DialogueContextChecks.cs) · [模型对照](tests/WindowChecks/ContextChecks.cs) |
| 迟到的译文去了哪里，为什么回看里多了一条？ | [字幕记录](src/ScreenTranslate.Prototype/SubtitleSession.cs) | [字幕时序测试](tests/SubtitleChecks) |
| 字认对了，为什么台词还是不像人说的话？ | [本机翻译](src/ScreenTranslate.DialogueLab/LocalTranslator.cs) | [对照语料](docs/testing/TRANSLATION-INPUTS.md) · [模型实测](docs/benchmarks/2026-12-16-hymt2.md) |

在 Windows x64 上安装 .NET 10 SDK 后，可以先在仓库根目录运行下面两条命令。第一条检查笔画变化和双行跟踪，第二条单独播放原文动画。两者都无需模型，也不会生成译文。

```powershell
dotnet run --project .\tests\StrokeChecks -c Release
dotnet run --project .\src\ScreenTranslate.WindowLab -c Release -- --motion --showcase
```

下一步优先验证真实游戏和播放器里的双行字幕、低配置电脑上的流畅度，以及上下文对译文的帮助。即使不会写代码，也欢迎用自编台词告诉我们，哪句话让你读完还得猜。

[贡献指南](CONTRIBUTING.md) · [产品原则](PRODUCT.md) · [路线图](ROADMAP.md) · [需求规格](docs/requirements/SRS.md) · [本机模型选型](docs/decisions/0001-local-translation.md)

<details>
<summary>早期原型和试验记录</summary>

[英文快照](docs/testing/ENGLISH-PREVIEW.md) · [双语识别 01](docs/testing/BILINGUAL-TRIAL.md) · [对白翻译 02](docs/testing/DIALOGUE-LAB.md) · [窗口翻译 03](docs/testing/WINDOW-LAB.md) · [动态字幕 04](docs/benchmarks/2026-12-21-motion.md) · [双行字幕 05](docs/benchmarks/2026-12-25-dual.md)

</details>

项目原创代码采用 [MIT 许可证](LICENSE)。模型、运行库和 OCR 组件各自的许可见[第三方说明](THIRD_PARTY_NOTICES.md)。
