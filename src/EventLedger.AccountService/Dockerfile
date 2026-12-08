FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY src/EventLedger.AccountService/EventLedger.AccountService.csproj src/EventLedger.AccountService/
RUN dotnet restore src/EventLedger.AccountService/EventLedger.AccountService.csproj
COPY src/EventLedger.AccountService/ src/EventLedger.AccountService/
RUN dotnet publish src/EventLedger.AccountService/EventLedger.AccountService.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
RUN apt-get update && apt-get install -y --no-install-recommends curl && rm -rf /var/lib/apt/lists/*
WORKDIR /app
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "EventLedger.AccountService.dll"]
