set -euo pipefail
out=$1
src=src/Soondot.Baseball/Storage
case $(uname -s) in
    Darwin) link=-dynamiclib; ext=dylib ;;
    Linux) link=-shared; ext=so ;;
    *) exit 1 ;;
esac
cc -std=c11 -Wall -Wextra -Werror -fPIC "$link" "$src/slots.c" -o "$out/libslots.$ext"
compile() { mcs -langversion:6 -checked+ -warnaserror+ -r:"$out/Engine.dll" "$@"; }
compile -target:library -out:"$out/Storage.dll" "$src"/*.cs
compile -main:StorageTests -r:"$out/Storage.dll" -out:"$out/StorageTests.exe" tests/Soondot.Baseball.Tests/{Simulation,Storage}/*.cs
