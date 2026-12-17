#!/bin/bash
# Run from repo root with Unity closed. This is a native Apple silicon Editor fixture only.
set -euo pipefail
[[ $(uname -sm) == 'Darwin arm64' && ! -e client/Temp/UnityLockfile ]]
export PATH="${UNITY_CONTENTS:-/Applications/Unity/Hub/Editor/6000.6.12f1/Unity.app/Contents}/Resources/Scripting/MonoBleedingEdge/bin:$PATH"
mkdir -p .utmp
out=$(mktemp -d .utmp/editor.XXXXXXXX)
src=src/Soondot.Baseball
compile() { mcs -langversion:6 -checked+ -warnaserror+ "$@"; }
compile -target:library -out:"$out/Engine.dll" "$src"/Simulation/*.cs
compile -target:library -r:"$out/Engine.dll" -out:"$out/Storage.dll" "$src"/Storage/*.cs
cc -arch arm64 -std=c11 -Wall -Wextra -Werror -dynamiclib "$src/Storage/slots.c" -o "$out/libslots.dylib"
compile -define:UNITY_EDITOR_OSX -r:"$out/Engine.dll" -r:"$out/Storage.dll" -out:"$out/test.exe" client/C1/C1Lane.cs tests/EditorLane.cs
mono "$out/test.exe"
plugins=client/Assets/Editor/C1
mkdir -p "$plugins"
cp "$out"/{Engine.dll,Storage.dll,libslots.dylib} client/C1/*.cs "$plugins/"
