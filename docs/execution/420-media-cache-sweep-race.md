# 420 — A media cache sweep does not bring back a deleted file

> **Type:** fix
> **Scope:** ui
> **Depends on:** none
> **Declared paths:**
> - `ui/Nx.UI.Storage/MediaDiskCache.cs`
> - `tests/app/Nx.UI.Tests/Storage/MediaDiskCache*.cs`

## Findings

- Reported by CI: `MediaDiskCacheEncryptionTests.TryReadAsync_DifferentScopeKey_ReturnsNull` failed once on windows-latest, on `master` (run 51078377380): `other.Contains(id)` was `true` after `TryReadAsync` had returned `null` for a file that cannot be decrypted.
- Verified by reading: the first call on a cache starts `StartupSweepAsync` in the background. `SweepCore` lists the files, opens each one in `IsLegacyPlaintext`, and at the end `Remember` writes what it listed into `_present`. When `TryReadAsync` deletes a corrupt file after the listing and before `Remember`, the sweep records the deleted file as present. `Contains` answers from `_present`, so the app believes in a file that is gone until the next read or sweep.
- Verified by reading: the opposite order exists too. A file written after the listing is not in `kept`, so `Remember` forgets it; this only costs one look at the disk.
- Not checked: whether on Windows the delete itself can fail or stay pending while the sweep holds the file open in `IsLegacyPlaintext`, which would give the same symptom another way.
- `_approxBytes` is replaced by the sweep's total in the same way. A write that finishes in between is lost from the sum until the next sweep.

## Tasks

1. Show the cause with a deterministic test: hold the sweep between its listing and `Remember` (an internal seam like the existing `ReadLookedAtDisk`), delete through a failed read, let the sweep finish. Settle the Windows question by reading and, if it is real, cover it as well.
2. A sweep never replaces newer knowledge about one id: what a read or a write recorded after the listing wins. Keep `Contains` free of disk access after its first answer.
3. Correct `_approxBytes` for writes and deletes during a sweep if it fits the same mechanism; otherwise state in the PR why the error is harmless.
4. Look through the other tests of this class for a dependence on the startup sweep having finished or not, and remove it.

## Definition of done

- [ ] The new test fails without the fix on every run, and no test waits on a clock.
- [ ] The media cache tests pass 50 times in a row under CPU load.
- [ ] Every `Verification` command exits `0`.

## Verification

```bash
dotnet build app/Nx.Desktop/Nx.Desktop.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- The file format, the size cap, the idle age and who calls the cache.
