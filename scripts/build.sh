#!/bin/sh
set -eu
cd "$(dirname "$0")/.."

cd frontend
npm ci
npm run build
cd ..

mkdir -p backend/wwwroot
rm -rf backend/wwwroot/assets
cp -R frontend/dist/. backend/wwwroot/
rm -rf dist/publish
dotnet publish backend/SignalServer.csproj -c Release -o dist/publish

echo "Готово. Запуск: ASPNETCORE_URLS=http://localhost:5180 dotnet dist/publish/SignalServer.dll"
