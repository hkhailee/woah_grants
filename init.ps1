# Start the woah_grants server and client

Write-Host "Starting woah_grants..." -ForegroundColor Cyan

# Start the .NET server in a new window
Write-Host "Starting server (https://localhost:7221)..." -ForegroundColor Green
Start-Process powershell -ArgumentList "-NoExit", "-Command", "cd '$PSScriptRoot\woah_grants.Server'; dotnet run --launch-profile https"

# Start the Vite client dev server in a new window
Write-Host "Starting client (https://localhost:57337)..." -ForegroundColor Green
Start-Process powershell -ArgumentList "-NoExit", "-Command", "cd '$PSScriptRoot\woah_grants.client'; npm run dev"

Write-Host "Both processes started in separate windows." -ForegroundColor Cyan
