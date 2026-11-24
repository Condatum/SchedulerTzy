FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Ensure curl and CA certificates are available for EnsureTailwindCli in SchedulerTzy.Web.csproj.
RUN if ! command -v curl >/dev/null 2>&1; then \
        apt-get update \
        && apt-get install -y --no-install-recommends curl ca-certificates \
        && rm -rf /var/lib/apt/lists/*; \
    fi

ENV DOTNET_RUNNING_IN_CONTAINER=true

COPY Directory.Build.props ./
COPY SchedulerTzy.sln ./
COPY src/SchedulerTzy.ServiceDefaults/SchedulerTzy.ServiceDefaults.csproj src/SchedulerTzy.ServiceDefaults/
COPY src/SchedulerTzy.Web/SchedulerTzy.Web.csproj src/SchedulerTzy.Web/
COPY src/SchedulerTzy.AppHost/SchedulerTzy.AppHost.csproj src/SchedulerTzy.AppHost/
COPY tests/SchedulerTzy.Tests/SchedulerTzy.Tests.csproj tests/SchedulerTzy.Tests/

RUN dotnet restore src/SchedulerTzy.Web/SchedulerTzy.Web.csproj

COPY src/ src/

RUN dotnet publish src/SchedulerTzy.Web/SchedulerTzy.Web.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app

COPY --from=build /app/publish .

ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080

USER $APP_UID
ENTRYPOINT ["dotnet", "SchedulerTzy.Web.dll"]
