# Contexto de build: raíz del repositorio
FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
WORKDIR /src
COPY src/ExternalApi/LogiFlow.ExternalApi.csproj src/ExternalApi/
RUN dotnet restore src/ExternalApi/LogiFlow.ExternalApi.csproj
COPY src/ExternalApi/ src/ExternalApi/
RUN dotnet publish src/ExternalApi/LogiFlow.ExternalApi.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:9.0
WORKDIR /app
COPY --from=build /app .
# Usuario sin privilegios que trae la imagen oficial
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "LogiFlow.ExternalApi.dll"]
