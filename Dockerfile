FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY Directory.Build.props global.json SRScope.sln ./
COPY src/SRScope.Protocol/SRScope.Protocol.csproj src/SRScope.Protocol/
COPY src/SRScope.Proxy/SRScope.Proxy.csproj src/SRScope.Proxy/
COPY src/SRScope.Dashboard/SRScope.Dashboard.csproj src/SRScope.Dashboard/
RUN dotnet restore src/SRScope.Dashboard/SRScope.Dashboard.csproj
COPY src/SRScope.Protocol/ src/SRScope.Protocol/
COPY src/SRScope.Proxy/ src/SRScope.Proxy/
COPY src/SRScope.Dashboard/ src/SRScope.Dashboard/
RUN dotnet publish src/SRScope.Dashboard -c Release --no-restore -o /out \
    && mkdir -p /writable-data \
    && chown 1654:1654 /writable-data

FROM mcr.microsoft.com/dotnet/aspnet:8.0-noble-chiseled AS runtime
WORKDIR /app
ENV ASPNETCORE_URLS=http://0.0.0.0:8080 SRSCOPE_DB=/data/srscope.db SRSCOPE_PROXY_PORT=5001
COPY --from=build /out ./
COPY --from=build --chown=1654:1654 /writable-data /data
VOLUME /data
USER $APP_UID
EXPOSE 8080/tcp 5001/udp
HEALTHCHECK CMD ["dotnet","SRScope.Dashboard.dll","--healthcheck"]
ENTRYPOINT ["dotnet","SRScope.Dashboard.dll"]
