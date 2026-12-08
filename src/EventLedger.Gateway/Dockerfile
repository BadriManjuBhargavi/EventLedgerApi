FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY src/EventLedger.Gateway/EventLedger.Gateway.csproj src/EventLedger.Gateway/
RUN dotnet restore src/EventLedger.Gateway/EventLedger.Gateway.csproj
COPY src/EventLedger.Gateway/ src/EventLedger.Gateway/
RUN dotnet publish src/EventLedger.Gateway/EventLedger.Gateway.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
RUN apt-get update && apt-get install -y --no-install-recommends curl && rm -rf /var/lib/apt/lists/*
WORKDIR /app
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "EventLedger.Gateway.dll"]
