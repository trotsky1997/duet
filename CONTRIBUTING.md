# Contributing to Duet

The desktop app has one WPF project, [desktop/src/Duet.csproj](desktop/src/Duet.csproj). Keep both languages on the same execution path. Use the desktop build script from a Windows x64 checkout with the .NET 10 SDK.

```powershell
Set-Location .\desktop
.\build.ps1
.\verify.ps1
```

## Verification

| Command | What runs | Extra requirements |
| --- | --- | --- |
| `.\verify.ps1` | Loads both WPF windows, embedded samples and catalogs. Checks matching keys, formatting, fallback and pause commands. | None beyond the desktop build |
| `.\verify.ps1 -Speech` | Feeds seven prerecorded phrases per locale to continuous speech recognition. Checks order, timing, confidence and pause intent. | Windows speech recognition for English (US) and Chinese (Simplified) |
| `.\verify.ps1 -Office` | Uses native Excel and PowerPoint workers on fresh copies. Checks the pause after two edits, untouched rows, May profit, growth and font size. | Installed desktop Excel and PowerPoint on an interactive Windows session |

Combine the switches to run all six checks. They write reports under the system temp directory without using Codex or a live microphone. The Office test issues a local status request during the pause. The filmed revenue question uses Codex separately.

## Translation changes

1. Edit the matching files under [Locales](desktop/src/Locales). Use the existing `Desktop`, `Panel`, `Core` or `Logic` prefix. Keep keys and placeholder indices consistent.
2. Bind visible XAML text with `{DynamicResource Desktop.Welcome}` or call `I18n.T("Core.Verified", count)` in C#. Pass variables separately. Preserve filenames and quoted user input.
3. Keep action IDs, COM identifiers and protocol fields stable. Monthly sample headers and shape names must match the [bundled documents](desktop/samples). Update the [speech inputs](desktop/recording) if you change the demo commands.
4. Run both locales with `--lang en-US` and `--lang zh-CN`. Check the main and classic panels at their minimum widths.

## Before submitting

Describe the observed behavior, your change and the checks you ran. For window automation changes, include what happens if the user interrupts in the middle of an action. Share a minimal synthetic document when reporting document issues. Keep raw recordings, screenshots with account details, credentials and local build outputs out of commits.
