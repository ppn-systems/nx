# Vietnam PDP Law 91/2025/QH15 + Decree 356/2025/ND-CP — Engineering Obligations

Both in force since 2026-01-01 (replacing Decree 13/2023). This is an engineering distillation of
public law-firm summaries, **not legal advice**; every "verify" item needs counsel sign-off before
launch. Re-check for implementing circulars/amendments.

## 1. Roles

| Deployment | Controller | Processor | Implication |
|---|---|---|---|
| SaaS | Customer org (school/company) | Nx operator | Data Processing Agreement per org; Nx processes only on org instructions |
| Self-host | Customer org | — | Ship features that let the org comply |
| Omnichannel contacts (Zalo/FB customers) | Customer org | Nx operator (SaaS) | Org must give notice/legal basis; Nx provides tooling |

- Verify: an operator whose core business is personal-data processing services is reported to be
  excluded from the small-enterprise grace (Art. 38) → assume Nx SaaS gets **no** DPIA/DPO exemption.

## 2. Consent & notice

- Consent must be specific, informed, demonstrable; silence/pre-ticked boxes invalid. Store consent
  records: `(organization_id, subject, purpose, version, granted_at, withdrawn_at, channel)`.
- Employee/student chat use is typically under the org's legal basis (employment/education); the org
  supplies its privacy notice URL (shown on the first sign-in screen, versioned,
  acknowledgement recorded).
- **Children:** Vietnamese law treats under-16 as children; processing requires parent/guardian
  consent (verify exact age bands and whether the child's own consent is also needed from age 7 —
  Decree 13 did; confirm under 356). Schools are a core market → provisioning must support an
  `is_minor` flag + guardian-consent status, and features may be restricted until consent is recorded
  (TBD: which features).
- Omnichannel: show org-configurable notice to Zalo/FB contacts on first contact (TBD: auto-reply
  template) and record it.

## 3. Data subject rights (tooling Nx must ship)

- Access/export: per-account export (profile, messages authored, files, sessions, audit about them)
  in machine-readable form; org admin initiates on behalf of the subject.
- Rectify: profile edits; message edit already exists.
- Erase/restrict: account erasure = delete/anonymize profile, external identity bindings, sessions,
  push tokens, contact PII; messages authored → TBD policy (anonymize author vs delete content;
  org-configurable). Erasure log replayed after any backup restore.
- Withdraw consent: disables dependent processing (e.g. omnichannel contact marked do-not-process).
- Response deadlines: verify statutory days under Law 91 / Decree 356; build an admin request queue
  with due dates and status.

## 4. Retention

- Retention per data class. Shipped defaults (global, overridable by `NX_RETENTION_*` environment variables; the numbers need
  legal sign-off and must be checked against other VN rules, e.g. cybersecurity log-retention requirements): disappearing
  messages are tombstoned 1 h after `expires_at` (body and attachment columns cleared, row and `seq` kept, attachment object
  deleted through a retry queue); sign-in audit rows and revoked or expired device sessions 365 days; other audit rows 730 days
  (bounded 90-3650 days); ordinary messages and files indefinite; tombstoning history cleared by every member is off unless
  `NX_RETENTION_PURGE_CLEARED_HISTORY=true` (irreversible). Per-organization configuration and the legal-hold setter are not
  shipped yet (`organization.legal_hold` and `room.legal_hold` are honoured by the purge).
- Retention jobs are org-scoped, batched, idempotent; purge object storage keys too.
- Legal hold flag per org/room overrides deletion (audited).

## 5. Security incident & breach notification

- Notify the competent authority (MPS / A05) **within 72 h** of discovering an incident likely to
  harm security/order or data subjects' rights (verify form/channel). Processors (Nx SaaS) must
  notify the controller **promptly** (contract: target ≤ 24 h) so the org can meet 72 h.
- Engineering prerequisites: centralized security logging (auth failures, token reuse, admin
  actions, oversee reads, export, mass download), anomaly alerts, ability to scope impact per org
  (`organization_id` on every log line), contact list of each org's DPO/admin, incident runbook + template.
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
- [ ] Export / erasure / retention tooling tested per org.
- [ ] Breach runbook with 72 h clock, processor→controller notification path.
- [ ] Data-location decision recorded (compute, DB, objects, backups).
