# 634 — The connectors can write files to Cloudflare R2

- Type: `fix(satellites)`
- Scope: the one write of the shared bucket client
- Depends on: nothing. Urgent: production loses every inbound picture. 631, 632 and 633 run in parallel and share no path.
- Declared paths:
  - `satellites/Nx.Satellites.Media/S3MediaBlobStore.cs`
  - `tests/satellites/**`
  - `docs/execution/634-connectors-can-write-to-r2.md`

## Findings (master bd2cbf21, production 0.0.5 with an R2 bucket)

1. A picture a customer sends arrives as the text `[chat.photo]`, and no customer has a profile picture. Both need the connector to write a file to the bucket. Reading works: pictures agents send are delivered.
2. `S3MediaBlobStore.PutAsync` sets `DisablePayloadSigning = false` and leaves the rest to `AWSSDK.S3` 4.1.100.1. For a stream, the SDK then signs in chunks and adds a checksum trailer by default.
3. Cloudflare's page for the .NET SDK says R2 "does not currently support the Streaming SigV4 implementation used by AWSSDK.S3" and tells callers to turn it off (https://developers.cloudflare.com/r2/examples/aws/aws-sdk-net/). Its example is for version 3 of the SDK.
4. Files the app uploads go through a presigned URL and never take this path, so nothing else showed the fault. No test looks at what the client puts on the wire.

The cause is read from code and documentation; the production log was not available. The connector logs 5435 with the bucket's answer when this happens.

## Decided

1. The request carries one plain body: no `aws-chunked` encoding, no streaming signature, no checksum trailer. The body's SHA-256 is signed (`x-amz-content-sha256` is the hash in hex). That works over HTTPS and over the plain HTTP of a self-hosted SeaweedFS, where an unsigned body is refused by the SDK. Set it through the SDK's own options (`UseChunkEncoding`, the checksum calculation of the client's config); look the options up for version 4 before you choose.
2. The answer is not refused for a missing checksum either.
3. Everything else of the class stays: errors, cancellation, `NX_S3_SSE`.
4. The bytes are already in memory, so hashing them first costs no second read.

## Definition of done

1. A test sends a real `PutAsync` to a local listener and asserts the raw request: method and path, `Content-Length` equal to the bytes, `x-amz-content-sha256` equal to the body's hash, no `Content-Encoding: aws-chunked`, no `x-amz-decoded-content-length`, no `x-amz-trailer`, the body byte for byte. It fails on master; give that output.
2. The same with an empty body, with more than one chunk of the SDK (over 128 KiB), path style on and off, and with `NX_S3_SSE` set.
3. `GetAsync` and `DeleteAsync` against the same listener send nothing that R2's S3 page lists as unsupported.
4. The Zalo and Messenger rehoster tests pass unchanged.
5. Native AOT: publish the Zalo connector if the environment can, else say that CI does it.

## Constraints

- No new package or version, no new setting, no retry policy of our own.
- No test talks to a real bucket.

## Verification

The satellites' tests and `Nx.Architecture.Tests`, each with its result.

## Out of scope

Pictures already lost: the provider's address was not kept. Repeating a failed download for Zalo.
