# 11 — Replace the hand-written S3 SigV4 presigner in the Sidecar with the standard `AWSSDK.S3` client

> **Type:** refactor
> **Scope:** `satellites/sidecar` storage (shared: package configuration, test solution)
> **Depends on:** 1
> **Declared paths:**
> - `Directory.Packages.props`
> - `satellites/Nx.Sidecar/Nx.Sidecar.csproj`
> - `satellites/Nx.Sidecar/Storage/**`
> - `satellites/Nx.Sidecar/Endpoints/PresignEndpoints.cs`
> - `satellites/Nx.Sidecar/Program.cs`
> - `satellites/Nx.Sidecar/Configuration/SidecarOptions.cs`
> - `tests/satellites/Nx.Sidecar.Tests/**`
> - `tests/Nx.Tests.slnx`
> - `docs/execution/11-sidecar-s3-awssdk.md`

## Context

The Sidecar issues short-lived presigned URLs for S3-compatible storage (Cloudflare R2 in SaaS, MinIO for self-host) with a 105-line hand-written AWS Signature V4 implementation. The owner wants a **standard library** instead. `AWSSDK.S3` (v4) targets `net8.0`/`net10.0`, works with any S3-compatible endpoint (`ServiceURL` + `ForcePathStyle`), and presigns locally without a network call. This prompt swaps the implementation behind a small seam, keeps the HTTP contract identical, and proves it against a real MinIO container.

## Findings

- Verified: presigning is done by `S3SigV4Presigner.CreatePresignedUrl(publicEndpoint, bucket, region, accessKey, secretKey, forcePathStyle, method, objectKey, nowUtc, lifetime)` — `satellites/Nx.Sidecar/Storage/S3SigV4Presigner.cs:14-105`, called only from `satellites/Nx.Sidecar/Endpoints/PresignEndpoints.cs:39-55`; options come from `NX_S3_ENDPOINT, NX_S3_PUBLIC_ENDPOINT, NX_S3_BUCKET, NX_S3_REGION, NX_S3_ACCESS_KEY, NX_S3_SECRET_KEY, NX_S3_FORCE_PATH_STYLE` — `satellites/Nx.Sidecar/Configuration/SidecarOptions.cs:46-77`.
- Verified: the URL is signed against the **public** endpoint (`S3PublicEndpoint ?? S3Endpoint`) because clients upload directly — `PresignEndpoints.cs:41`. The lifetime is `StorageDomainPolicy.TicketLifetime`.
- Verified: `AWSSDK.S3` latest is `4.1.100.1` (depends on `AWSSDK.Core [4.1.100.1, 5.0.0)`) with `lib/net10.0` — checked on nuget.org 2026-12-18. The Sidecar is `PublishAot` (`satellites/Nx.Sidecar/Nx.Sidecar.csproj`).
- Verified: no test project covers the Sidecar today (`grep Sidecar tests/*/*/*.csproj` is empty); `Testcontainers.Minio` `4.9.0` is centrally managed — `Directory.Packages.props:52`.
- Verified: prompt 1 also edits `Directory.Packages.props`; this prompt must start after prompt 1 merges.
- Suspected: `AWSSDK.S3` may emit trim/AOT warnings for unused code paths. Check with `dotnet publish -r linux-x64`; only `GetPreSignedURL`/`GetPreSignedURLAsync` is used, which needs no reflection. If the publish shows warnings that cannot be avoided without suppressing analyzers globally, stop and open a `blocked` issue with the warning list instead of adding `<NoWarn>`.

## Tasks

1. Add `<PackageVersion Include="AWSSDK.S3" Version="4.1.100.1" />` (Storage group) to `Directory.Packages.props` and the reference to `Nx.Sidecar.csproj`.
2. Add `Storage/IObjectUrlPresigner.cs` (`string CreatePresignedUrl(string method, string objectKey, DateTimeOffset nowUtc, TimeSpan lifetime)`) and `Storage/AwsS3ObjectUrlPresigner.cs`: one `AmazonS3Client` (singleton) built from `BasicAWSCredentials(accessKey, secretKey)` and `AmazonS3Config { ServiceURL = publicEndpoint, ForcePathStyle = options.S3ForcePathStyle, AuthenticationRegion = region }`; `GetPreSignedURL(new GetPreSignedUrlRequest { BucketName, Key, Verb = PUT|GET, Expires = (nowUtc + lifetime).UtcDateTime, Protocol from the endpoint scheme })`. Map ticket methods exactly as today; an unknown method throws.
3. Register the presigner in `Program.cs` only when `options.HasS3Configured`; `PresignEndpoints` depends on `IObjectUrlPresigner?` and otherwise keeps its exact behavior (dev-local URL in Development, 503 in production).
4. Delete `Storage/S3SigV4Presigner.cs`.
5. New test project `tests/satellites/Nx.Sidecar.Tests` (xUnit; references the Sidecar; add to `tests/Nx.Tests.slnx`):
   - `AwsS3ObjectUrlPresignerMinioTests` (`[Trait("Category","Integration")]`, `Testcontainers.Minio`): create a bucket, presign PUT, upload bytes with plain `HttpClient`, presign GET, download and compare; also with `ForcePathStyle = true` (MinIO requires path style).
   - `AwsS3ObjectUrlPresignerTests`: URL host/path for path-style vs virtual-host style; expiry query reflects the lifetime; secret key never appears in the URL.
   - `PresignEndpointTests` with `WebApplicationFactory`-free minimal hosting (or direct handler invocation): invalid ticket → 401; production without S3 → 503.

## Constraints

- `AGENTS.md`: Sidecar stays the only HTTP surface with exactly the allowed endpoints; S3 buckets private, URLs short-lived; Native AOT with warnings as errors.
- Do not change the presign HTTP request/response shape, ticket verification, or `/healthz`.
- Privacy/security: never log URLs (they carry signatures) or keys; keep the existing log messages (ids only).
- Plausible wrong fix: calling `GetPreSignedURLAsync` against the internal endpoint and rewriting the host to the public one — the signature covers the host and breaks. Sign against the public endpoint as today.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `S3SigV4Presigner.cs` is gone and nothing references it; `AWSSDK.S3` `4.1.100.1` is the only new package.
- [ ] Presigned PUT then GET round-trips bytes against a MinIO Testcontainer.
- [ ] `dotnet publish satellites/Nx.Sidecar/Nx.Sidecar.csproj -c Release -r linux-x64` succeeds with 0 warnings.
- [ ] Every test in Task 5 passes; architecture tests pass unchanged.
- [ ] All `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build satellites/Nx.Sidecar/Nx.Sidecar.csproj -c Release
dotnet test tests/satellites/Nx.Sidecar.Tests/Nx.Sidecar.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
dotnet publish satellites/Nx.Sidecar/Nx.Sidecar.csproj -c Release -r linux-x64
```

## Out of scope

- Server-side object operations (head/delete/lifecycle), multipart uploads, bucket creation in production.
- Changing the local dev storage endpoints or the ticket format.
- Deploy/compose changes (variables are unchanged).
