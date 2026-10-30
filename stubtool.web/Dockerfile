# stubtool.web
#
# Build (from this directory):
#   docker build -t stubtool-web .
#
# Run:
#   docker run -d -p 8080:8080 \
#     -e GitHub__ClientId=<oauth app client id> \
#     -e GitHub__ClientSecret=<oauth app client secret> \
#     -v stubtool-web-keys:/data/keys \
#     stubtool-web
#
# The GitHub OAuth app's callback URL must be <public url>/signin-github.
#
# Configuration (any appsettings.json value can be set this way, use __ for nesting):
#   GitHub__ClientId, GitHub__ClientSecret   Required. OAuth app credentials.
#   Repository__Owner                        Repository to edit (default OpenOrbis)
#   Repository__Name                         (default stool)
#   Repository__Branch                       Branch to read from and open pull requests against (default master)
#   Repository__Path                         Json file to edit (default jsons/orbis455.json)
#   Repository__Firmware                     Firmware pre-filled in the pull request form (default 4.55)
#   ReverseProxy__Enabled                    Set to true behind a reverse proxy that terminates TLS, so the
#                                            GitHub callback url uses the X-Forwarded-Proto/Host the proxy sends
#   PathBase                                 Sub-path the site is served under, ex: /stubtool for
#                                            https://host/stubtool/ (default /). The proxy must forward the prefix
#                                            unchanged, and the GitHub callback becomes <public url><PathBase>/signin-github
#   DataProtection__KeysPath                 Where sign-in cookie keys are kept (default /data/keys, mount a volume)
#
# Edits in progress are held in memory: run a single instance, and expect them to be lost on restart.

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Restore separately so the package layer is cached between code changes
COPY stubtool.web.csproj .
RUN dotnet restore

COPY . .
# Restore again now the .razor files are present: the SDK only adds the package that ships _framework/blazor.web.js
# when it sees components, so publishing with --no-restore from the csproj-only restore leaves it out (404 on the site)
RUN dotnet publish -c Release -o /app -p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app

ENV ASPNETCORE_HTTP_PORTS=8080 \
    PathBase=/ \
    DataProtection__KeysPath=/data/keys

# The keys directory must be writable by the non-root user the image runs as
RUN mkdir -p /data/keys && chown $APP_UID /data/keys
VOLUME /data/keys

COPY --from=build /app .

USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "stubtool.web.dll"]
