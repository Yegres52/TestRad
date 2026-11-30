#!/bin/sh
set -eu
cd "$(dirname "$0")/.."

sh scripts/build.sh
rm -rf dist/release-macos
dotnet publish backend/SignalServer.csproj -c Release -r osx-arm64 --self-contained true -o dist/release-macos
cp scripts/start-macos.command dist/release-macos/start.command
chmod +x dist/release-macos/start.command
cd dist
rm -f release-macos.zip
ditto -c -k --keepParent release-macos release-macos.zip
rm -rf release-macos publish
echo "Готово: dist/release-macos.zip"
