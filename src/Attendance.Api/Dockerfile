# syntax=docker/dockerfile:1
# The Nordwin Attendance API (spec §2.8). Build from the repository root:
#   docker build -f src/Attendance.Api/Dockerfile -t nordwin-attendance-api .
# The same image runs the API and, with --migrate-only, the one-shot migration and seed step.

ARG DOTNET_VERSION=10.0

# ---- build: restore (cached on the project files alone), then publish ----
FROM mcr.microsoft.com/dotnet/sdk:${DOTNET_VERSION} AS build
WORKDIR /src

COPY global.json Directory.Build.props Directory.Packages.props ./
COPY src/Attendance.Domain/Attendance.Domain.csproj src/Attendance.Domain/
COPY src/Attendance.Shared/Attendance.Shared.csproj src/Attendance.Shared/
COPY src/Attendance.Application/Attendance.Application.csproj src/Attendance.Application/
COPY src/Attendance.Infrastructure/Attendance.Infrastructure.csproj src/Attendance.Infrastructure/
COPY src/Attendance.Api/Attendance.Api.csproj src/Attendance.Api/
RUN dotnet restore src/Attendance.Api/Attendance.Api.csproj

COPY src/ src/
RUN dotnet publish src/Attendance.Api/Attendance.Api.csproj \
        --configuration Release --no-restore --output /app/publish -p:UseAppHost=false

# ---- final: ASP.NET runtime only, running as the image's non-root "app" user ----
FROM mcr.microsoft.com/dotnet/aspnet:${DOTNET_VERSION} AS final
WORKDIR /app

# Uploads, exports and the email pickup folder live under App_Data (mount a volume there). It is the only
# path the app user may write; the published files stay owned by root and read-only to it.
RUN mkdir -p /app/App_Data && chown "$APP_UID" /app/App_Data

COPY --from=build /app/publish .

ENV ASPNETCORE_ENVIRONMENT=Production \
    ASPNETCORE_HTTP_PORTS=8080 \
    DOTNET_NOLOGO=true
EXPOSE 8080

# APP_UID (1654) is the non-root user the .NET images ship with.
USER $APP_UID

HEALTHCHECK --interval=10s --timeout=6s --start-period=30s --retries=5 \
    CMD ["dotnet", "Attendance.Api.dll", "--health-probe"]

ENTRYPOINT ["dotnet", "Attendance.Api.dll"]
