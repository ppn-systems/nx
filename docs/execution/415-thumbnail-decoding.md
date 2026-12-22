# 415 — Sharp thumbnails and honest decode failures

> **Type:** fix
> **Scope:** app
> **Depends on:** none
> **Declared paths:**
> - `ui/Nx.UI.Components/Controls/ThumbnailImage.cs`, `ui/Nx.UI.Components/Media/**`
> - `ui/Nx.UI.ViewModels/Workspace/Timeline/UndecodableImages.cs`
> - `tests/app/Nx.UI.Tests/**`: only tests of the above

## Findings

- Verified (review of PR #539, measured headless): `ThumbnailImage` decodes to a width of 256 DIP. With `UniformToFill` the height decides for a wide picture: 2000×200 decodes to 256×25 and is scaled up about 3.4 times in the 84 px tile of the shared media list. It starts at about 3:1 for 84 px and 4.4:1 for 58 px. The composer tray has the same problem. The converter used before decoded at full size.
- Verified (same review): `ThumbnailDecoder.TryDecodeToWidth` returns `null` for a broken payload and also for `OutOfMemoryException` and `InvalidOperationException`. `ThumbnailImage` records every `null` in `UndecodableImages`, so a passing shortage shows a good picture as a file for as long as its bytes live.

## Tasks

1. With a stretch that fills, decode to a size that covers the tile in both directions, from the picture's header. Keep a limit on the decoded pixels, so that an extreme shape cannot allocate a large bitmap; the thumbnail cache must not mix two sizes of one object.
2. Tell a payload that is not a readable image from a failure of resources, and record only the first. After the second, a later attach tries again.

## Definition of done

- [ ] Tests: a wide and a tall picture in a filling tile are not scaled up, up to the limit; a square one decodes as before; a resource failure is not recorded and a broken payload is. Each fails without the change.
- [ ] The size and layout of every tile are unchanged.
- [ ] Every `Verification` command exits `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
dotnet build app/Nx.Desktop/Nx.Desktop.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- The photo viewer and the profile window, which decode at full size on purpose.
