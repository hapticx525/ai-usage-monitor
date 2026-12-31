# AI Usage Monitor

A small Windows 11 app that shows how much of your Claude Code and Codex plan limits you have used.

![The card, with sample numbers](docs/card.png)

The mini bar sits in an empty part of your taskbar:

![Mini bar](docs/bar-full.png) ![Smaller mini bar](docs/bar-small.png)

- 5-hour and weekly limits, with the time until each one resets
- A white line on each bar shows how much of the time has passed, so you can see if you are using it too fast
- The mini bar never sits on your app icons: it shrinks, moves or hides when space is short
- Keep the card on the desktop, behind your windows, or on top of everything
- Light: about 60 MB of memory and almost no CPU between checks, on the PC it was made on
- One small `.exe`, nothing else to install

> Unofficial. Not made, endorsed or supported by Anthropic or OpenAI.

## What you need

- Windows 11
- [Claude Code](https://code.claude.com/docs/en/setup) installed with the native installer and signed in (`claude auth login`), on a paid Claude plan
- The Codex app or CLI, signed in

You can use only one of the two. The other will show "not found".

## Install

1. Download the zip from [Releases](../../releases/latest) and unzip it into a folder you will keep.
2. Open `UsageMonitor.exe`. Windows may warn you, because the app is not code-signed. If you prefer, [build it yourself](#build-it-yourself).
3. To open it with Windows, right-click the mini bar or tray icon and tick **Start with Windows**.

## Use

| To do this | Do this |
|---|---|
| Open or close the card | `Ctrl+Alt+U`, click the mini bar or tray icon, or open the app again |
| Move the card | Drag it |
| Choose where the card stays | Right-click it: **Card on the desktop only** or **Card on top of everything** |
| Update now | Click ↻ on the card (at most once a minute) |
| Turn the mini bar off, or quit | Right-click the card, mini bar or tray icon |

On the desktop layer, opening the card brings it to the front for about 10 seconds, then it goes back behind your windows.

## Where the numbers come from

The app asks the official programs already on your PC. It does not read your passwords, tokens or cookies, and it sends nothing to the author.

| | How | How often |
|---|---|---|
| Claude | `claude -p "/usage"` | every 5 minutes, or every 20 if your PC is slow to answer |
| Codex | `account/rateLimits/read` from [`codex app-server`](https://developers.openai.com/codex/app-server) | every 3 minutes |

A check is skipped when you have not used Claude or Codex on this PC since the last one. It looks only at the dates of their history files, never inside them. Use on other devices shows up within about an hour, or when you click ↻. Nothing is checked while you are away from the PC.

**Does it use up my limits?** `/usage` reports 0 tokens. If a check ever reports a cost, the app stops checking Claude until you restart it.

**Can it get my account banned?** I can't promise anything on behalf of Anthropic or OpenAI. The app avoids the risky things, such as copying tokens or calling private web addresses, and it checks slowly. Please read their terms and decide for yourself.

**Why does Claude take minutes to load?** Claude reads all your local history before it answers. With many gigabytes of history that takes a few minutes. The last numbers stay on screen until then.

## Known limits

- Tested on one Windows 11 PC, at 100% display scale, with a dark taskbar.
- The mini bar shows on the main screen only.
- The numbers are read from Claude's text output, so a future Claude Code update could break that part.

## Build it yourself

Uses the C# compiler that comes with Windows. Nothing to download.

```powershell
powershell -ExecutionPolicy Bypass -File src\build.ps1
```

`UsageMonitor.exe --test` runs the tests and writes `test-result.txt`.

## License

[MIT](LICENSE)
