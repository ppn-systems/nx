# Vietnam PDP Law 91/2025/QH15 + Decree 356/2025/ND-CP — Engineering Obligations

Both in force since 2026-01-01 (replacing Decree 13/2023). This is an engineering distillation of
public law-firm summaries, **not legal advice**; every "verify" item needs counsel sign-off before
launch. Re-check for implementing circulars/amendments.

## 1. Roles

| Deployment | Controller | Processor | Implication |
|---|---|---|---|
| SaaS | Customer organization (school/company) | Nx operator | Data Processing Agreement per organization; Nx processes only on organization instructions |
| Self-host | Customer organization | — | Ship features that let the organization comply |
| Omnichannel contacts (Zalo/FB customers) | Customer organization | Nx operator (SaaS) | Organization must give notice/legal basis; Nx provides tooling |

- Verify: an operator whose core business is personal-data processing services is reported to be
  excluded from the small-enterprise grace (Art. 38) → assume Nx SaaS gets **no** DPIA/DPO exemption.

## 2. Consent & notice

- Consent must be specific, informed, demonstrable; silence/pre-ticked boxes invalid. Store consent
  records: `(organization_id, subject, purpose, version, granted_at, withdrawn_at, channel)`.
- Employee/student chat use is typically under the organization's legal basis (employment/education); the organization
  supplies its privacy notice URL (shown on the first sign-in screen, versioned,
  acknowledgement recorded).
- **Children:** Vietnamese law treats under-16 as children; processing requires parent/guardian
  consent (verify exact age bands and whether the child's own consent is also needed from age 7 —
  Decree 13 did; confirm under 356). Schools are a core market → provisioning must support an
  `is_minor` flag + guardian-consent status, and features may be restricted until consent is recorded
  (TBD: which features).
- Omnichannel: show organization-configurable notice to Zalo/FB contacts on first contact (TBD: auto-reply
  template) and record it.

## 3. Data subject rights (tooling Nx must ship)

- Access/export (shipped, prompt 165): an organization admin holding `compliance.export` creates an export request for one
  member; a worker builds `member-export-<requestId>.zip` (JSON: manifest, profile without password hash, memberships,
  every authored message including recalled rows in files of at most 5,000, attachment metadata only, audit events about
  the member, privacy acknowledgements, device sessions without token hashes) and stores it as a `DataExport` object.
  The admin downloads it through a short-lived presigned URL (audited before the URL is returned) and hands it to the
  subject. The object is deleted after `NX_DSR_EXPORT_TTL_DAYS` (default 7) and the request becomes `Expired`.
  Export is never blocked by a legal hold. Counsel to confirm the export contents.
- Rectify: profile edits; message edit already exists.
- Erase/restrict (shipped, prompt 165): an admin holding the explicit-only `compliance.erase` (Owner, Administrator)
  erases one member after typing the member's e-mail as confirmation (checked again on the server). Erasure is irreversible
  and resumable: the member profile PII, password hash, e-mail (freeing the address), avatar and cover objects, role
  assignments, organization unit assignments, friendships, friend requests, invitations, labels, notification outbox, message
  reactions, push tokens and device names are removed (room membership rows stay so history and sequence accounting are
  intact; a later unit sync drops the member from managed rooms and unit assignment of an erased member is refused), every session is revoked and live connections are dropped. **Authored messages are anonymised, not deleted**
  (owner decision 2026-12-19): message rows, bodies and chat attachments stay byte-identical; clients show "Deleted user"
  (vi-VN "Người dùng đã xoá") driven by the single `member.erased_at` flag. The `member` row stays because messages
  reference it. Erasure is blocked while the organization is under legal hold (`organization.legal_hold`); a room-level
  hold does not block. Customer-contact erasure (kind 3) scrubs the contact and its channel identities and blanks the
  inbound (customer-authored) omnichannel messages; agent replies and internal notes are untouched.
  **Residual data (counsel to confirm):** literal "@Name" mentions and any personal data typed into other people's
  messages are not scrubbed; audit rows keep ids only.
  **TBD (runbook, not built):** a backup restore can resurrect erased PII, so the restore runbook must re-run erasure for
  every `MemberErased` / `ContactErased` audit row dated after the backup.
- Zalo group senders (prompt 317): a person who only wrote in a Zalo group is not a contact, but the provider user id and
  display name are stored on every `omni_message` row they authored. The admin portal's data-requests page creates two more
  kinds through the same queue and packet (`CreateDataSubjectRequest`, kinds 4 and 5): **export** every stored group message
  of one sender on one channel account (`group-sender-export-<requestId>.zip`: manifest, messages, attachment metadata), and
  **anonymise**, which replaces the sender's provider id with a random `erased-sender:<32 hex>` token (Nalix CSPRNG, one
  token per erasure request, applied to every matched message of that run, nothing stored that links it to the original id)
  and removes the stored display name. **Message text and attachments stay** (owner anonymise decision). The administrator
  types the id the data subject states; export needs `compliance.export`, anonymisation `compliance.erase` plus the typed id
  as confirmation, and is blocked by an organization legal hold. The raw provider id lives only on the queued request row
  and in the export zip; the store nulls it on every terminal status, and audit rows carry ids only (the completion audit
  targets the channel account, never the sender). **Residual data (counsel to confirm):** the sender's raw id can still sit in
  `omni_inbound_event.payload` until the 24 hour redactor empties processed events, and a later message from the same person
  is stored under the real id again (no suppression list yet; they can be erased again). A resumed anonymisation may use a
  second token for the rows it still had to change.
  The group participants list (prompt 333) is derived read-only from the same stored sender id and name of inbound group
  messages, adds no stored copy, is gated by `omnichannel.conversation.read` plus conversation visibility, and an anonymised
  sender (name removed, id pseudonymised) is never listed; it is not the provider's full roster.
