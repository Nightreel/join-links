#!/bin/sh
# Builds both versions in the official .NET image; the plugin files land in out/.
set -e
cd "$(dirname "$0")"
docker run --rm --network host -v "$PWD":/w -v join-links-nuget:/root/.nuget -w /w $DOTNET_ARGS mcr.microsoft.com/dotnet/sdk:10.0 sh -c '
  dotnet build -c Release --nologo -v q src/Nightreel.JoinLinks &&
  for f in net9.0 net10.0; do mkdir -p out/$f && cp src/Nightreel.JoinLinks/bin/Release/$f/Nightreel.JoinLinks.dll out/$f/; done'
