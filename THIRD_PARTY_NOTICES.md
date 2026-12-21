# 第三方组件和素材

[MIT](LICENSE) 适用于本项目原创代码。仓库不包含模型权重、OCR 语言包、运行时安装器或第三方可执行文件。准备脚本会在本机下载或导入以下组件。各项权利和分发条件以对应版本随附的许可为准。

| 用途 | 上游项目或说明 | 本地构建后的说明位置 |
| --- | --- | --- |
| 文字识别 | [Tesseract 5.5.3](https://github.com/tesseract-ocr/tesseract/releases/tag/5.5.3) 与 [tessdata_fast 4.1.0](https://github.com/tesseract-ocr/tessdata_fast/tree/4.1.0) | `ocr/OCR-SOURCES.txt`、`ocr/doc`。Windows 构建中的动态库还可能有独立许可。 |
| 模型执行 | [llama.cpp b13332](https://github.com/ggml-org/llama.cpp/releases/tag/b13332) 与随附 LLVM OpenMP | `licenses/engine` |
| 翻译模型 | [腾讯 Hy-MT2-1.8B-GGUF](https://huggingface.co/tencent/Hy-MT2-1.8B-GGUF)，本地使用未经修改的 Q4_K_M 权重 | `licenses/engine/LICENSE-Hy-MT2.txt` 和 `SOURCES.txt` |
| 桌面运行时 | [.NET 10](https://dotnet.microsoft.com/download/dotnet/10.0) 与 Windows Desktop | [说明复制脚本](tools/dotnet-notices.ps1)生成的 `licenses` 子目录 |

旧版实验涉及其他依赖，详见[英文原型组件清单](tools/translation-notices.md)与[双语模型实验](docs/benchmarks/2026-12-16-m2m.md)。实验记录不授予模型再分发许可。公开分发带依赖的二进制包之前，需要另外核对每个组件及其随附库的要求。

## 界面和测试素材

- 港口列车场景由项目内的 [WPF 矢量图形](src/ScreenTranslate.WindowLab/MotionWindow.xaml)与代码生成。文档预览取自自建测试窗口，包含真实识别和翻译结果。
- 茶屋插画 `src/ScreenTranslate.DialogueLab/Assets/teahouse.png` 是为本项目生成的 OpenAI 图像，保留来源元数据。界面使用系统提供的字体，仓库不分发字体文件。
