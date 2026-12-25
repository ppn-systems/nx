# Prompt 629: the server keeps the second half of the key of the data on a device

- Type: `feat`
- Scope: `identity`
- Depends on: none. The client part is prompt 630 and comes later; nothing in the app uses this yet, so say so in the PR body.
- Owner request 2026-12-25: a member whom an administrator locked must not be able to read the data on the device any more, also without a network.

**Declared paths**

```
contracts/Nx.Contracts.Identity/
server/Nx.Domain/Identity/, server/Nx.Application/Identity/, server/Nx.Abstractions/
server/Nx.Infrastructure/Migrations/, server/Nx.Infrastructure/Persistence/
server/Nx.Handlers/, server/Nx.Host/          (handler, registration, allowed packets)
socket/Nx.Socket/
tests/                                        (including golden files and files pinned to the migration set)
.agents/skills/identity-and-privacy/SKILL.md
docs/execution/629-server-half-of-the-local-data-key.md
```

## Findings

1. The local database and the media cache are encrypted with a 32-byte key in `db.key`, wrapped by the secure store of the operating system. Everything needed to open it is on the device. `RestoreAccountAsync` opens the database and shows it before the server is asked. A locked member who stays offline goes on reading all that was synced.
2. Signing in and resuming are refused for a locked member and for a revoked session. What the server gives out only after them cannot be had by either.

## Decided

- One random 32-byte value per member, `local_data_key_share`, in a table of its own with `organization_id`, made with Nalix `Csprng` at the first request and never changed. Two first requests at once get the same value. It opens nothing alone: the device's own wrapped key is needed too.
- New packet pair `GetLocalDataKeyShare` / reply in a free identity opcode pair: encrypted, no parameters, answers for the caller of the session only, rate-limited. Only an authenticated, active member gets it, read from the database at that moment and not from what the connection remembers. A member who must change the password first does not get it until then; the client can wait.
- Locking a member, revoking a session and signing out change nothing in the table: the lock works because nobody without a valid sign-in gets the value, and an unlocked member reads their data again.
- Erasing a member's personal data deletes the value. It is not in the member export: say there that it exists, without the value.
- The value is a secret: never in a log, audit entry, exception text, `ToString` or push payload; the buffers are zeroed where the code owns them. No administrator and no other packet can read it.
- `Nx.Socket`: a client method that returns the bytes, or says apart that the server refused, that there was no answer, and that the reply was malformed (wrong length).
- Migration `0052`. Row-level security as for the other member tables, and only the rights the runtime role needs.

## Definition of done

- [ ] PostgreSQL tests: created once, stable afterwards, two first requests at once, two organizations, two members, erasure deletes it, the runtime role cannot do more than decided.
- [ ] Tests over a real connection: active member; locked while the connection is open; a revoked session; before sign-in; password change pending; the value equals the one after signing in again and on a second device.
- [ ] A test that no log line of a request holds the value.
- [ ] Wire goldens and the files pinned to the migration set are updated.
- [ ] `identity-and-privacy` says in at most three lines what the value is and who gets it.

## Constraints

Read `wire-and-handlers`, `postgres-and-tenancy`, `identity-and-privacy`, `csharp-conventions` and `testing`. No `System.Security.Cryptography` under `server/`.

## Verification

Build `server/Nx.Host` and `socket/Nx.Socket`; run the test projects of what was touched and `Nx.Architecture.Tests`. Say what only CI ran.

## Out of scope

Everything under `app/` and `ui/` (630), a value per device, changing the value, deleting data from afar.
