# Security Policy

## Reporting a Vulnerability

Please **do not** report security vulnerabilities through public GitHub issues.

Report vulnerabilities privately via **GitHub Security Advisories** on `ppn-systems/nx`, or contact the maintainer (`@phcnguyen`) directly. Include:

- Affected component (`Nx.Host`, `Nx.Sidecar`, `Nx.Connector.*`, `Nx.Socket`, `Nx.Contracts.*`)
- Steps to reproduce or proof of concept
- Potential impact (cross-organization access, auth bypass, key pinning bypass, PII/token exposure)

## Security Baselines

- **Transport & storage:** Nalix X25519 + ChaCha20-Poly1305 / TLS in transit; encryption at rest for PostgreSQL and private S3/R2/SeaweedFS buckets (short-lived presigned URLs only).
- **Server identity:** Clients confirm the server key fingerprint on first connect (TOFU) and pin the server public key (`AllowTofu = false`) afterwards.
- **Tenant isolation:** Fail-closed `organization_id` scoping on every query and realtime group.
- **Push & log privacy:** Push payloads and logs must never contain message text, attachment contents, tokens, or PII.
- **Compliance:** Designed for Vietnam Personal Data Protection Law 91/2025 and Decree 356/2025.
