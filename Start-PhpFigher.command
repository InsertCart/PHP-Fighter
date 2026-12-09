#!/usr/bin/env bash
cd "$(dirname "$0")"
if [ -x "./phpfigher" ]; then
  exec ./phpfigher
else
  exec dotnet run --project "./src/PhpFigher.App/PhpFigher.App.csproj" -c Release
fi
