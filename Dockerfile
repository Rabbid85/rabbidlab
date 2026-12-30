# Rabbid Lab in a container
#   docker build -t rabbidlab .
#   docker run -d -p 8420:8420 -v rabbidlab:/data --name rabbidlab rabbidlab
# everything it keeps is in /data, without a volume there it's gone with the container.
# It only does plain HTTP and takes no password that way from another computer, so put an HTTPS proxy in front and
# set Proxy__Trusted to its address (README, HTTPS).
# x64 and ARM, a Raspberry Pi too: docker buildx build --platform linux/arm64 .

# the sdk runs on the machine that builds, emulating it for ARM takes forever
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:11.0 AS build
ARG TARGETARCH
# true is Rabbid Lab Dev (docker-compose.dev.yml)
ARG DEV=false
WORKDIR /src

# only the projects first, so the packages are kept while the code changes
COPY Src/RabbidLab.Server/RabbidLab.Server.csproj Src/RabbidLab.Server/
COPY Src/Utilities/RabbidLab.Updater/RabbidLab.Updater.csproj Src/Utilities/RabbidLab.Updater/
RUN dotnet restore Src/RabbidLab.Server/RabbidLab.Server.csproj -a $TARGETARCH

# the server compiles a file of Setup and one of the client, write_docker_zip in Installer/release-lib.sh has the same list
COPY Installer/Setup/DnsPlan.cs Installer/Setup/
COPY Src/Client/RabbidLab.Client/UninstallCode.cs Src/Client/RabbidLab.Client/
COPY Src/Utilities/ Src/Utilities/
COPY Src/RabbidLab.Server/ Src/RabbidLab.Server/
RUN dotnet publish Src/RabbidLab.Server/RabbidLab.Server.csproj -c Release -a $TARGETARCH -o /app \
    --no-restore -p:Dev=$DEV -p:DebugType=None

FROM mcr.microsoft.com/dotnet/aspnet:11.0
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_URLS=http://+:8420 \
    DataPath=/data
RUN mkdir -p /data && chown "$APP_UID" /data
VOLUME /data
EXPOSE 8420
USER $APP_UID
HEALTHCHECK --interval=1m --timeout=5s --start-period=20s CMD ["dotnet", "RabbidLab.Server.dll", "--health"]
ENTRYPOINT ["dotnet", "RabbidLab.Server.dll"]
