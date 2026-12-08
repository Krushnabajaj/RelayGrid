# One Dockerfile for every .NET service. Build with:
#   docker build -f infrastructure/docker/service.Dockerfile \
#     --build-arg PROJECT=src/Services/WebhookService/RelayGrid.WebhookService/RelayGrid.WebhookService.csproj \
#     --build-arg ASSEMBLY=RelayGrid.WebhookService.dll -t relaygrid/webhook-service:local .
# Images are pinned to the SDK/runtime used in development (global.json: 10.0.402 / runtime 10.0.13).

FROM mcr.microsoft.com/dotnet/sdk:10.0.402 AS build
ARG PROJECT
ENV DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
WORKDIR /src
COPY global.json Directory.Build.props Directory.Packages.props .editorconfig ./
COPY src/ src/
# The cache mount keeps NuGet packages between builds, so a code change doesn't re-download every package.
# sharing=locked: images built in parallel take turns with the cache instead of corrupting each other's restores.
RUN --mount=type=cache,id=relaygrid-nuget,target=/root/.nuget/packages,sharing=locked \
    dotnet publish "$PROJECT" --configuration Release --output /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0.13 AS runtime
ARG ASSEMBLY
ENV APP_DLL=${ASSEMBLY} \
    ASPNETCORE_URLS=http://+:8080 \
    DOTNET_CLI_TELEMETRY_OPTOUT=1
WORKDIR /app
COPY --from=build /app .
# The aspnet image ships a non-root "app" user; never run services as root.
USER app
EXPOSE 8080
# Extra arguments pass through, e.g. `migrate` to apply migrations and exit.
ENTRYPOINT ["sh", "-c", "exec dotnet \"$APP_DLL\" \"$@\"", "--"]
