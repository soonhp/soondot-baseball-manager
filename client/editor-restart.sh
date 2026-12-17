#!/bin/bash
# Apple silicon, graphical session, Unity closed. From repo root:
# bash client/editor-restart.sh. Keep Library evidence and Logs private.
set -euo pipefail
unity=${UNITY_CONTENTS:-/Applications/Unity/Hub/Editor/6000.6.12f1/Unity.app/Contents}
export PATH="$unity/Resources/Scripting/MonoBleedingEdge/bin:$PATH"
bash client/editor-c1.sh
out=$(mktemp -d .utmp/restart.XXXXXXXX)
cp client/Assets/Editor/C1/{Engine.dll,Storage.dll,libslots.dylib} "$out/"
mcs -langversion:6 -checked+ -warnaserror+ -main:RestartControl -out:"$out/StorageTests.exe" \
    -r:"$out/Engine.dll" -r:"$out/Storage.dll" tests/{EditorControl,RestartControl}.cs tests/Soondot.Baseball.Tests/{Simulation,Storage}/*.cs
mkdir -p client/{Library,Logs}
for test in C1 C2; do
    for run in 1 2 3; do
        root=$(mktemp -d client/Library/Restart-XXXXXXXX)
        export RESTART_ID=${root##*/}
        for phase in A B C; do
            export RESTART_CASE=$test$phase
            log="$PWD/client/Logs/$RESTART_ID-$phase.log"
            "$unity/MacOS/Unity" -projectPath "$PWD/client" -executeMethod C2Smoke.Restart -logFile "$log" &
            pid=$!
            wait "$pid"
            grep -Fx "PASS restart $RESTART_CASE pid=$pid" "$log"
            [[ ! -e client/Temp/UnityLockfile ]]
            if kill -0 "$pid" 2>/dev/null; then exit 1; fi
            printf '%s %s pid=%s exit=0\n' "$RESTART_ID" "$RESTART_CASE" "$pid" | tee -a "$root/process.log"
            case $RESTART_CASE in
                C1A) seq=15;; C1B) seq=17;; C2A) seq=39;; C2B) seq=40;; *) continue;;
            esac
            # One-use stage only. No state, commands or exports passed to Unity.
            (set -C; printf '%s' "$seq" > "$root/slots.allow")
        done
        mono "$out/StorageTests.exe" "$root" "$out" "$test" | tee "$root/comparison.log"
    done
done
