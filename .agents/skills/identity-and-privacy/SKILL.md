---
name: identity-and-privacy
description: >-
  Nx rules for sign-in, device sessions and tokens, roles and permission nodes
  (RBAC), admin actions on other members, the audit log, personal data under
  Vietnam's PDP law (export, erasure, legal hold, retention) and what may never
  appear in logs, push or audit payloads. Use when adding a permission node or
  role rule, touching authentication or sessions, adding an audited action,
  storing a new kind of personal data, or changing retention. Not for the TOFU
  server-key flow on clients (see avalonia-client and admin-portal).
---

# Identity, permissions and privacy

Owner decisions that apply: D9, D10, D17, and D6 for cryptography.

## Sign-in and sessions

- No self sign-up, no invitation flow, no domain auto-creation (D10). An administrator provisions a member with an initial password that must be changed.
- An unknown organization or e-mail still runs a dummy password verification, so timing does not reveal which accounts exist. Keep that when you touch the sign-in flow.
- While a member has `MustChangePassword`, the session may send only the password change, the sign-out and the revocation of its own device session: `OrganizationScopeMiddleware` lists what is allowed, and the change is allowed whatever the roles grant. The flag travels in the sign-in and resume replies, and clients hold the account on it. The connection joins no realtime or room group and is not an online agent. A new sender of member or group pushes must leave flagged connections out: `ConnectionRegistry.FindConnectionsByMember` does, and `FindAllConnectionsByMember` is only for ending them.
- Server crypto is Nalix only (D6): random bytes from `Csprng`, token hashes with `Keccak256`, comparisons with `BitwiseOperations.FixedTimeEquals`, passwords with `Pbkdf2`, secrets zeroed with `MemorySecurity.ZeroMemory`. The BCL types fail an architecture test under `server/`.
- Session tokens rotate on every authenticate, with a short overlap for the previous token; presenting an older retired token revokes the session. Within the overlap the previous token is answered with its replacement, and each such answer is audited (`SessionTokenReissued`), by owner decision (2026-12-23). The constants are in `DeviceSessionRecord`; do not loosen them without the owner.
- Revoking a session disconnects its live connections and invalidates its push devices after the transaction commits, not inside it.
- `local_data_key_share` is a secret half of the key of the data on a device: one value per member, never changed, deleted by erasure, never logged or exported. Only `GetLocalDataKeyShare` gives it out, to its own member while the database says the organization, member and session are live and no password change is pending. Locking or revoking leaves the row.

## Permissions

Two gates per handler (see `wire-and-handlers` for the attributes): the coarse Nalix `PermissionLevel`, and a permission node checked by `OrganizationScopeMiddleware` or inside the service. The node decides who may do what (owner decision 2026-12-29): a new handler takes the lowest level, and an administrator's rank is asked on top only where a mistake is grave, which today is accounts, roles and erasure.

A service takes its caller check from `server/Nx.Application/Access/CallerAccess.cs`, never its own copy: `RequirePermission` trusts the snapshot of the connection and reads nothing; `RequireActivePermissionAsync` also reads the member and refuses one who is not active. Which of the two a service uses is part of its behaviour; do not swap them on the way past. Rooms have their own guard (`CallerRoomAccessGuard`), which answers an inactive caller `Forbidden` where `RequireActivePermissionAsync` answers `Unauthorized`.

Adding a permission node touches:

1. `contracts/Nx.Contracts.Identity/Roles/PermissionNames.cs`: the name, the one place production code writes a node as text (`PermissionNameGuardTests`); its value never changes, since stored roles hold it. `PermissionNamesTests` lists every one. Then `server/Nx.Domain/Identity/Roles/Permissions.cs`: a member that takes the value, and its entry in the set of all nodes.
2. `SystemRoleCatalog`: which system roles get it. Only system roles are re-synced; custom roles are never touched.
3. `wasm/Nx.Web.ViewModels/Session/AdminPermissions.cs`, when the portal shows or hides something by it.
4. `wasm/Nx.Web.ViewModels/Screens/Access/PermissionCatalog.cs` and its `Perm_*` texts in both portal resx files, for every new node (`PermissionCatalogTests`).
5. The role grant matrix tests in `tests/server/Nx.Application.Tests`.

