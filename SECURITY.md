# Security Policy

## Reporting a Vulnerability

Please **do not** report security vulnerabilities through public GitHub issues.

Report vulnerabilities privately via **GitHub Security Advisories** on `ppn-systems/nx`, or email [ppn.system@gmail.com](mailto:ppn.system@gmail.com). Include:

- Affected component (`Nx.Host`, `Nx.Sidecar`, `Nx.Connector.*`, `Nx.FCM`, `Nx.Satellites.*`, `Nx.Socket`, `Nx.Socket.Sessions`, `Nx.Contracts.*`, `Nx.Web`)
- Steps to reproduce or proof of concept
- Potential impact (cross-organization access, auth bypass, key pinning bypass, PII/token exposure)

## Security Baselines

- **Transport & storage:** Nalix X25519 + ChaCha20-Poly1305 / TLS in transit; encryption at rest for PostgreSQL, `age`-encrypted off-site database backups, and private S3/R2/SeaweedFS buckets (short-lived presigned URLs only). No E2EE.
- **Server identity:** Native clients confirm the server X25519 key fingerprint on first connect (TOFU) and pin the public key (`AllowTofu = false`) afterwards. The admin portal uses a pre-pinned `Server:PublicKeyHex` when configured, or falls back to the same TOFU confirmation flow stored per server in the browser (a key change is a hard mismatch error).
- **Tenant isolation:** Fail-closed `organization_id` scoping on every query and realtime group, enforced with PostgreSQL row-level security under the non-privileged `nx_runtime` role.
- **Push & log privacy:** Push payloads and logs must never contain message text, attachment contents, tokens, phone numbers, or other PII. Notifications the desktop app raises itself are not pushes: they name the sender and show the text unless the member hides it or the app is locked, and are removed when the message is recalled.
- **Compliance:** Designed for Vietnam Personal Data Protection Law 91/2025 and Decree 356/2025 (see [docs/deploy/breach-notification-runbook.md](docs/deploy/breach-notification-runbook.md)).
