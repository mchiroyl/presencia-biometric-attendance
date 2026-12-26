FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

# Copiar solución y csproj primero para aprovechar la caché de capas en restore.
COPY backend/SchoolAttendance.sln backend/
COPY backend/src/SchoolAttendance.Domain/SchoolAttendance.Domain.csproj backend/src/SchoolAttendance.Domain/
COPY backend/src/SchoolAttendance.Application/SchoolAttendance.Application.csproj backend/src/SchoolAttendance.Application/
COPY backend/src/SchoolAttendance.Infrastructure/SchoolAttendance.Infrastructure.csproj backend/src/SchoolAttendance.Infrastructure/
COPY backend/src/SchoolAttendance.Api/SchoolAttendance.Api.csproj backend/src/SchoolAttendance.Api/

RUN dotnet restore backend/src/SchoolAttendance.Api/SchoolAttendance.Api.csproj

COPY backend/src backend/src
RUN dotnet publish backend/src/SchoolAttendance.Api/SchoolAttendance.Api.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime
WORKDIR /app
COPY --from=build /app/publish .
# Los secretos se inyectan en tiempo de ejecución; jamás se copian a la imagen.
USER app
ENV ASPNETCORE_URLS=http://+:3000 \
    ASPNETCORE_ENVIRONMENT=Production \
    DOTNET_EnableDiagnostics=0
EXPOSE 3000
ENTRYPOINT ["dotnet", "SchoolAttendance.Api.dll"]
