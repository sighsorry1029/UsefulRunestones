# Embedded ServerSync

UsefulRunestones vendors `ServerSync.dll` here and merges it into its plugin with ILRepack. Do not install this library as a separate plugin. Normal builds do not fetch or rebuild a moving upstream dependency.

- Upstream: https://github.com/blaxxun-boop/ServerSync/tree/c57c2aa54e07cdcc7630d6068699ea781622323e
- Local source baseline: `valheim-1.0.7-r1` (2026-09-09), original Valheim 1.0.7 Windows client b25185596 / dedicated server b25185644.
- Assembly identity remains `ServerSync, Version=1.0.0.0`; file version `1.0.0.1`. This is a local adaptation, not an upstream release.
- Vendored DLL SHA-256: `648A6C156209EF12F80F5152615DA744907AD0100CC8349D2131B934750B6D1E`.
- Previous DLL SHA-256: `166956302A294E224474B26F4C7D58409084AD3F48BD0AF1FEB7551F229C8F60` (matches the preserved common baseline).

The adaptation recompiles `ZRoutedRpc.Everybody` as the new game's constant, uses the equivalent public `ZNet.IsAdmin(string)` at three authorization sites, and queues `PlayerList`, `HistoricalPlayerList`, `AdminList`, and `NetTime` behind buffered `PeerInfo`. This prevents those packets overtaking the message that registers their receivers. Existing wire identifiers, serialization, authorization policy, FIFO/version-marker behavior and public/protected API remain unchanged. The private administrator-file watcher is retained because replacing it with a list getter would lose file-refresh behavior.

Reproducible source/build inputs are preserved locally under `C:/Users/blizz/.codex/references/valheim/integrations/serversync/versions/valheim-1.0.7-r1/`. This vendored binary was built from `src/ConfigSync.cs`, `src/Properties/AssemblyInfo.cs`, `src/ServerSync.csproj`, `src/global.json`, and the license, copied into this checkout's ignored `obj/ServerSync107Source` directory. Build from that source directory using its pinned SDK and original references:

```powershell
dotnet build ServerSync.csproj -c Debug -p:DeployToGame=false `
  '-p:BepInExCorePath=C:/Program Files (x86)/Steam/steamapps/common/Valheim/BepInEx/core' `
  '-p:GameManagedPath=C:/Users/blizz/.codex/references/valheim/snapshots/client-b25185596-windows-x64-20260909T131109Z/original/valheim_Data/Managed'
```

`ConfigSync.cs` SHA-256: `3EC0BF8370F0D420E73DE0AE6AFDF3FACF786BE20D40560501E84C564F8AECC0`.
Use the common baseline's build-inputs and verification documentation when rebuilding elsewhere; the source archive is not a normal consumer build dependency. Static API/reference checks and isolated buffering tests passed against both original game targets. Real Unity/Mono, multiplayer authentication, multi-mod patch composition and full configuration synchronization still require in-game validation.

## License (upstream MIT-0)

Copyright 2021 Tykea

Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated documentation files (the "Software"), to deal in the Software without restriction, including without limitation the rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is furnished to do so.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
