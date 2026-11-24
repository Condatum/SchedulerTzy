# SchedulerTzy

**SchedulerTzy** is a live cable-TV-style web application that turns YouTube playlists and videos into synchronized, scheduled television channels.

## Key Capabilities

- **YouTube Playlist & Video Ingestion**: Imports playlists and individual videos via `YoutubeExplode` (no YouTube Data API key required) with URL/ID parsing (`YouTubeUrlParser`) and 6-hour distributed caching.
- **Fixed Daily & Weekly Broadcast Slots**: Assigns programs to wall-clock start times (`StartSecondOfDay`) and recurring day-of-week bitmasks (`DaysOfWeekMask`) anchored to each channel's IANA time zone, with sequential block packing and overlap detection/replacement.
- **Wall-Clock Synchronized Live TV Playback**: Computes live `NowPlaying` seek offsets and `UpNext` previews on the server (`BroadcastScheduleEngine`) and drives the YouTube IFrame Player API (`wwwroot/js/tv-player.js`) with automatic playback drift correction.
- **24-Hour Electronic Program Guide (EPG)**: Serves multi-channel schedule grids for public channels via Dapper-backed queries (`TvGuideReadRepository`).
- **Creator Studio & Identity**: Authenticated channel ownership (`ASP.NET Core Identity`), channel creation/editing, playlist importing, and slot management (`ChannelStudioService`).

## Tech Stack

- **Runtime & UI**: .NET 10 (`net10.0`), Blazor Web App (Interactive Server)
- **Styling & Components**: Tailwind CSS v4 Standalone CLI (`v4.3.5`), LumexUI (`2.4.0`), TailwindMerge.NET (`1.5.0`)
- **Database**: PostgreSQL, Entity Framework Core 10 (`Npgsql.EntityFrameworkCore.PostgreSQL`), Dapper (`2.1.100`)
- **Caching**: Redis (`Aspire.StackExchange.Redis.DistributedCaching`) with automatic `DistributedMemoryCache` fallback when `ConnectionStrings:cache` is unset
- **Authentication & Validation**: ASP.NET Core Identity, FluentValidation (`12.2.0`)
- **Observability & Orchestration**: .NET Aspire (`Aspire.AppHost.Sdk/13.6.5`), Serilog, OpenTelemetry, `/health` and `/alive` endpoints
- **YouTube Metadata**: `YoutubeExplode` (`6.6.3`)

## Solution Structure

- `src/SchedulerTzy.AppHost` — .NET Aspire AppHost provisioning PostgreSQL (`schedulerdb`), Redis (`cache`), and `SchedulerTzy.Web`
- `src/SchedulerTzy.ServiceDefaults` — Shared Serilog, OpenTelemetry, HTTP resilience, service discovery, and health-check configuration
- `src/SchedulerTzy.Web` — Blazor Server application, EF Core entities/migrations, Dapper EPG queries, broadcast scheduler, studio services, and Tailwind CSS v4 MSBuild targets
- `tests/SchedulerTzy.Tests` — xUnit unit and service tests

## Quick Start

### Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- Docker (for .NET Aspire PostgreSQL/Redis containers or containerized deployment)
- `curl` (used on Linux by `SchedulerTzy.Web.csproj` to fetch the Tailwind CSS v4 Standalone CLI during build)

### Run Locally with .NET Aspire

```bash
dotnet run --project src/SchedulerTzy.AppHost
```

Aspire launches PostgreSQL (`schedulerdb`), Redis (`cache`), and `SchedulerTzy.Web`, then prints the Aspire Dashboard URL. On first startup, `DatabaseInitializer` applies EF Core migrations and seeds two public demo channels (`101` *Blender Open Cinema* and `102` *Retro Tech & Space*).

### Run Tests

```bash
dotnet test SchedulerTzy.sln
```

### Build and Run with Docker

Build the multi-stage container image from the repository root:

```bash
docker build -t schedulertzy:latest .
```

Run the container on port `8080`, providing PostgreSQL and Redis connection strings via environment variables:

```bash
docker run --rm -p 8080:8080 \
  -e ConnectionStrings__schedulerdb="Host=<postgres-host>;Port=5432;Database=schedulertzy;Username=postgres;Password=<password>" \
  -e ConnectionStrings__cache="<redis-host>:6379" \
  schedulertzy:latest
```

- `ConnectionStrings__schedulerdb`: Required to connect to PostgreSQL; when set, `DatabaseInitializer` automatically applies pending EF Core migrations and seeds initial demo channels on startup.
- `ConnectionStrings__cache`: Optional Redis connection string for caching imported YouTube metadata; falls back to in-memory distributed caching if omitted.
- Health endpoints: `GET /health` and `GET /alive`.
