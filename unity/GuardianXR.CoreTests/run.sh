#!/usr/bin/env bash
# Compile Guardian.Core + the Unity EditMode tests with Roslyn csc (VS Build Tools, .NET Framework 4.x)
# and run them with the NUnit shim. Verifies the engine-free core only; it is not a Unity test run.
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
CSC="${CSC:-/mnt/c/Program Files (x86)/Microsoft Visual Studio/18/BuildTools/MSBuild/Current/Bin/Roslyn/csc.exe}"
out="$(mktemp -d)"
w() { wslpath -w "$1"; }
srcs=()
for f in "$here"/../GuardianXR/Assets/Scripts/Core/*.cs "$here"/../GuardianXR/Assets/Tests/EditMode/*.cs "$here"/NUnitShim.cs "$here"/Runner.cs; do srcs+=("$(w "$f")"); done
"$CSC" -nologo -langversion:9 -warnaserror -nowarn:1701,1702 -out:"$(w "$out")\\CoreTests.exe" "${srcs[@]}"
chmod +x "$out/CoreTests.exe"
"$out/CoreTests.exe"
