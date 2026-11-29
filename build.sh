#!/usr/bin/env bash

set -euo pipefail

OUTPUT=artifacts/package
PRERELEASE=${PRERELEASE:-TRUE}
PRERELEASE=${PRERELEASE^^}
CONF=${CONF:-release}
VERSIONSUFFIX=""
if [[ "$PRERELEASE" != "FALSE" ]]; then
	# Dot-separated, so NuGet (SemVer 2) compares the run number numerically: a later run is always the newer prerelease.
	# The commit hash is only there to trace a package back; the "g" keeps an all-digit hash from being read as a number.
	VERSIONSUFFIX="pre.${GITHUB_RUN_NUMBER:-0}.g$(git rev-parse --short=8 HEAD)"
fi

echo "#######################################"
echo "# CONF:.............$CONF"
echo "# OUTPUT:...........$OUTPUT"
echo "# PRERELEASE:.......$PRERELEASE"
echo "# VERSIONSUFFIX:....$VERSIONSUFFIX"
echo "#######################################"

rm -rf "$OUTPUT"
mkdir -p "$OUTPUT"

dotnet test ./BlazorHMR.slnx --configuration "$CONF"

PROJECTS=(
	./src/BlazorHMR.Protocol/BlazorHMR.Protocol.csproj
	./src/BlazorHMR/BlazorHMR.csproj
	./src/BlazorHMR.Photino/BlazorHMR.Photino.csproj
	./src/BlazorHMR.PhotinoX/BlazorHMR.PhotinoX.csproj
	./src/BlazorHMR.WebAssembly/BlazorHMR.WebAssembly.csproj
	./src/BlazorHMR.Server/BlazorHMR.Server.csproj
)

for project in "${PROJECTS[@]}"; do
	dotnet pack "$project" \
		--configuration "$CONF" \
		--output "$OUTPUT" \
		/p:VersionSuffix="$VERSIONSUFFIX"
done
