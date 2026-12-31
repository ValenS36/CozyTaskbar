FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
WORKDIR /src

COPY src/CozyHouse.Core/CozyHouse.Core.csproj src/CozyHouse.Core/
COPY server/CozyHouse.SocialServer/CozyHouse.SocialServer.csproj server/CozyHouse.SocialServer/
RUN dotnet restore server/CozyHouse.SocialServer/CozyHouse.SocialServer.csproj

COPY src/CozyHouse.Core/ src/CozyHouse.Core/
COPY server/CozyHouse.SocialServer/ server/CozyHouse.SocialServer/
RUN dotnet publish server/CozyHouse.SocialServer/CozyHouse.SocialServer.csproj \
    -c Release \
    -o /app/publish \
    --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:9.0 AS runtime
WORKDIR /app

ENV ASPNETCORE_URLS=http://+:8080 \
    COZYHOUSE_DB_PATH=/data/social.db \
    DOTNET_gcServer=0 \
    DOTNET_GCHeapHardLimit=0x10000000

RUN mkdir -p /data && chown -R app:app /data /app
USER app

COPY --from=build /app/publish .

VOLUME ["/data"]
EXPOSE 8080

HEALTHCHECK --interval=30s --timeout=5s --start-period=10s --retries=3 \
    CMD ["dotnet", "--version"]

ENTRYPOINT ["dotnet", "CozyHouse.SocialServer.dll"]
