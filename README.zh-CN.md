<p align="center">
  <a href="README.md">English</a>　·　<strong>简体中文</strong>
</p>

<p align="center">
  <a href="media/Duet-Showcase-ZH.mp4"><img src="media/Duet-Cover.png" width="860" alt="Duet · 随时插话，鼠标还是你的。你在 Word 写议程，Duet 在更新简报。"></a>
</p>

<p align="center">
  <strong>工作到一半，随时可以改主意。</strong><br>
  你继续在 Word 里写会议议程，让 Duet 去 Excel 算利润。要改哪一步，直接说。
</p>

<p align="center">
  <a href="#快速开始"><b>快速开始</b></a>　 · 　<a href="media/Duet-Live-ZH.mp4">52 秒实机演示</a>　 · 　<a href="#双工架构">双工架构</a>　 · 　<a href="CONTRIBUTING.md">参与开发</a>　 · 　<a href="LICENSE">MIT</a>
</p>

## 试着打断一次

> **你**　帮我算一下每个月的利润。<br>
> **Duet**　找到了六个月的数据……<br>
> **你**　等一下！<br>
> **Duet**　已暂停。已完成 2 个动作。

[![实机录屏中，Duet 在一月利润和利润率写完后暂停，二月对应的单元格保持空白。](media/Duet-ZH.gif)](media/Duet-Live-ZH.mp4)

**留意二月那一行。** 它一直是空的。此时你可以问“五月的收入比四月多了多少？”，再改口说“只算五月的利润”“把五月的结果写进简报”。Duet 会保留已经算好的一月，只补上五月，再把 **70 万元利润** 和 **12.5% 的收入环比增长** 写进 PowerPoint。

## 快速开始

使用 Windows x64，安装 [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)。月报示例需要桌面版 Excel 和 PowerPoint。自由问答需要已经登录的 Codex CLI。可以直接打字试用本地命令，麦克风默认关闭。

```powershell
git clone --depth 1 https://github.com/trotsky1997/duet.git
Set-Location .\duet\desktop
.\build.ps1
.\Duet.exe --lang zh-CN --demo
```

先说“打开收支明细”，再试上面的对话。每次启动示例都会复制一份[配套表格和简报](desktop/samples/zh-CN)。月报快捷指令依赖模板里的表头和已命名的幻灯片对象。

| 想做什么 | 在 `desktop` 目录运行 |
| --- | --- |
| 打开主页 | `.\Duet.exe` |
| 试用英文美元样表 | `.\Duet.exe --lang en-US --demo` |
| 用经典面板控制其他窗口 | `.\Duet.exe --classic` |
| 检查中英文资源，无需安装 Office | `.\verify.ps1` |

**两种语言共用一个程序。** 在首页左下角或 **•••** 菜单选择“跟随系统”、简体中文或 English，下次启动生效。命令行的 `--lang` 只影响本次启动。Duet 不更改 Office 显示语言。语音识别和朗读使用相应的 Windows 语音组件。

## 双工架构

前台负责听你说话，后台负责把任务拆成可核验的动作。检测到语音时，Duet 会停下朗读，暂缓派发下一步。已经交给 Office 的那一次操作可能先完成。你可以继续追问，也可以用新任务替换剩下的步骤。

| 模块 | 负责什么 |
| --- | --- |
| [语音](desktop/src/Voice.cs) 与 [Codex 会话](desktop/src/Models.cs) | 识别插话，把前台对话和后台规划放在独立会话中 |
| [任务调度](desktop/src/Duplex.cs) | 暂停、恢复或替换任务，在写入前核对目标状态 |
| [Office 与资源管理器](desktop/src/OfficeDesk.cs) | 通过 Office COM 和 Windows Shell 操作 Word、Excel、PowerPoint 和文件 |
| [通用窗口控制](desktop/src/WindowTarget.cs) | 捕获目标窗口，直接向其发送受支持的操作，结果不明确时请你核对 |

<details>
<summary><b>插话之后，后台发生了什么？</b></summary>

```mermaid
sequenceDiagram
    participant U as 你
    participant C as 前台对话
    participant Q as 后台执行
    participant O as Office
    U->>C: 算一下每个月的利润
    C->>Q: 安排公式写入
    Q->>O: 写入一月数据
    O-->>Q: 回读两个单元格
    U->>C: 等一下
    C->>Q: 暂停后续写入
    U->>C: 五月比四月多了多少？
    C-->>U: 多了 20 万元，增长 12.5%
    U->>C: 只算五月
    C->>Q: 替换剩余任务
    Q->>O: 写入五月数据
```

</details>

## 控制与隐私

- **一秒内连按两次 Esc** 可请求停止。打开原生窗口时，应用可能改变焦点。部分应用会忽略后台输入。
- 月报示例中的提问和文档文字摘要会发送到 Codex。主面板默认关闭画面共享。在经典面板开启图片共享后，模型可能收到窗口截图。
- 建议先用工作副本。选择“连接当前 PowerPoint”会直接编辑原文稿。确认后的移动、重命名会实际改动文件。

## 演示与开发

| 内容 | 中文 · 人民币 | English · USD |
| --- | --- | --- |
| 动画开场与实机演示 | [完整版](media/Duet-Showcase-ZH.mp4) · [字幕](media/Duet-Showcase-ZH.zh.srt) | [Film](media/Duet-Showcase-US.mp4) · [Captions](media/Duet-Showcase-US.en.srt) |
| 原生窗口实录 | [实机版](media/Duet-Live-ZH.mp4) · [字幕](media/Duet-Live-ZH.zh.srt) | [Demo](media/Duet-Live-US.mp4) · [Captions](media/Duet-Live-US.en.srt) |

两支短片拍摄于开源前，保留了当时的预告片尾。实机部分以合成语音发出测试指令，Duet 在录制时完成语音识别和应用操作。后期缩短了空等时间，遮挡了账号与个人路径。

[月报操作](desktop/docs/zh-CN.md) · [经典面板与通用窗口控制](desktop/docs/classic.zh-CN.md) · [动画工程](film/README.md) · [翻译与测试](CONTRIBUTING.md) · [第三方说明](NOTICE.md)
