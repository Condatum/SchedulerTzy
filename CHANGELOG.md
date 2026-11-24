# Changelog

All notable changes to **SchedulerTzy** will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

## [0.1.0] - 2026-11-24

### Added
- **Live Wall-Clock TV Tuner (`/`, `/watch/{Slug?}`):** Embedded YouTube IFrame broadcast player that computes exact live seek offsets from each channel's IANA timezone clock, periodically corrects playback drift, transitions automatically between scheduled programs, and renders an SMPTE color-bar Off-Air standby screen with live countdowns when unscheduled.
- **24-Hour Cable TV Guide (`/guide`):** Dapper-powered multi-channel Electronic Program Guide displaying daily/weekday/weekend lineups across public networks with a live current-time marker and one-click tune-in.
- **Keyless YouTube Playlist & Video Ingestion:** Server-side `YoutubeExplode` importer with Redis/distributed caching supporting full YouTube playlists and individual video URLs without requiring a YouTube API key.
- **Network Creator Studio (`/studio` & `/studio/channels/{Id}`):** Authenticated channel manager with FluentValidation forms, native modal channel creation, sequential playlist block auto-scheduling, custom single-slot scheduling, and overlap conflict handling.
- **Creator Authentication (`/account/login`, `/account/register`):** ASP.NET Core Identity cookie sign-in and registration backed by PostgreSQL.
- **Pre-Seeded Demo Networks:** Automatic database migration and seeding for `CH 101` (*Blender Open Cinema*, 24/7 continuous films) and `CH 102` (*Retro Tech & Space*, including a scheduled `04:00–04:30` Off-Air maintenance window).
- **Local Orchestration, Observability & Deployment:** `.NET Aspire 13.6.5` AppHost (PostgreSQL + Redis + Aspire Dashboard), Serilog + OpenTelemetry instrumentation, Tailwind CSS v4.3.5 Standalone CLI + `LumexUI 2.4.0` MSBuild pipeline, and a multi-stage `.NET 10` `Dockerfile`.
