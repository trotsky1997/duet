# Duet for Windows · English demo

Run the shared desktop app with the English locale to use the US dollar sample. The English and Chinese interfaces use the same executable and scheduler. The set of recognized local phrases varies by language.

## Run the sample

Run these commands from the `desktop` directory. Use Windows x64 with the .NET 10 SDK, desktop Office and an authenticated Codex CLI. For voice input and output, install Windows English (United States) speech components. Office uses its own display language.

```powershell
.\build.ps1
.\Duet.exe --lang en-US --demo
```

1. Say “Open the income statement.”
2. Say “Calculate the profit for each month.”
3. Interrupt after the first row with “Hold on a second.”
4. While paused, ask “How much did revenue grow from April to May?” Revenue went from $1,600,000 to $1,800,000, an increase of $200,000 or 12.5%.
5. Say “Only calculate May’s profit.” The workbook should show $700,000 and a margin of 38.9%. Changes already committed before the interruption remain.
6. Say “Add the May numbers to the deck.”
7. Say “Make the growth rate bigger.”

The workbook and presentation under [samples/en-US](../samples/en-US) provide the headers and named shapes needed for the local commands. The read-only question sends a text summary to Codex. A paused task remains paused while the question is answered.

## Record a new take

This starts native application windows, plays the seven synthetic speech inputs through a constrained Windows recognizer and calls Codex for the question. Run it on a local desktop with the sample files. Keep the capture directory private since raw frames can contain account details and file paths.

```powershell
$take = Join-Path $env:TEMP ("Duet-take-" + [guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Path $take | Out-Null
Copy-Item -LiteralPath .\recording\en-US\caller -Destination $take -Recurse
& .\Duet.exe --lang en-US --studio-take $take | Out-Null
Get-Content -LiteralPath (Join-Path $take 'events.jsonl') -Tail 5
```

A verified run writes an end event, window frames, recorded speech, and copies of both documents. Recognition and response timing depend on the machine. The [published edit](../../media/Duet-Live-US.mp4) omits idle time and crops private UI areas.
