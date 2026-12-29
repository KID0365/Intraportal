# syntax=docker/dockerfile:1
FROM --platform=$BUILDPLATFORM node:24-bookworm-slim AS web
WORKDIR /web
COPY src/Web/package.json src/Web/pnpm-lock.yaml src/Web/pnpm-workspace.yaml ./
RUN npm install --global pnpm@11.25.0 && pnpm install --frozen-lockfile
COPY src/Web/ ./
RUN pnpm run build

FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS backend
WORKDIR /source
COPY src/Portal/Portal.csproj src/Portal/packages.lock.json ./
RUN dotnet restore Portal.csproj --locked-mode
COPY src/Portal/ ./
RUN dotnet publish Portal.csproj -c Release --no-restore -o /out -p:UseAppHost=false -p:DebugType=None -p:DebugSymbols=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
ENV PORTAL_CONFIG=/config PORTAL_RUNTIME=/runtime
COPY --from=backend /out/ ./
COPY --from=web /web/dist/ ./wwwroot/
COPY LICENSE docs/THIRD-PARTY-NOTICES.txt ./
EXPOSE 8080
ENTRYPOINT ["dotnet", "Portal.dll"]
