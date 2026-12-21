# 参与屏幕翻译

可以从一条看不懂的译文开始。请用自编短句或项目示例描述当时的场景。即使不懂外语，只要说明哪里让你犹豫、接下来想做什么，就能帮助我们定位问题。

## 反馈问题

1. 写明使用的版本、Windows 版本和显示缩放比例。游戏和视频还可以注明窗口模式、字幕语言、停留时间和大致位置。
2. 写下复现步骤、预期和实际结果。遇到漏译时，请指出原文有没有变、背景是否一直在动，以及译文有没有短暂出现。
3. 如果愿意提供例句，请用虚构文本替换私人内容。无需贴全屏截图、录屏或完整日志。涉及未经许可的读屏、内容泄露等风险，请按[安全报告说明](SECURITY.md)处理。

## 修改代码

从 `main` 新建分支，尽量让一次改动只解决一个用户问题。修复缺陷时，优先补一个能复现它的测试。涉及识别、翻译或覆盖层时，尽量分开验证各个步骤，便于判断误差来自哪里。

在 Windows x64 上安装 .NET 10 SDK，从仓库根目录运行以下命令即可检查当前窗口程序、文字保护规则和字幕时序。三组测试使用合成输入和仓库内的[测试例句](docs/testing/TRANSLATION-INPUTS.md)，无需翻译模型。

```powershell
dotnet build .\src\ScreenTranslate.WindowLab -c Release -warnaserror
dotnet run --project .\tests\TextPolicyChecks -c Release
dotnet run --project .\tests\SubtitleChecks -c Release
dotnet run --project .\tests\StrokeChecks -c Release
```

[Windows 检查流程](.github/workflows/ci.yml)会编译应用和测试项目，运行上述三组测试。要验证真实识别质量、窗口点击穿透、系统缩放和速度，请先按[构建说明](docs/BUILD.md)准备本地运行组件，再参照[验收用例](docs/testing/ACCEPTANCE.md)用合成画面或可以公开的材料复测。测试登录或付款暂停时请用模拟页面。

## 提交前

- 检查 `git diff --cached`，确保没有混入本机路径、凭据、原始屏幕内容、模型权重或运行组件。临时产物放在 `artifacts/`。
- 新增依赖、素材或测试语料时，请注明来源和使用条件。涉及采集范围、存储或网络的变化，请写清何时触发、如何停止以及哪些内容会保留。
- 在合并请求中说明实际验证过的系统、步骤和结果。没有条件验证的部分请直接标明。
