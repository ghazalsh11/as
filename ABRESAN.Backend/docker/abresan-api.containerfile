# syntax=docker/dockerfile:1

# ==============================================================================
# Stage 1: Restore & Build (ASP.NET Core .NET 10 LTS SDK)
# ==============================================================================
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Copy shared MSBuild configuration and required runtime project files only.
# Intentionally independent of ABRESAN.Backend.sln and tests/ so .dockerignore
# can safely exclude tests/ without breaking restore, build, or publish.
COPY Directory.Build.props ./
COPY Directory.Packages.props ./
COPY src/ABRESAN.Domain/ABRESAN.Domain.csproj src/ABRESAN.Domain/
COPY src/ABRESAN.Application/ABRESAN.Application.csproj src/ABRESAN.Application/
COPY src/ABRESAN.Infrastructure/ABRESAN.Infrastructure.csproj src/ABRESAN.Infrastructure/
COPY src/ABRESAN.Api/ABRESAN.Api.csproj src/ABRESAN.Api/

# RESTORE phase
RUN dotnet restore src/ABRESAN.Api/ABRESAN.Api.csproj

# Copy runtime source code
COPY src/ src/

# BUILD phase
RUN dotnet build src/ABRESAN.Api/ABRESAN.Api.csproj \
    --configuration Release \
    --no-restore

# ==============================================================================
# Stage 2: Publish (ASP.NET Core .NET 10 LTS SDK)
# ==============================================================================
FROM build AS publish

# PUBLISH phase
RUN dotnet publish src/ABRESAN.Api/ABRESAN.Api.csproj \
    --configuration Release \
    --output /app/publish \
    --no-build \
    /p:UseAppHost=false

# ==============================================================================
# Stage 3: Minimal Non-Root Runtime Image (ASP.NET Core .NET 10 LTS)
# ==============================================================================
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app

# Create writable logs directory for non-root user while keeping binaries read-only
RUN mkdir -p /app/logs && chown -R $APP_UID:$APP_UID /app/logs

ENV ASPNETCORE_URLS=http://+:8080
ENV DOTNET_EnableDiagnostics=0
ENV TZ=UTC

COPY --from=publish /app/publish ./

# Run strictly as built-in non-root container user (APP_UID / app)
USER $APP_UID
EXPOSE 8080

ENTRYPOINT ["dotnet", "ABRESAN.Api.dll"]
