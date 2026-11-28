@echo off
cd /d "%~dp0.."

start "smtp4dev" cmd /k dotnet smtp4dev --smtpport=2525 --urls=http://localhost:5025 --db=

dotnet run --project src\CarRental.Web --launch-profile https

pause