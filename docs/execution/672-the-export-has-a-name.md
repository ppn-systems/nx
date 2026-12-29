# 672 — The export of a person's data has a name

- **Type:** fix
- **Scope:** the file name of a data export downloaded in the portal
- **Depends on:** nothing. PR #881 (668) runs at the same time and keeps `DataSubjectExportDownloadSnapshot.FileName`.
- **Declared paths:** `satellites/Nx.Sidecar/Storage/`, `satellites/Nx.Sidecar/Endpoints/`, `server/` where the ticket is made, `wasm/`, `socket/`, `tests/`, `tests/architecture/Nx.Architecture.Tests/DeadMemberAllowList.cs`

## Findings

- `AwsS3ObjectUrlPresigner` signs a download with `Content-Disposition: attachment` and no file name. The key of an export has no extension, so the browser saves a file named by an id, without `.zip`, that does not open with a double click.
- The server already works out a name and sends it (`GetDataSubjectExportDownloadReply.FileName`); the portal does not read it, and a page cannot rename a download from another origin.

## Decided

1. The name travels in the signed URL as the file name of `Content-Disposition`, so that the browser uses it. Take the smallest way that keeps the Sidecar's part free of guesses: the name belongs to the signed ticket, or follows from content type and key. Whatever is chosen, a member's text can never reach the header unescaped.
2. The name holds no personal data: no person's name, e-mail or phone number, because it ends up in download lists. If today's `FileName` holds any, change that.
3. If the portal then has no use for `FileName`, it leaves the reply and the allow-list. Raise no wire version.
4. Downloads of the chat app do not change.

## Definition of done

- A test on the signed URL: the name, with an extension; a name with quotes, line breaks or non-ASCII letters cannot break the header; other downloads as before.
- A ticket whose name was changed by hand is refused, if the name is part of it.
- The path is tried once against an S3-compatible store or a fake that answers with the overridden header; say which.

## Constraints

- D3: no new endpoint. D7: the bucket stays private and the lifetime of URLs does not grow.

## Verification

`Nx.Sidecar.Tests`, `Nx.Host.Tests`, `Nx.Application.Tests`, `Nx.Web.Tests`, `Nx.Contracts.Tests`, `Nx.Architecture.Tests`.

## Out of scope

The content of the export.
