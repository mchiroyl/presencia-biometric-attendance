FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

# Copiar solución y csproj primero para aprovechar la caché de capas en restore.
COPY backend/Presencia.sln backend/
COPY backend/src/Presencia.Domain/Presencia.Domain.csproj backend/src/Presencia.Domain/
COPY backend/src/Presencia.Application/Presencia.Application.csproj backend/src/Presencia.Application/
COPY backend/src/Presencia.Infrastructure/Presencia.Infrastructure.csproj backend/src/Presencia.Infrastructure/
COPY backend/src/Presencia.Api/Presencia.Api.csproj backend/src/Presencia.Api/

RUN dotnet restore backend/src/Presencia.Api/Presencia.Api.csproj

COPY backend/src backend/src
RUN dotnet publish backend/src/Presencia.Api/Presencia.Api.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime
WORKDIR /app
COPY --from=build /app/publish .
# Los secretos se inyectan en tiempo de ejecución; jamás se copian a la imagen.
USER app
ENV ASPNETCORE_URLS=http://+:3000 \
    ASPNETCORE_ENVIRONMENT=Production \
    DOTNET_EnableDiagnostics=0
EXPOSE 3000
ENTRYPOINT ["dotnet", "Presencia.Api.dll"]
