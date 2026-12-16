# Duet

**随时插话，鼠标还是你的。**

Jump in anytime. Your mouse stays yours.

Duet 是一个 Windows 双工桌面助手。前台处理对话和打断，后台通过 Office COM、Windows Shell 或窗口级自动化执行任务。你可以在 Excel 计算时喊停，追问表里的数据，再让 Duet 只把五月的结果写进 PowerPoint。

## 观看演示

| 语言 | 宣传片与实机演示 | 实机精剪 | 字幕 |
| --- | --- | --- | --- |
| English · USD | [Showcase](media/Duet-Showcase-US.mp4) | [Live](media/Duet-Live-US.mp4) | [Showcase](media/Duet-Showcase-US.en.srt) · [Live](media/Duet-Live-US.en.srt) |
| 中文 · 人民币 | [完整版](media/Duet-Showcase-ZH.mp4) | [实机版](media/Duet-Live-ZH.mp4) | [完整版](media/Duet-Showcase-ZH.zh.srt) · [实机版](media/Duet-Live-ZH.zh.srt) |

英文完整版从 00:36 进入实录。约 00:46 可以听到 “Hold on a second.”，约 01:21 可以看到幻灯片中的增长率被放大。实录使用预先合成的测试提问，语音识别、任务暂停、回答和 Office 写入在运行时完成。剪辑保留固定视角，缩短了等待，遮挡了账号和个人路径。

## 构建桌面端

在 Windows x64 上安装 .NET 10 SDK。月报示例使用本机的桌面版 Excel 和 PowerPoint，语音功能需要对应的 Windows 语音识别和朗读组件。示例问答需要已经登录且可运行的 Codex CLI。

```powershell
Set-Location .\desktop\zh-CN
.\build.ps1
.\Duet.exe --demo
```

使用英文实录版本时，把目录换成 `desktop\en-US`。运行 `Duet.exe --classic` 可打开原版面板并使用通用窗口控制。编译脚本会在各自目录生成 Windows x64 单文件程序。

- [中文说明与月报操作](desktop/zh-CN/使用说明.md)
- [English demo instructions](desktop/en-US/README.md)
- [通用窗口、Word、Excel、PowerPoint 和资源管理器](desktop/zh-CN/原版面板.md)
- [动画工程与片尾](film/README.md)

## 运行方式

两套桌面源码分别保留了中文产品版和英文实录版。英文版主要覆盖月报演示，部分高级功能及错误消息仍为中文。

| 模块 | 入口文件 | 作用 |
| --- | --- | --- |
| 对话与语音 | [Voice.cs](desktop/zh-CN/src/Voice.cs) · [Models.cs](desktop/zh-CN/src/Models.cs) | 识别语音、朗读、向 Codex 提问 |
| 任务调度 | [Duplex.cs](desktop/zh-CN/src/Duplex.cs) | 处理暂停、恢复、任务替换和执行后的回读 |
| Office 和文件夹 | [OfficeDesk.cs](desktop/zh-CN/src/OfficeDesk.cs) · [Background](desktop/zh-CN/src/Background) | 连接 Office COM 与 Windows Shell，管理工作副本 |
| 通用窗口操作 | [WindowTarget.cs](desktop/zh-CN/src/WindowTarget.cs) | 获取目标窗口画面并执行窗口级操作 |
| 英文月报 | [Monthly.cs](desktop/en-US/src/Monthly.cs) · [Take.cs](desktop/en-US/src/Take.cs) | 读取实际单元格、执行公式写入、验证打断和跨文件操作 |

语音打断会阻止后续操作，已经派发给 Office 的单次调用可能完成。打开或切换窗口时，应用可能改变前台焦点。月报示例使用预定义表头和幻灯片对象，问答会将提问和文档文字摘要送给 Codex。请使用适合该场景的文件。

仓库保留示例、合成测试输入、动画素材和最终成片。原始窗口帧、调试日志、账号配置、语音模型和构建工具不随仓库分发。