Rules no test fully covers:

- Explicit-only nodes are never implied by `*` or a prefix wildcard: `compliance.oversee.read` (D10) and the others listed in `Permissions.IsSensitiveExplicitOnly`. A new node that exposes private content or personal data belongs in that list.
- An admin action on another member needs more than the node: the target is in the caller's organization (else `NotFound`), is not the caller, and the caller has strictly higher role priority (`RoleAuthorizationPolicy`); the last active Owner cannot be disabled. Custom roles can never grant above their own priority (anti-escalation, D10).
- Organization admins do not read private rooms or direct messages. Reading messages outside one's membership requires `compliance.oversee.read`, covers channels only (never DMs), goes only through `RoomOverseeService`, and writes its audit row in the same transaction as the read.
- The file library (D12, decided 2026-12-31): the server and the portal list, open and delete files; the server and the portal delete files of messages of chat rooms and of customer conversations. It has two rights, `compliance.file.read` and `compliance.file.delete`: explicit only, held by the Owner system role, and given to others only by a standing owner.
- Its list, its links and its deletion go only through the library's own operations. Each writes its audit row, ids and numbers only, before anything leaves the server. There are no small copies, so every link is a link to the original and is recorded as such.
- The server, not the browser, limits how many files one member may be given in an hour.
- The library never opens a file of a private channel or of a 1-1 message, for anybody: its list gives sender, time, kind and size, with no file name, no place and no other person. Such a file can be deleted. The library is therefore no way past membership. Its figures and filter do name a private channel to who holds `chat.room.administer`, who sees the same name on the page of the chat rooms.
- A file of a staff record and an export of personal data appear in the file library by size and kind only; they are opened and deleted only by their own operations and rights.
- `chat.room.administer` is explicit-only and opens no message. It goes through `RoomAdministrationService` and audits each change, and each view of a private channel's member list, with ids only.
- The staff record nodes `staff.record.read`, `.manage` and `.reveal` are explicit-only, only the Owner system role lists them, and only a standing owner makes, changes (as stored or as saved) or gives a role that carries one, directly or inherited (`RoleAuthorizationPolicy.IsOwnerOnlyRole`). Taking such a role from a member needs only authority over that member. Manage and reveal work only together with read, and a record has no rank: one's own and the owner's are like any other.
- A write that is allowed or refused by looking at the role catalog goes through `RoleCatalogDecision` and hands the store the catalog's `RoleCatalogStamp`; no test catches a new write path that skips it.
- Room-level authority is decided in `RoomAuthorizer`, and administration from outside the room in `RoomAdministrationPolicy`, both in the Domain. Do not re-derive it in a service, in SQL or on the client.
- Organization, member and role always come from the authenticated connection; a value sent by the client is never authority.

## Audit log

- An audit row is written in the same transaction as the change it records.
- It carries ids only: no names, phone numbers or message text (D17). Its detail JSON is written only through `AuditDetailJson` (`server/Nx.Domain/Identity/Audit`), with the key names of `AuditDetailKeys` in the contracts: in the `<Feature>AuditDetail` class beside the services that write it, or in `StoreAuditDetail` when a store builds it. Only those classes use `AuditDetailJson` (`AuditDetailGuardTests`). A method names each value by its type (id, number, date, enum, fixed word), never an object, a dictionary or a text. A key never changes, since old rows keep it; a new one also needs, in the portal, a place in `AuditDetailReader`'s known keys with an `Audit_Detail_<key>` label in both resx files (or a place in its hidden keys, with the reason), and a row in `AuditDetailTableTests`.
- The runtime role can only insert and select audit rows.
- A new action is a new member of `AuditAction` in `contracts/Nx.Contracts.Identity`. The numbers are stored: never renumber or reuse one. The portal needs `Audit_Name_<N>` and `Audit_Sentence_<N>` in both of its resx files and a row in the table of `AuditText` (action, mark, sentence without a name); the enum change also changes `wire-dto-manifest.v1.txt`.

