#!/bin/bash
# Run from the repo root on Apple silicon, Unity closed. Each run creates a new fixture.
set -euo pipefail
unity=${UNITY_CONTENTS:-/Applications/Unity/Hub/Editor/6000.6.12f1/Unity.app/Contents}
export PATH="$unity/Resources/Scripting/MonoBleedingEdge/bin:$PATH"
bash client/editor-c1.sh
out=$(mktemp -d .utmp/control.XXXXXXXX)
cp client/Assets/Editor/C1/{Engine.dll,Storage.dll,libslots.dylib} "$out/"
mcs -langversion:6 -checked+ -warnaserror+ -main:EditorControl -out:"$out/StorageTests.exe" \
    -r:"$out/Engine.dll" -r:"$out/Storage.dll" tests/EditorControl.cs tests/Soondot.Baseball.Tests/{Simulation,Storage}/*.cs
mkdir -p client/Logs
for run in 1 2 3; do
    log="$PWD/client/Logs/$(basename "$out")-$run.log"
    "$unity/MacOS/Unity" -projectPath "$PWD/client" -executeMethod C2Smoke.Run -logFile "$log"
    folder=$(awk '/^PASS C2 C2Evidence-[a-f0-9]+$/ {print $3}' "$log")
    [[ $folder =~ ^C2Evidence-[a-f0-9]+$ ]]
    mono "$out/StorageTests.exe" "client/Library/$folder" "$out"
done
