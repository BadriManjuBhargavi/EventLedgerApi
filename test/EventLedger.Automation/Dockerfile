# Containerised automation runner. Build context = repository root (see docker-compose.tests.yml).
FROM mcr.microsoft.com/dotnet/sdk:10.0
WORKDIR /src
COPY test/EventLedger.Automation/EventLedger.Automation.csproj test/EventLedger.Automation/
RUN dotnet restore test/EventLedger.Automation/EventLedger.Automation.csproj
COPY test/EventLedger.Automation/ test/EventLedger.Automation/
RUN dotnet build test/EventLedger.Automation/EventLedger.Automation.csproj -c Release --no-restore
WORKDIR /src/test/EventLedger.Automation
ENTRYPOINT ["dotnet", "test", "--no-build", "-c", "Release", \
            "--logger", "trx;LogFileName=automation.trx", \
            "--logger", "console;verbosity=normal", \
            "--blame-hang-timeout", "5m", "--blame-hang-dump-type", "none", \
            "--results-directory", "/results"]
