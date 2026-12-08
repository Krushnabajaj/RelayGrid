# The Gateway image: the .NET Gateway plus the built dashboard (src/Web), served from the same origin.
#   docker build -f infrastructure/docker/gateway.Dockerfile -t relaygrid/gateway:local .
# Pinned like the other images: Node for the dashboard build, the SDK/runtime used in development (10.0.402 / 10.0.13).

FROM node:20.18.0-alpine AS web
ENV npm_config_audit=false npm_config_fund=false npm_config_update_notifier=false
WORKDIR /web
COPY src/Web/package.json src/Web/package-lock.json ./
RUN --mount=type=cache,id=relaygrid-npm,target=/root/.npm,sharing=locked npm ci
COPY src/Web/ ./
RUN npm run build

FROM mcr.microsoft.com/dotnet/sdk:10.0.402 AS build
ENV DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
WORKDIR /src
COPY global.json Directory.Build.props Directory.Packages.props .editorconfig ./
COPY src/ src/
RUN --mount=type=cache,id=relaygrid-nuget,target=/root/.nuget/packages,sharing=locked \
    dotnet publish src/Gateway/RelayGrid.Gateway/RelayGrid.Gateway.csproj --configuration Release --output /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0.13 AS runtime
ENV ASPNETCORE_URLS=http://+:8080 \
    DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    Gateway__WebRoot=/app/wwwroot
WORKDIR /app
COPY --from=build /app .
COPY --from=web /web/dist ./wwwroot
USER app
EXPOSE 8080
# Extra arguments pass through, e.g. `migrate` to apply the Policy migrations and exit.
ENTRYPOINT ["dotnet", "RelayGrid.Gateway.dll"]
