# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## What this is

A .NET 8 Windows Forms **system-tray app** (no main window) that displays the current user's Claude Code usage quota as a tray ring icon, a floating widget, and popups. It is Windows-only (`net8.0-windows`, WinForms) and is a single project — there is no `.sln`.

## Build & run

```bash
cd ClaudeQuotaTracker          # project dir, one level below repo root
dotnet run                     # build + launch
dotnet build                   # compile only
```

Built exe: `ClaudeQuotaTracker\bin\Debug\net8.0-windows\ClaudeQuotaTracker.exe`

There are **no tests** and no lint config. A single-instance mutex (`Program.cs`) means a second launch just shows a message box and exits — kill the running process first when re-running: `Stop-Process -Name ClaudeQuotaTracker -Force`.

## Authentication — important

The app does **not** use a Claude API key or a claude.ai session cookie. It reads the OAuth access token that Claude Code stores at `%USERPROFILE%\.claude\.credentials.json` (`claudeAiOauth.accessToken`) and calls `GET https://api.anthropic.com/api/oauth/usage` with `Authorization: Bearer <token>` and `anthropic-beta: oauth-2025-04-20`. The token is re-read on every fetch because Claude Code rotates it. A 401 means the token expired (user must run any Claude Code command to refresh).

> The `README.md` is **stale**: it describes a session-key/organization-id flow from claude.ai cookies that the code no longer uses. Trust `QuotaService.cs`, not the README, for auth behavior.

## Architecture

Manual dependency injection in `Program.cs` wires four services into `MainTrayForm`, which orchestrates everything. All services have interfaces (`IQuotaService`, etc.).

**Two usage windows** drive the whole UI: `five_hour` (session) and `seven_day` (weekly), each a `utilization` percent (0–100) plus a reset time. The tray ring shows the 5-hour percent; the floating widget shows both.

### Services (`Services/`)
- **QuotaService** — the API client and the trickiest file. Owns rate-limit resilience: a `SemaphoreSlim` serializes concurrent fetches (timer tick / popup click / test button); a 10s `MinFetchInterval` throttle; and one escalating backoff (60s → 10m, doubling, via `EscalateBackoff`) **shared by 429 and 401** so the app never hammers the API. It **deliberately ignores `Retry-After: 0`** (the server sends it bogusly) and also **caps a real `Retry-After` at 10m** so a bogus 1-hour value can't freeze the UI long after the token is fine. A `_lastGoodData` cache keeps showing real numbers through transient failures. **401 sets `_authErrorMessage`**: it still backs off (an expired token only refreshes when the user runs a Claude Code command, and retrying every tick is what escalates the server into 429s), but during that window it keeps showing the "token expired" message instead of the stale cached numbers, so the user knows to act. Success clears the backoff and the auth message.
- **DatabaseService** — SQLite (`Microsoft.Data.Sqlite`) at `%APPDATA%\ClaudeQuotaTracker\quota_data.db`. One `QuotaData` row per refresh; prunes rows older than 30 days on init. Timestamps stored as UTC ISO-8601 (`"o"`), converted to local on read.
- **SettingsService** — JSON at `%APPDATA%\ClaudeQuotaTracker\settings.json`. Validates `RefreshIntervalSeconds` (30–600) and `QuotaWarningThreshold` (50–95).
- **WindowsStartupService** — auto-start via `HKCU\...\Run` registry key, using `Environment.ProcessPath` (not `Assembly.Location`).
- **LogService** — static thread-safe file logger, `%APPDATA%\ClaudeQuotaTracker\logs\app-yyyyMMdd.log`, 7-day retention. Logging never throws.

### Forms (`Forms/`)
- **MainTrayForm** — the orchestrator: tray `NotifyIcon` + context menu, the refresh `Timer`, threshold-warning notifications (once per crossing), procedurally-drawn ring icon (`CreateRingIcon`), and seeding the UI from the last DB row on startup. Owns the floating widget and popup lifetimes.
- **FloatingWidgetForm** — borderless always-on-top widget drawn as a **per-pixel-alpha layered window** (`WS_EX_LAYERED`/`UpdateLayeredWindow`) so edges are clean on any background; draggable, position persisted to settings.
- **PopupForm**, **SettingsForm**, **HistoryForm** — status detail, configuration, 7-day history.

### Models (`Models/`)
- **QuotaData** — the persisted shape plus **live-only fields** (`FiveHourPercent`, `FiveHourResetAt`, `WeeklyResetAt`) that are *not* SQLite columns. `IsError` is `Model == "error"`. Note the repurposed columns: `TokensUsed`/`QuotaLimit` store the weekly percent as basis points / a fixed 10000 base, not real token counts. On startup `FiveHourPercent` is recovered from the `Notes` string via regex since it isn't a column.
- **OauthUsageResponse** — maps the `five_hour`/`seven_day` API JSON.
- **AppSettings** — widget position uses `int.MinValue`/`-1` as "unset" sentinels (real coords can be negative on multi-monitor).

### UI (`UI/`)
- **Theme** — shared dark palette + cached `Font` instances (never dispose them) + helpers. `UsageColor(percent)`: green <70, orange 70–84, red ≥85.
- **RingGauge** — reusable circular gauge control used by the popup.

## Conventions & gotchas
- WinForms with `async`/`await`: continuations resume on the UI thread, so UI updates after `await` are safe (the code relies on this instead of `Invoke`).
- User-facing strings are mostly **Vietnamese**; keep that voice when editing UI text.
- GDI icon handles are managed carefully — `CreateRingIcon` calls `DestroyIcon` on the raw handle and clones the `Icon`; `SetTrayIcon` uses `Dispose` (not `DestroyIcon`) on the old icon to avoid double-freeing.
- Data lives under `%APPDATA%\ClaudeQuotaTracker\` (settings, db, logs). To reset state, delete files there.
