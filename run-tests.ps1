# Runs the full automation suite inside Docker (Windows PowerShell / pwsh).
$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot
docker compose -f docker-compose.yml -f docker-compose.tests.yml up --build --abort-on-container-exit --exit-code-from automation
$code = $LASTEXITCODE
docker compose -f docker-compose.yml -f docker-compose.tests.yml down
Write-Host "TRX results: artifacts/test-results/automation.trx"
exit $code
