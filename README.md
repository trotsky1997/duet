<p align="center">
  <strong>English</strong>　·　<a href="README.zh-CN.md">简体中文</a>
</p>

<p align="center">
  <a href="media/Duet-Showcase-US.mp4"><img src="media/Duet-Cover-US.png" width="860" alt="Duet — Jump in anytime. Your mouse stays yours. A user drafts an agenda while Duet updates a slide."></a>
</p>

<p align="center">
  <strong>A Windows desktop assistant you can interrupt mid-task.</strong><br>
  Keep typing in Word while Duet works in Excel. Change the plan before it finishes.
</p>

<p align="center">
  <a href="#quick-start"><b>Quick start</b></a>　 · 　<a href="media/Duet-Live-US.mp4">Live demo · 52s</a>　 · 　<a href="#how-it-works">Architecture</a>　 · 　<a href="CONTRIBUTING.md">Contribute</a>　 · 　<a href="LICENSE">MIT</a>
</p>

## Try interrupting it

> **You**　Calculate the profit for each month.<br>
> **Duet**　I found six months of data. I’ll…<br>
> **You**　Hold on a second.<br>
> **Duet**　Paused. I’ve made two changes so far.

[![Actual Excel and Duet windows. January's profit and margin appear, then Duet pauses before February.](media/Duet-US.gif)](media/Duet-Live-US.mp4)

**Watch the February row.** It stays empty. While the spreadsheet is paused, ask how much revenue grew from April to May. Then say “Only calculate May’s profit” and “Add the May numbers to the deck.” Duet keeps January’s two cells, writes the May formulas and puts **$700,000 profit** and **12.5% revenue growth** in PowerPoint.

## Quick start

Use **Windows x64** with the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). The monthly review needs desktop Excel and PowerPoint. Sign in to the Codex CLI for the conversational question. You can type the local commands without a microphone.

```powershell
git clone --depth 1 https://github.com/trotsky1997/duet.git
Set-Location .\duet\desktop
.\build.ps1
.\Duet.exe --lang en-US --demo
```

Start with **“Open the income statement.”** Then try the interruption above. Each demo starts from fresh copies of the [sample files](desktop/samples/en-US). The monthly commands expect the sample column labels and named slide objects.

| To do this | Run from `desktop` |
| --- | --- |
| Open the home screen | `.\Duet.exe` |
| Try the Chinese sample | `.\Duet.exe --lang zh-CN --demo` |
| Use the classic panel for an app window | `.\Duet.exe --classic` |
| Verify both languages without Office | `.\verify.ps1` |

**One executable, two languages.** Choose **Language** on the home screen or in the **•••** menu. System, English and 简体中文 take effect next launch. `--lang` overrides just one run. Duet leaves Office’s display language alone. Voice input and spoken replies use installed Windows speech components.

## How it works

Duet runs the conversation and the work queue independently. Local commands and model plans share the same executor. When speech starts, Duet cuts off its own voice and holds the next write while it listens. An Office call already in flight can finish. A new task replaces pending work and keeps completed edits.

| Component | Responsibility |
| --- | --- |
| [Speech](desktop/src/Voice.cs) and [Codex sessions](desktop/src/Models.cs) | Detect speech, handle questions and plan work in separate sessions. |
| [Scheduler](desktop/src/Duplex.cs) | Pause, replace or resume a task. Check the target again before committing a change. |
| [Office and Explorer](desktop/src/OfficeDesk.cs) | Work with Word, Excel, PowerPoint and files through Office COM and Windows Shell. |
| [Window control](desktop/src/WindowTarget.cs) | Capture the selected window and send supported actions directly to it. Ask for review when the result is uncertain. |

<details>
<summary><b>What happens when you change your mind?</b></summary>

```mermaid
sequenceDiagram
    participant You
    participant Chat
    participant Queue
    participant Office
    You->>Chat: Calculate every month
    Chat->>Queue: Schedule formulas
    Queue->>Office: Write January
    Office-->>Queue: Read back two cells
    You->>Chat: Hold on
    Chat->>Queue: Pause further writes
    You->>Chat: How much did revenue grow?
    Chat-->>You: $200,000, or 12.5%
    You->>Chat: Only calculate May
    Chat->>Queue: Replace pending actions
    Queue->>Office: Write May
```

</details>

## Control and privacy

- **Double-tap Esc** within one second to request a stop. Opening a native window can change focus. Some apps ignore background input.
- The sample sends questions and a document summary to Codex. The main panel starts with screen sharing off. Enabling image sharing in the classic panel can send window captures to the model.
- Prefer working copies. Attaching to an existing PowerPoint presentation edits it directly. Confirmed file moves and renames affect real files.

## Demos and development

| Recording | English · USD | 简体中文 · 人民币 |
| --- | --- | --- |
| Animated intro + live demo | [Film](media/Duet-Showcase-US.mp4) · [Captions](media/Duet-Showcase-US.en.srt) | [完整版](media/Duet-Showcase-ZH.mp4) · [字幕](media/Duet-Showcase-ZH.zh.srt) |
| Native window recording | [Demo](media/Duet-Live-US.mp4) · [Captions](media/Duet-Live-US.en.srt) | [实机版](media/Duet-Live-ZH.mp4) · [字幕](media/Duet-Live-ZH.zh.srt) |

The pre-release films use synthetic test speech. Duet recognized the audio and operated real applications. Idle time was shortened and private window details were hidden. The intro is animated, and the original end cards predate this release.

[Recording guide](desktop/docs/en-US.md) · [Remotion project](film/README.md) · [Tests and translations](CONTRIBUTING.md) · [Third-party notices](NOTICE.md)
