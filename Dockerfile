# APIM Policy Studio — the whole studio (Vue UI + .NET API + local gateway) in one container.
# Built and run by Settings → Docker (or: docker build -t apim-policy-studio:local .)

# ---- 1. frontend --------------------------------------------------------------
FROM node:22-alpine AS frontend
WORKDIR /src/frontend
COPY frontend/package.json frontend/package-lock.json ./
RUN npm ci --no-audit --no-fund
COPY frontend/ ./
RUN npx vue-tsc --noEmit && npx vite build

# ---- 2. backend ---------------------------------------------------------------
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS backend
WORKDIR /src/backend
COPY backend/ApimPolicyStudio.Core/ApimPolicyStudio.Core.csproj ApimPolicyStudio.Core/
COPY backend/ApimPolicyStudio.Api/ApimPolicyStudio.Api.csproj ApimPolicyStudio.Api/
RUN dotnet restore ApimPolicyStudio.Api/ApimPolicyStudio.Api.csproj
COPY backend/ ./
RUN dotnet publish ApimPolicyStudio.Api/ApimPolicyStudio.Api.csproj -c Release -o /app --no-restore /p:UseAppHost=false

# ---- 3. runtime ---------------------------------------------------------------
FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime
# git: so Settings → Git can clone/pull/commit inside the container (into /data/repos)
RUN apt-get update \
 && apt-get install -y --no-install-recommends git ca-certificates \
 && rm -rf /var/lib/apt/lists/* \
 && mkdir -p /data /seed && chown -R app:app /data /seed
WORKDIR /app
COPY --from=backend /app ./
COPY --from=frontend /src/frontend/dist ./wwwroot

ENV ASPNETCORE_URLS=http://+:8080 \
    Urls=http://+:8080 \
    ASPNETCORE_ENVIRONMENT=Production \
    APIM_STUDIO_DATA=/data \
    APIM_STUDIO_CONTAINER=1 \
    DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    DOTNET_NOLOGO=1
USER app
VOLUME /data
EXPOSE 8080
ENTRYPOINT ["dotnet", "ApimPolicyStudio.Api.dll"]
