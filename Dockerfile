FROM node:24-bookworm-slim AS frontend
WORKDIR /src/frontend
COPY frontend/package.json frontend/package-lock.json ./
RUN npm ci --no-audit --no-fund
COPY frontend/index.html frontend/tsconfig.json frontend/vite.config.ts ./
COPY frontend/src ./src
COPY frontend/public ./public
RUN npm run build

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS backend
WORKDIR /src
COPY backend/Countdown.Core/Countdown.Core.csproj backend/Countdown.Core/
COPY backend/Countdown.Api/Countdown.Api.csproj backend/Countdown.Api/
RUN dotnet restore backend/Countdown.Api/Countdown.Api.csproj
COPY backend/Countdown.Core/ backend/Countdown.Core/
COPY backend/Countdown.Api/ backend/Countdown.Api/
COPY content/examples/demo-season.json content/examples/
COPY --from=frontend /src/frontend/dist backend/Countdown.Api/wwwroot
RUN dotnet publish backend/Countdown.Api/Countdown.Api.csproj -c Release --no-restore -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=backend /app .
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "Countdown.Api.dll"]