- Withdraw consent: disables dependent processing (e.g. omnichannel contact marked do-not-process).
- Response deadlines: verify statutory days under Law 91 / Decree 356. The admin request queue (`data_subject_request`)
  ships with `due_at` = request time + `NX_DSR_DUE_DAYS` (default 15, bounded 1 to 90; **default needs counsel
  confirmation**) and an overdue badge in the admin portal.

## 4. Retention

- Retention per data class. Shipped defaults (global, overridable by `NX_RETENTION_*` environment variables; the numbers need
  legal sign-off and must be checked against other VN rules, e.g. cybersecurity log-retention requirements): disappearing
  messages are tombstoned 1 h after `expires_at` (body and attachment columns cleared, row and `seq` kept, attachment object
  deleted through a retry queue); sign-in audit rows and revoked or expired device sessions 365 days; other audit rows 730 days
  (bounded 90-3650 days); ordinary messages and files indefinite; tombstoning history cleared by every member is off unless
  `NX_RETENTION_PURGE_CLEARED_HISTORY=true` (irreversible). Per-organization configuration and the legal-hold setter are not
  shipped yet (`organization.legal_hold` and `room.legal_hold` are honoured by the purge).
- Retention jobs are organization-scoped, batched, idempotent; purge object storage keys too.
- Legal hold flag per organization/room overrides deletion (audited).

## 5. Security incident & breach notification

- Notify the competent authority (MPS / A05) **within 72 h** of discovering an incident likely to
  harm security/order or data subjects' rights (verify form/channel). Processors (Nx SaaS) must
  notify the controller **promptly** (contract: target ≤ 24 h) so the organization can meet 72 h.
- Engineering prerequisites: centralized security logging (auth failures, token reuse, admin
  actions, oversee reads, export, mass download), anomaly alerts, ability to scope impact per organization
  (`organization_id` on every log line), contact list of each organization's DPO/admin, incident runbook + template.
- Token reuse detection and key-compromise rotation (server identity, push/Facebook/Zalo secrets)
  must be executable within hours.

## 6. Cross-border transfer (CB-TIA) & residency

- Moving/processing personal data of people in Vietnam outside Vietnam (including foreign cloud
  storage/platforms) requires a Cross-Border Transfer Impact Assessment dossier filed with MPS
  (reported: within 60 days of starting; update on changes — verify cadence, reported 6-monthly).
- Nx flows that are likely cross-border — all must be in the dossier or removed:
  - Cloudflare R2 (SaaS file storage): R2 has no Vietnam jurisdiction option → treat as cross-border.
    TBD: keep R2 + dossier vs Vietnam-hosted S3-compatible storage for SaaS.
  - SaaS compute/DB location: TBD (Vietnam DC strongly preferred for schools/public sector).
  - FCM / APNs (device tokens, account/room ids; never text),
    Facebook Messenger and Zalo (customer messages transit their platforms),
    error reporting/telemetry vendors (avoid or self-host).
- Self-host on-prem in Vietnam removes Nx-side cross-border flows except push/Facebook/Zalo.
- Also prepare the domestic DPIA dossier (processing impact assessment) for SaaS.

## 7. Sensitive data

- Treat as sensitive (verify list in Law 91): health, biometric, children's data, location,
  financial, political/religious views, etc. Chat can contain any of it → Nx cannot classify content;
  apply sensitive-grade controls platform-wide (encryption at rest, access audit, minimal staff access).
- Operator staff access to customer content in SaaS: prohibited by default; break-glass with customer
  approval + audit.

## 8. Penalties (motivation)

Reported: up to 5 % of prior-year revenue for cross-border violations; up to 10× illicit revenue for
trading personal data; fixed caps (reported up to VND 3 billion) for other violations. Verify.

## 9. Launch checklist (owner: product + counsel)

- [ ] DPA template for SaaS customers; sub-processor list (cloud, R2, FCM, APNs, email).
- [ ] DPIA dossier + CB-TIA dossier filed (SaaS).
- [ ] Privacy notice + consent capture + minor/guardian flow.
- [ ] Export / erasure / retention tooling tested per organization.
- [ ] Breach runbook with 72 h clock, processor→controller notification path.
- [ ] Data-location decision recorded (compute, DB, objects, backups).
