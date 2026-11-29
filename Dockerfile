# FlameMaps web service. Maps are generated on a Pterodactyl panel server (see .env.example).
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY src/FlameMaps.Web/FlameMaps.Web.csproj src/FlameMaps.Web/
RUN dotnet restore src/FlameMaps.Web/FlameMaps.Web.csproj
COPY src/ src/
RUN dotnet publish src/FlameMaps.Web/FlameMaps.Web.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:8.0
WORKDIR /app
COPY --from=build /app ./
# The Oxide plugin the service uploads to the game server before every run.
COPY plugin/FlameMapsExporter.cs /app/plugin/FlameMapsExporter.cs
RUN mkdir -p /data && chown app:app /data
ENV Urls=http://0.0.0.0:8080 \
    FlameMaps__DataDir=/data \
    FlameMaps__PluginSource=/app/plugin/FlameMapsExporter.cs \
    FlameMaps__Generator=pterodactyl \
    BEHIND_PROXY=true
USER app
VOLUME /data
EXPOSE 8080
ENTRYPOINT ["dotnet", "FlameMaps.Web.dll"]
