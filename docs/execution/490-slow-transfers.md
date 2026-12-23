# 490 — A file within the limit arrives on a slow connection too

> **Type:** fix
> **Scope:** client storage
> **Depends on:** none
> **Declared paths:**
> - `app/Nx.Shell/Services/Storage/**`
> - `app/Nx.Shell/Services/Session/SocketWorkspaceSession.cs` (construction of the client only)
> - `tests/app/Nx.UI.Tests/**`

Read the `avalonia-client`, `csharp-conventions` and `testing` skills first.

## Finding

`SidecarStorageHttpClient` is built with one `HttpClient` whose `Timeout` is 60 s. That limit covers the whole upload (`PutAsync`) and the whole download (`GetAsync` buffers the body). The client accepts files up to 50 MB, which needs about 7 Mbit/s kept up for a minute. On a slower line the upload is cut off at 60 s, the message ends as "not confirmed", and sending again starts from the first byte and fails in the same way. A receiver on such a line can never open the file either.

## Tasks

1. A transfer fails when it makes no progress, not when it takes long: no bytes moved for a fixed time (60 s is a sensible start) ends it; a transfer that keeps moving goes on. Asking for the presigned URL, and waiting for the answer after the last byte is sent, keep a fixed limit.
2. Upload: count progress as the body is written to the connection. A single write of the whole array is not progress; write it in chunks, without copying the file.
3. Download: read the body as a stream after the headers, and reject a body larger than the size limit the client accepts instead of buffering without end. Do not allocate more than one copy of a normal file.
4. A presigned URL has a lifetime. Find it in `satellites/Nx.Sidecar` (read only) and say in the PR what happens to a transfer that started in time and ends after it. If the total time must be bounded, bound it generously and derive it from the size.
5. The caller still sees a cut transfer as today, and a cancellation by the user still ends it at once.

## Constraints

- No server, wire or sidecar change. No resume or multipart upload.
- Use `TimeProvider` for the stall limit so that the tests do not wait for real.
- No URL, ticket or file name in a log line.

## Definition of done

- [ ] Tests with a slow handler or stream: an upload and a download that take longer than 60 s in small steps succeed; one that stalls ends after the stall limit; both fail on the old code.
- [ ] Tests: cancelling ends either at once; an oversized body is refused; a failed transfer writes nothing to the cache.
- [ ] `Nx.UI.Tests` and `Nx.Architecture.Tests` pass.

## Verification

Build `app/Nx.Shell/Nx.Shell.csproj` and run the two test projects above, one `dotnet` command at a time, with the flags in `AGENTS.md`.

## Out of scope

- A progress bar, resuming, compressing images, changing the 50 MB limit.
