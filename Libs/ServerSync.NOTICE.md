# Embedded ServerSync

UsefulRunestones vendors `ServerSync.dll` here and merges it into its plugin with ILRepack. Do not install this library as a separate plugin. Normal builds do not fetch or rebuild a moving upstream dependency.

- Upstream: https://github.com/blaxxun-boop/ServerSync/tree/c57c2aa54e07cdcc7630d6068699ea781622323e
- Local source baseline: `valheim-1.0.7-r1` (2026-09-09), original Valheim 1.0.7 Windows client b25185596 / dedicated server b25185644.
- Assembly identity remains `ServerSync, Version=1.0.0.0`; file version `1.0.0.1`. This is a local adaptation, not an upstream release.
- SHA-256 of the shared r1 DLL used since UsefulRunestones 1.0.4 is `B4DD786997F4E90D770F09EF3E9D64154754FE7E8EDFB4841795751895B35846`.
- UsefulRunestones 1.0.3 used a separate build of the same source, SHA-256 `648A6C156209EF12F80F5152615DA744907AD0100CC8349D2131B934750B6D1E`.

The adaptation recompiles `ZRoutedRpc.Everybody` as the new game's constant, uses the equivalent public `ZNet.IsAdmin(string)` at three authorization sites, and queues `PlayerList`, `HistoricalPlayerList`, `AdminList`, and `NetTime` behind buffered `PeerInfo`. This prevents those packets overtaking the message that registers their receivers. Existing wire identifiers, serialization, authorization policy, FIFO/version-marker behavior and public/protected API remain unchanged. The private administrator-file watcher is retained because replacing it with a list getter would lose file-refresh behavior.

The shared reference archive at `integrations/serversync/versions/valheim-1.0.7-r1` contains the fixed `lib/net48/ServerSync.dll`, its checksum in `manifest.json`, and the source. To reproduce the binary, use `Build.ps1 -Target client` with the original inputs listed in `build-inputs.json`.

`ConfigSync.cs` SHA-256: `3EC0BF8370F0D420E73DE0AE6AFDF3FACF786BE20D40560501E84C564F8AECC0`.
Use the common baseline's build-inputs and verification documentation when rebuilding elsewhere; the source archive is not a normal consumer build dependency. Static API/reference checks and isolated buffering tests passed against both original game targets. Real Unity/Mono, multiplayer authentication, multi-mod patch composition and full configuration synchronization still require in-game validation.

## License (upstream MIT-0)

Copyright 2021 Tykea

Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated documentation files (the "Software"), to deal in the Software without restriction, including without limitation the rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is furnished to do so.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
