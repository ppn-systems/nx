# Prompt 637: a file that was uploaded cannot be replaced through its upload link

- Type: `fix`
- Scope: `storage`
- Depends on: nothing. In parallel: 630 (PR 819) and 636 touch the client, not these files.

**Declared paths**

```
satellites/Nx.Sidecar/
app/Nx.Shell/Services/Storage/
app/Nx.Shell/Serialization/SidecarClientJsonContext.cs
server/Nx.Infrastructure/Storage/
server/Nx.Application/Storage/
server/Nx.Domain/Storage/
tests/satellites/Nx.Sidecar.Tests/
tests/app/Nx.UI.Tests/Storage/
tests/server/Nx.Application.Tests/
tests/server/Nx.Server.TestDoubles/
docs/deploy/
docs/execution/637-an-uploaded-file-is-final.md
```

## Findings

1. An upload link (`AwsS3ObjectUrlPresigner.CreatePresignedUrl`, PUT) can be used any number of times. Its lifetime starts when the Sidecar answers (`PresignEndpoints`: `nowUtc + StorageDomainPolicy.TicketLifetime`), not at the ticket's end, so a ticket exchanged late lives almost twice as long.
2. `StorageService.CompleteUploadAsync` checks type and size once and commits. Until the link ends the uploader can put other bytes of the same size and type under the same key. Colleagues and customers then get a file that is not the one that was sent, and nothing records it.
3. `SidecarStorageHttpClient.PutAsync` sends the type and length only. The host's own writer (`SidecarStoredObjectWriter`, data exports) uses the same links.
4. `AwsS3ObjectUrlPresignerS3CompatTests` already runs such links against a real S3 server in CI.

## Decided

- An upload link writes a key once: `If-None-Match: *` is part of its signature, so that a request without the header is refused and one for a key that exists gets 412. Amazon S3 and Cloudflare R2 document this header for PUT.
- Which header a client must send is told by the Sidecar's answer (`PresignResponse`), not known by heart in the app. The app and the host's writer send it.
- 412 on the client's own retry means that an earlier attempt arrived although its answer was lost: the app goes on to complete the upload, where the server checks the object as today. It never counts as a refusal by itself.
- A link never outlives its ticket: its end is the earlier of the ticket's end and now plus the lifetime. The same for downloads, unless a test shows that a reader needs more.
- The development store without S3 (`LocalObjectStorageEndpoints`) behaves the same.
- Measure SeaweedFS 4.58, the image in `deploy/`, in the S3 compatibility test, with a signed PUT, and two at the same moment. If it ignores the header, say so, and close the gap for every store on the server side instead: read the object's ETag at completion, keep it nowhere new, and stop with a `blocked` issue that describes what a server-side copy to a second key would need. Do not add a setting that turns the protection off.
- Older apps are not supported (no released version has to keep working).

## Definition of done

- [ ] Against the real S3 server in CI: a second PUT through the same link gets 412 and the first bytes stay; a PUT without the header is refused.
- [ ] The app completes an upload whose first answer was lost; it reports a real refusal (403) as before.
- [ ] A data export is still written and downloaded.
- [ ] A link of a ticket with 30 s left ends in 30 s.
- [ ] `docs/deploy/` says in one place what an S3 store must support, and corrects the example at the `NX_S3_SSE` line: Amazon S3 encrypts by default, the header matters only where a bucket policy asks for it.

## Constraints

Read `csharp-conventions`, `testing`, `deploy-and-ci` and `postgres-and-tenancy`. No wire packet, migration or new endpoint (D3). No key, link or file name in logs.

## Verification

Nx.Sidecar.Tests, Nx.UI.Tests, Nx.Application.Tests, Nx.Architecture.Tests; an AOT publish of the Sidecar if the environment can.

## Out of scope

The connectors' own media store; files of deleted rooms in the quota; bucket lifecycle rules.
