# Changelog

All notable changes to **SchedulerTzy** will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

## [0.2.0] - 2026-11-24

### Added
- **One-Click Playlist Creation & 24/7 Loop Scheduling (`ChannelStudioService`, `Studio/Index.razor`, `Studio/ChannelEditor.razor`):** Added optional initial YouTube playlist/video URL and `Loop playlist 24/7` controls directly in the Create Channel workflow so creators go straight from channel creation to live `ON AIR` broadcast without manual intermediate steps. Added an `Import & Play Now (24/7)` button and studio entry CTAs on the Watch page.
- **Workspace `agy-review` Skill (`.agents/skills/agy-review/SKILL.md`):** Imported the Antigravity adversarial review skill into the repository's `.agents/skills/` directory.
- **Production Error Handler & Database Protection Keys (`Error.razor`, `ApplicationDbContext`):** Added a dedicated `/Error` route (`Error.razor`) and Entity Framework migration `AddDataProtectionKeysAndVideoOwnership` persisting ASP.NET Core Data Protection keys and per-creator `VideoItem.OwnerId` ownership in PostgreSQL.

### Changed
- **Playlist Parser & YouTube Ingestion (`YouTubeUrlParser`, `YouTubeImportService`):** Added support for all YouTube playlist prefixes (beyond `PL*`), friendly guidance for private `WL`/`LL` lists, `FallbackVideoId` handling, whitespace-delimited URL parsing, and YouTube Atom XML feed fallback when HTML scraping encounters transient issues.
- **Schedule Engine & Multi-Timezone EPG (`BroadcastScheduleEngine`, `TvGuideReadRepository`, `Guide.razor`):** Rotated `DaysOfWeekMask` cleanly across midnight spillover boundaries, filled 24/7 loop remainders without dead-air gaps, expanded EPG reads to include adjacent-day spillover across channel time zones, projected segments accurately into the station reference clock window, removed short-slot minimum-width stacking, and switched `Jump to Now` to circuit-safe smooth scrolling (`site-ui.js`).
- **YouTube Player Interop & Creator Permissions (`tv-player.js`, `TvPlayerScreen.razor`, `Home.razor`, `SingleSlotValidator`):** Queued pre-ready player commands and volume/mute state, removed failed API script tags to allow retries, handled unmuted autoplay fallback, synced `Esc` fullscreen exits, allowed channel owners to watch their own private channels, and permitted `1–86,400s` slot durations (covering Shorts and full-day streams).

### Fixed
- **Auth Password Show/Hide Toggle (`site-ui.js`, `Login.razor`, `Register.razor`, `NavBar.razor`, `Routes.razor`):** Replaced inline `<script>` tags skipped by Blazor Enhanced Navigation with global delegated listeners in `site-ui.js` and explicit `data-enhance="false"` attributes so Show/Hide password visibility toggling and custom validation messages work reliably across all navigation paths.
- **Security Hardening & Concurrency Safety (`Program.cs`, `AccountEndpoints.cs`, `DatabaseInitializer.cs`, `ChannelStudioService`):** Added PostgreSQL advisory startup locking (`pg_advisory_lock`), `ForwardedHeadersOptions`, gated HTTPS redirection, `IAntiforgery` validation on `/account/logout`, `auth` rate limiting and account lockout, safe fixed auth error codes, and wrapped transactional channel/schedule writes inside `IDbContextFactory` execution strategies (`CreateExecutionStrategy()`) with day-bit overlap subtraction.

## [0.1.0] - 2026-11-24

### Added
- **Live Wall-Clock TV Tuner (`/`, `/watch/{Slug?}`):** Embedded YouTube IFrame broadcast player that computes exact live seek offsets from each channel's IANA timezone clock, periodically corrects playback drift, transitions automatically between scheduled programs, and renders an SMPTE color-bar Off-Air standby screen with live countdowns when unscheduled.
- **24-Hour Cable TV Guide (`/guide`):** Dapper-powered multi-channel Electronic Program Guide displaying daily/weekday/weekend lineups across public networks with a live current-time marker and one-click tune-in.
- **Keyless YouTube Playlist & Video Ingestion:** Server-side `YoutubeExplode` importer with Redis/distributed caching supporting full YouTube playlists and individual video URLs without requiring a YouTube API key.
- **Network Creator Studio (`/studio` & `/studio/channels/{Id}`):** Authenticated channel manager with FluentValidation forms, native modal channel creation, sequential playlist block auto-scheduling, custom single-slot scheduling, and overlap conflict handling.
- **Creator Authentication (`/account/login`, `/account/register`):** ASP.NET Core Identity cookie sign-in and registration backed by PostgreSQL.
- **Pre-Seeded Demo Networks:** Automatic database migration and seeding for `CH 101` (*Blender Open Cinema*, 24/7 continuous films) and `CH 102` (*Retro Tech & Space*, including a scheduled `04:00–04:30` Off-Air maintenance window).
- **Local Orchestration, Observability & Deployment:** `.NET Aspire 13.6.5` AppHost (PostgreSQL + Redis + Aspire Dashboard), Serilog + OpenTelemetry instrumentation, Tailwind CSS v4.3.5 Standalone CLI + `LumexUI 2.4.0` MSBuild pipeline, and a multi-stage `.NET 10` `Dockerfile`.
