# PcUptimeTelegramTracker

**English** | [Türkçe](README.tr.md)

A lightweight Windows Service that tracks how long your PC stays on, asleep and actually in use, then reports to a Telegram bot — including which apps used the most CPU. You can also ask the bot for a report at any time.

## Example message

```
💻 Önceki Oturum Özeti
🕐 16.12.2026 20:20:00 → 17.12.2026 00:07:05
⏱️ Toplam: 3 sa 47 dk 5 sn
🟢 Uyanık: 3 sa 30 dk
   🧑‍💻 Başında: 2 sa 50 dk
   🔒 Kilitli: 40 dk
🌙 Uykuda: 17 dk 5 sn

🔥 En çok kaynak tüketen uygulamalar:
1. League of Legends — 2 sa 3 dk açık (ort. CPU %11,5)
2. League Client — 2 sa 23 dk açık (ort. CPU %9,7)
3. Spotify — 3 sa 25 dk açık (ort. CPU %2,5)
```

(Telegram messages are in Turkish — see [A note on language](#a-note-on-language).)

## Features

- **Accurate uptime tracking**, even with Windows Fast Startup enabled (uses `Kernel-Boot` Event ID 27 and `User32` Event ID 1074 instead of the unreliable `EventLog` 6005/6006 pair).
- **Awake / asleep / at-the-PC split**: awake time is further divided into "at the PC" (logged in and unlocked) and "locked". Windows doesn't log lock/unlock by default, so the service records those moments itself.
- **Per-session Telegram summary**, sent automatically on the next startup after a shutdown/restart (no reliance on catching the shutdown moment itself, which is unreliable due to how little time Windows gives a service to act during shutdown).
- **Top 5 resource-heavy apps** per session: ranked by CPU time, shown with how long each app was open and its average CPU usage while open. Background services and Windows components are filtered out; helper processes can be hidden or merged into their app.
- **On-demand bot commands** — see [Bot commands](#bot-commands).
- **Weekly summary report** with a daily breakdown.
- **Fast Startup–aware**: also reacts to a live boot event, since Fast Startup can resume the service's existing process from hibernation instead of actually restarting it.
- **Event-driven, low overhead** — subscribes to the Windows Event Log via `EventLogWatcher`; process sampling runs once a minute.
- **Resilient**: Telegram sends are retried (the network is often not up yet right after boot), the bot reconnects after sleep, and the service auto-restarts on crash.
- Local SQLite storage — no external database server required.

## Bot commands

| Command | Reply |
|---|---|
| `/simdi` | The current session so far |
| `/bugun` | Today's summary (including the current session) |
| `/hafta` | Last 7 days, with a daily breakdown |
| `/yardim` | Command list |

Only the chat configured as `ChatId` gets answers — anyone else who finds the bot gets nothing. Commands sent while the PC was off are skipped, so you never get a stale reply.

## How it works

1. On startup, the service reads the Windows Event Log to reconstruct the previous session's timeline (start, end, awake/asleep stretches) — even if the service itself wasn't running during part of that session — and sends its summary.
2. A live `EventLogWatcher` subscription tracks boots, sleep and resume going forward. With Fast Startup, shutting down and starting up resumes this same process instead of restarting it, so a live boot event also triggers the "report the previous session" check.
3. **At-the-PC time**: the service opts in to session-change notifications (lock, unlock, logon, logoff) and stores them. At startup it also records the current state — a delayed-start service misses the initial logon, so that moment is taken from the `Winlogon` 7001 event. "At the PC" is the overlap of awake time and logged-in-and-unlocked time.
4. **App usage**: every 60 seconds it samples processes running in the user's session (excluding Windows components) and accumulates, per process name, CPU time and the number of minutes the app was open. CPU time is summed across cores, so it can exceed wall-clock time — that's why the message shows open time instead, plus the average CPU share while open.
5. **Bot**: long-polls Telegram (`getUpdates`) — no webhook or open port needed.
6. **Hourly**: checks whether the weekly report is due (it is only marked as sent once it actually got through) and deletes data older than 14 days.

## Requirements

- Windows 10/11
- [.NET 10 SDK](https://dotnet.microsoft.com/) (to build/publish)
- A Telegram bot (see setup below)

## Setup

### 1. Create a Telegram bot

1. Open Telegram and message [@BotFather](https://t.me/BotFather).
2. Send `/newbot` and follow the prompts to choose a name and username.
3. BotFather will give you a **Bot Token** — save it.
4. Send any message to your new bot, then visit:
   `https://api.telegram.org/bot<YOUR_TOKEN>/getUpdates`
   and find your **Chat ID** in the response (`"chat":{"id": ...}`).

### 2. Configure the app

Create `PcUptimeTelegramTracker.Worker/appsettings.Local.json` (this file is git-ignored, so your token never gets committed):

```json
{
  "Telegram": {
    "BotToken": "your-bot-token-here",
    "ChatId": "your-chat-id-here"
  }
}
```

**Never put the token in `appsettings.json`** — that file is committed.

### 3. Install as a Windows Service

Run the included script from an **Administrator** PowerShell prompt:

```powershell
.\install-service.ps1
```

It stops and removes any existing install first (a running service locks its files), publishes the project in Release mode to `C:\Services\PcUptimeTelegramTracker`, copies your local config there, registers the service with delayed auto-start and automatic restart on crash, and starts it. Re-run it after every code change.

Alternatively, do it manually:

```powershell
dotnet publish PcUptimeTelegramTracker.Worker -c Release -r win-x64 --self-contained false -o C:\Services\PcUptimeTelegramTracker

# copy appsettings.Local.json into C:\Services\PcUptimeTelegramTracker manually

sc.exe create PcUptimeTelegramTracker binPath= "C:\Services\PcUptimeTelegramTracker\PcUptimeTelegramTracker.Worker.exe" start= delayed-auto
sc.exe failure PcUptimeTelegramTracker reset= 86400 actions= restart/60000/restart/120000/restart/300000
Start-Service PcUptimeTelegramTracker
```

### Uninstalling

```powershell
Stop-Service PcUptimeTelegramTracker
sc.exe delete PcUptimeTelegramTracker
```

## Customizing the app list

The `AppFilter` section of `appsettings.json` controls the top-apps list:

```json
"AppFilter": {
  "ExcludedProcesses": [ "msedgewebview2", "crashpad_handler" ],
  "Groups": {
    "League Client": [ "LeagueClient", "LeagueClientUx", "LeagueClientUxRender" ]
  }
}
```

- **`ExcludedProcesses`**: process names (without `.exe`, case-insensitive) never shown.
- **`Groups`**: shows several processes as one app — e.g. a client and its UI helper processes. CPU time is summed; open time is the longest member's.

Both are applied when a report is built, so changes also affect data that was already collected. Editing the deployed copy in `C:\Services\PcUptimeTelegramTracker` takes effect without a restart, but the next install overwrites it — change the repo copy too.

## Data

Everything is stored locally in `C:\ProgramData\PcUptimeTelegramTracker\`:

- `usage.db` (SQLite): sessions, per-app usage and lock/unlock events. Data older than 14 days is deleted automatically.
- `state.json`: which session was last reported and when the last weekly report was sent.

## Troubleshooting

If a Telegram message doesn't arrive, check the service's own logs (only warnings and errors are logged):

1. Open **Event Viewer** → **Windows Logs** → **Application**, filtered by source `PcUptimeTelegramTracker`.
2. Also check **Windows Logs** → **System**, filtered to source `Service Control Manager`, to see whether Windows actually started/stopped the service.

Or via PowerShell:

```powershell
Get-WinEvent -FilterHashtable @{LogName='Application'; ProviderName='PcUptimeTelegramTracker'; StartTime=(Get-Date).AddDays(-1)} | Select-Object TimeCreated, Id, LevelDisplayName, Message | Format-List
```

Expected, harmless warnings:

- **Right after boot or wake from sleep**: a failed send or a timed-out bot request while the network comes up. Both are retried automatically.
- **Repeated bot errors (HTTP 409)**: another copy of the app (e.g. a debug run) is polling with the same bot token. Only one instance per token can receive commands.

## Tech stack

- .NET 10 Worker Service
- [Telegram.Bot](https://github.com/TelegramBots/Telegram.Bot)
- Microsoft.Data.Sqlite
- Windows Event Log (`System.Diagnostics.Eventing.Reader`) and WTS session APIs

## A note on language

This project was built for personal use, so **log output, Telegram messages and bot commands are in Turkish**. Code, comments, and commit messages are kept in English for readability.

## License

Personal project — no license specified yet.