## What never leaves the database (D17)

- Push and notification rows hold ids, counts and a numeric reason. No message text, sender name or file name.
- Logs hold ids, counts and enum values. No message text, file name, phone number, e-mail, name, token, cookie, presigned URL or provider credential. Query text of a search is not logged either.
- Tests that guard this: `LogPrivacyTests` in `tests/server/Nx.Host.Tests`, the helper `LogPrivacy` in `tests/server/Nx.Server.TestDoubles`, and the structure tests named in `omnichannel`. A new payload builder or log site gets a test of the same kind.

## Personal data (PDP)

The legal background, the owner's decisions and the open questions are in `docs/pdp-compliance.md`. The engineering rules:

- Member erasure anonymises; it does not delete messages (owner decision 2026-12-19). The member row stays with its erased flag, message rows and attachments stay unchanged, and clients show a placeholder name. Do not "improve" this by deleting or rewriting messages.
- An organization legal hold blocks erasure and never blocks export. A room-level hold does not block erasure.
- **A new table or column that stores personal data of a member, a customer contact or a Zalo group sender must be added to export and erasure by hand.** A new table fails `PersonalDataCoverageTests` until it has a row in `PersonalDataRegister` (`tests/server/Nx.Application.Tests/Identity/DataSubjects`) for erasure, export and retention; **a new column of a table that already has a row fails nothing**, so correct the row yourself. A row states a statement or a reason you checked in the SQL or the foreign keys; what nothing reaches is open with an issue number, never explained away. The places: `DataSubjectSql.Erasure.cs`, `DataSubjectSql.Export.cs` and `DataSubjectSql.GroupSender.cs` with their stores in `server/Nx.Infrastructure/Persistence/DataSubjects`, the export writers in `Nx.Application` (`MemberExportWriter`, `ContactExportWriter`, `GroupSenderExportWriter`; a section written through `ExportArchive` is listed in the manifest by itself), the double `InMemoryDataSubjectStore`, and the data-subject integration tests. Retention of the new data belongs in `RetentionSql`. State in the PR what the data is for, how long it is kept and how it is deleted.
- A retention bound closes a register cell only when the SQL bounds the life of every row of the table, whatever its state. The runtime role may not delete from some ledgers (check the grants): there the purge empties the personal column instead.
- Staff records (`staff_record` and its rows) belong to the employer, not to the account: erasure only cuts the link (and, after a leaving date, empties phone, contact e-mail and emergency contact) and a member's export holds nothing of them. Their four protected values are ciphertext under `NX_STAFF_RECORD_KEY`, each bound to organization, record, row and field; a reveal writes its audit row before anything is decrypted. A `PostgresException` of their statements quotes row values: only its SQLSTATE may leave the store. An empty password makes no member row: somebody who does not sign in is a staff record alone.
- Retention purge tombstones messages (body cleared, row and sequence kept). Whatever hangs off a message and should disappear needs its own delete in the purge.
- Shipped retention and request-deadline defaults are environment-configurable and still need legal sign-off. Never change a default without an owner decision.
- Operator staff access to customer content in SaaS is prohibited by default; the only exception is break-glass with the customer's approval and an audit record. Do not add an operator-side way to read content without both.
- Files: a presigned URL is issued only after a membership or ACL check on the room or conversation that owns the object (the file library checks its own right instead), and it expires quickly; buckets stay private. Object keys are generated by the server, never from a user's file name or path; the original name is kept as metadata in the database. The files of staff records (purpose 8, `staff_record_file`) have rules of their own: a link to one is issued only by their own audited operations, with `staff.record.reveal` for opening and downloading; the name lives only in `staff_record_file` and, like the uploader's name, is shown only with `manage` or `reveal`; no generic storage request may serve them; and no upload is taken without `NX_STORAGE_ENCRYPTED_AT_REST`.
