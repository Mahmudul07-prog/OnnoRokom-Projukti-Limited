# syntax=docker/dockerfile:1
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY src/StudentFeeLedger.Api/StudentFeeLedger.Api.csproj src/StudentFeeLedger.Api/
RUN dotnet restore src/StudentFeeLedger.Api/StudentFeeLedger.Api.csproj
COPY src/ src/
RUN dotnet publish src/StudentFeeLedger.Api/StudentFeeLedger.Api.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "StudentFeeLedger.Api.dll"]
