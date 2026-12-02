FROM node:24-bookworm-slim@sha256:f3690d9da7fcdea20facb2f14f08cbd0f6e442164d8b4bae44f11e850597b48f AS frontend
WORKDIR /src/frontend
COPY frontend/package.json frontend/package-lock.json ./
RUN npm ci --no-audit --no-fund
COPY frontend/index.html frontend/tsconfig.json frontend/vite.config.ts ./
COPY frontend/scripts/prerender.mjs ./scripts/prerender.mjs
COPY frontend/src ./src
COPY frontend/public ./public
RUN npm run build

FROM mcr.microsoft.com/dotnet/sdk:10.0@sha256:8c6edfb26c85153f236d26efebd9ad349aec403583f343f201ee67838b23658d AS backend
WORKDIR /src
COPY backend/DayDropCal.Core/DayDropCal.Core.csproj backend/DayDropCal.Core/packages.lock.json backend/DayDropCal.Core/
COPY backend/DayDropCal.Api/DayDropCal.Api.csproj backend/DayDropCal.Api/packages.lock.json backend/DayDropCal.Api/
RUN dotnet restore backend/DayDropCal.Api/DayDropCal.Api.csproj --locked-mode
COPY backend/DayDropCal.Core/ backend/DayDropCal.Core/
COPY backend/DayDropCal.Api/ backend/DayDropCal.Api/
COPY content/examples/demo-season.json content/examples/
COPY content/examples/demo-media/ content/examples/demo-media/
COPY --from=frontend /src/frontend/dist backend/DayDropCal.Api/wwwroot
RUN dotnet publish backend/DayDropCal.Api/DayDropCal.Api.csproj -c Release --no-restore -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0@sha256:aac50ceef10391e78a899e3d2ccd00bbafa2dcb56ccf4586cbccf00edb84fc21
WORKDIR /app
COPY --from=backend /app .
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "DayDropCal.Api.dll"]
