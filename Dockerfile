# CarRental web app image (Linux). Build context: the repository root.
#   docker build -t carrental-web .
# The SDK tag must stay in the global.json feature band (10.0.4xx, rollForward latestPatch, D1).
# The runtime tag floats on 10.0 so a rebuild picks up .NET security patches and tzdata updates (D52).
ARG SDK_IMAGE=mcr.microsoft.com/dotnet/sdk:10.0.404
ARG RUNTIME_IMAGE=mcr.microsoft.com/dotnet/aspnet:10.0

FROM ${SDK_IMAGE} AS build
WORKDIR /src

# Restore first, from the project files only, so the layer is cached until a package changes.
COPY global.json Directory.Build.props Directory.Packages.props .editorconfig ./
COPY src/BlazorKit/BlazorKit.csproj src/BlazorKit/
COPY src/CarRental.Core/CarRental.Core.csproj src/CarRental.Core/
COPY src/CarRental.Web/CarRental.Web.csproj src/CarRental.Web/Tailwind.targets src/CarRental.Web/
RUN dotnet restore src/CarRental.Web/CarRental.Web.csproj

# Tailwind standalone CLI (D62): downloaded and checked against its pinned SHA-256 in a layer of its own,
# cached until Tailwind.targets changes. dotnet publish then builds the CSS (no Node).
RUN dotnet msbuild src/CarRental.Web/CarRental.Web.csproj -t:TailwindInstall -nologo -v:minimal

COPY src/ src/
RUN dotnet publish src/CarRental.Web/CarRental.Web.csproj -c Release -o /app/publish --no-restore -p:UseAppHost=false

FROM ${RUNTIME_IMAGE} AS final
WORKDIR /app

# Debian-based runtime: ICU and tzdata are included, so TimeZoneId (Africa/Cairo) validates at startup (D52).
ENV ASPNETCORE_HTTP_PORTS=8080 \
    Storage__DataRoot=/data \
    Demo__PhotosPath=/app/seed/demo-photos

COPY --from=build /app/publish .
# Demo car photos (D53); only read when Demo:Seed is on.
COPY seed/demo-photos/ seed/demo-photos/

# /data holds the public and private upload roots and the Data Protection keys (D17, D18, D38).
# /app/logs holds the Serilog rolling files (D36). Both are mounted from the host.
RUN mkdir -p /data /app/logs && chown "$APP_UID:$APP_UID" /data /app/logs

USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "CarRental.Web.dll"]
