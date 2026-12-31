#!/usr/bin/env bash
# Takes phone pictures of the app from a checkout, headless, with the Showcase's invented data. Never commit the project it copies.
# Usage: shoot.sh <checkout> <existing output folder, absolute> [part of a picture name]
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd); repo=$(cd "$1" && pwd); shift
export PATH=/root/.dotnet:$PATH DOTNET_ROOT=/root/.dotnet
dest=$repo/tests/app/Nx.MobPics
rm -rf "$dest"; cp -r "$here/Nx.MobPics" "$dest"
home=$(mktemp -d); trap 'rm -rf "$dest" "$home"' EXIT
cd "$repo"
dotnet build tests/app/Nx.MobPics/Nx.MobPics.csproj -c Release -p:Brand=sto -p:BrandDefaultServerHost=chat.example.test --verbosity minimal
HOME=$home XDG_DATA_HOME=$home/d XDG_CONFIG_HOME=$home/c TZ=Asia/Ho_Chi_Minh DBUS_SESSION_BUS_ADDRESS='' \
  timeout 900 dotnet artifacts/bin/Nx.MobPics/release/Nx.UI.Tests.dll "$@"
