# Images are pinned to an exact .NET version and digest so builds are repeatable.
# Dependabot proposes updates to both, including rebuilt images for OS patches.

# Build stage: restore and publish with the .NET SDK.
FROM mcr.microsoft.com/dotnet/sdk:10.0.405-noble@sha256:75e4e163eab3277548a21815b44d3ac4aef3ecfd86150ab7543ba9074555dc2e AS build
WORKDIR /source

# Restore first, so this layer is reused until the project or build settings change.
# Directory.Build.props keeps NuGet audit and warnings as errors, so a known
# vulnerable package fails the image build.
COPY global.json Directory.Build.props .editorconfig ./
COPY src/HelloApi/HelloApi.csproj src/HelloApi/
RUN dotnet restore src/HelloApi/HelloApi.csproj

COPY src/HelloApi/ src/HelloApi/
RUN dotnet publish src/HelloApi/HelloApi.csproj \
    --configuration Release \
    --no-restore \
    --output /app \
    -p:UseAppHost=false

# Runtime stage: the Ubuntu chiseled ASP.NET Core image has no shell or package
# manager and runs as the non-root "app" user.
FROM mcr.microsoft.com/dotnet/aspnet:10.0.16-noble-chiseled@sha256:b0d2fb5222beaf8dd6501192a8cafbef42a04fcfcc72602ecd4c4e756aacc2fb AS final
WORKDIR /app
COPY --from=build /app .

# The base image listens on port 8080 (ASPNETCORE_HTTP_PORTS) and defaults to the
# Production environment. Set USER explicitly so the non-root user is visible here.
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "HelloApi.dll"]
