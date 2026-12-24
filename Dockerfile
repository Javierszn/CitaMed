FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY global.json Directory.Build.props ./
COPY backend/CitaMed.Domain/CitaMed.Domain.csproj backend/CitaMed.Domain/
COPY backend/CitaMed.Application/CitaMed.Application.csproj backend/CitaMed.Application/
COPY backend/CitaMed.Infrastructure/CitaMed.Infrastructure.csproj backend/CitaMed.Infrastructure/
COPY backend/CitaMed.Api/CitaMed.Api.csproj backend/CitaMed.Api/
RUN dotnet restore backend/CitaMed.Api/CitaMed.Api.csproj
COPY backend/ backend/
RUN dotnet publish backend/CitaMed.Api/CitaMed.Api.csproj -c Release -o /out --no-restore /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime
RUN apt-get update \
    && apt-get install -y --no-install-recommends curl tzdata \
    && rm -rf /var/lib/apt/lists/*
WORKDIR /app
EXPOSE 8080
COPY --from=build /out ./
RUN install -d -o app -g app /app-data/avatars
USER $APP_UID
ENTRYPOINT ["dotnet", "CitaMed.Api.dll"]
