# Synthetic single-match store

Headless Mono only. Use a private, existing local directory with cooperating writers and a stable path. `flock` is advisory, not a security boundary. Keep `libslots` beside `Storage.dll`. The native shim uses the target OS headers, directory-relative operations and negative errno returns. No network filesystems, power-loss guarantee, Darwin full drive flush, device support or season format is implied.

- Dispose every handle, including failed opens. Inspect `.Result.Reason` before using `.State`. `Open(path)` never creates a match. Only `Create(path, initial)` initializes absent slots. A/B are big-endian uint64 generation, unchanged match-test bytes, then raw SHA-256 of the prefix and body. A checksum is not authentication. Temporary files are never candidates; preserve failed writes for inspection.
- `Submit(Command)` and `Submit(PitchRequest)` are synchronous. Do not advance the client until the returned result is `ok` at `ack`. A rejection keeps the committed snapshot. Disposal stops admission and waits for in-flight work. Do not rely on exit callbacks.
- Storage errors freeze the lane. After disposal, pass a surviving uncertain result to `Open(path, result)` to compare the exact attempted bytes or previous generation, digest and command history. Without a receipt a fresh process cannot infer ACK delivery. Both reopen paths recheck both slots and sync the selected file and directory. Never automatically replay a request. Treat `media` as a hard stop: preserve the directory for external investigation. The quarantine marker is best effort; if the medium cannot persist a marker, a caller must retain the incident outside that volume. A successful later sync is not proof of repair.
- With `confirmationRequired`, present `.Recovery` (including order, generation, seq and digest). Only after explicit confirmation call `RecoverTo(newPath, confirmedGeneration, confirmedDigest)` with a separate empty directory. Use the returned handle, not the frozen source. No in-place repair. No recovery fallback for access errors, unsupported versions, excessive size or conflicting valid peers.

On EIO, `Result` keeps the first failing `Stage`, `Errno` and `media` reason through close, quarantine and disposal. Record this incident outside the affected volume even if a later diagnostic open succeeds. The `compound` test binary injects read or write EIO, then ENOSPC on file close, marker creation and directory close. Each descriptor is closed once.

Run from the repository root with Mono, a C compiler and Python 3:

```sh
mkdir -p .check
mcs -langversion:6 -checked+ -warnaserror+ -target:library -out:.check/Engine.dll src/Soondot.Baseball/Simulation/*.cs
bash tests/Soondot.Baseball.Tests/Storage/build.sh .check
python3 -u tests/Soondot.Baseball.Tests/Storage/replay.py .check/StorageTests.exe
```

The external executable shares synthetic fixture helpers, not engine internals. The parent compares each complete export with an uninterrupted simulation. It checks child PID, nonce, stage and published generation/seq over a pipe before signaling only that child. Kill tests bracket operations; they do not claim interruption inside a syscall. Separate probes inject errno at the managed/native boundary, truncate a real temporary file or lose a response after success. They do not fill the disk or damage hardware.
