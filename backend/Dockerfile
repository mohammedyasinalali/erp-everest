# Everest API — production image.
# Build: docker build -t everest-api backend

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Restore first, so dependencies are cached until a project file changes.
COPY global.json Directory.Build.props Everest.slnx ./
COPY src/Everest.Domain/Everest.Domain.csproj src/Everest.Domain/
COPY src/Everest.Infrastructure/Everest.Infrastructure.csproj src/Everest.Infrastructure/
COPY src/Everest.Api/Everest.Api.csproj src/Everest.Api/
RUN dotnet restore src/Everest.Api/Everest.Api.csproj

COPY src/ src/
RUN dotnet publish src/Everest.Api/Everest.Api.csproj -c Release -o /app --no-restore /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app

# Uploaded files and the cookie encryption keys live on volumes mounted here.
RUN mkdir -p /data/files /data/keys && chown -R app:app /data
COPY --from=build /app .

# Run as the image's unprivileged "app" user, not root.
USER app

ENV ASPNETCORE_ENVIRONMENT=Production \
    ASPNETCORE_HTTP_PORTS=8080 \
    Storage__Root=/data/files \
    DataProtection__KeysPath=/data/keys \
    ReverseProxy__Enabled=true \
    DOTNET_NOLOGO=1 \
    DOTNET_CLI_TELEMETRY_OPTOUT=1

EXPOSE 8080
HEALTHCHECK --interval=30s --timeout=10s --start-period=60s --retries=3 \
    CMD ["dotnet", "Everest.Api.dll", "healthcheck"]

ENTRYPOINT ["dotnet", "Everest.Api.dll"]
