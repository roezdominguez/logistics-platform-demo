# Contexto de build: raíz del repositorio
FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
WORKDIR /src
COPY src/InternalApi/LogiFlow.InternalApi.csproj src/InternalApi/
RUN dotnet restore src/InternalApi/LogiFlow.InternalApi.csproj
COPY src/InternalApi/ src/InternalApi/
RUN dotnet publish src/InternalApi/LogiFlow.InternalApi.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:9.0
WORKDIR /app
COPY --from=build /app .
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "LogiFlow.InternalApi.dll"]
