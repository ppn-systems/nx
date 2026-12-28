<div align="center">

<img src="docs/assets/logo.png" alt="Nx Logo" width="96" height="96" />

# Nx

**Private internal team chat and unified customer inbox for modern organizations.**

Work across teams in one secure workspace while managing Zalo and Facebook Messenger conversations side by side — on desktop, mobile, and the web admin portal.

[Overview](#why-nx) · [Screenshots](#screenshots) · [Features](#features) · [Platforms](#platforms) · [Security & Privacy](#security--privacy) · [Documentation](#documentation)

</div>

---

## Why Nx?

Teams often split conversations across personal chat apps, scattered customer pages, and disconnected tools. **Nx** brings internal collaboration and external customer care together in one fast, private workspace designed for organizations in Vietnam and beyond.

- **One workspace per organization** — Every company gets its own completely isolated space. Members only communicate with colleagues inside their organization and customers who reach out through connected channels.
- **Internal chat + customer inbox together** — Switch seamlessly between team channels, direct messages, and customer inquiries from Zalo and Facebook Messenger without juggling apps.
- **Built for Vietnamese teams** — Vietnamese and English interfaces, smooth Vietnamese typing (Telex/VNI), and accent-insensitive message search so you can always find what you need quickly.
- **Security and privacy first** — Your organization owns its workspace, verifies its server identity on first sign-in, and controls who can access every channel, role, and conversation.

---

## Screenshots

> Screenshots below are captured from the Nx desktop preview, mobile preview, and web admin portal (Light & Dark themes).

### Internal Team Chat

Collaborate in direct messages, public announcements, and private project channels with pinned messages, inline replies, emoji reactions, read receipts, mentions, and shared media/files.

| Dark Mode | Light Mode |
| :---: | :---: |
| ![Nx Internal Chat - Dark Mode](docs/assets/screenshots/02-internal-chat-dark.png) | ![Nx Internal Chat - Light Mode](docs/assets/screenshots/03-internal-chat-light.png) |

### Unified Omnichannel Inbox

Handle customer messages from **Zalo** and **Facebook Messenger** in one shared inbox. Merge duplicate profiles, assign teammates, categorize with labels, reply faster with quick-reply templates, and leave private internal notes customers never see.

| Light Mode | Dark Mode |
| :---: | :---: |
| ![Nx Omnichannel Inbox - Light Mode](docs/assets/screenshots/04-omnichannel-light.png) | ![Nx Omnichannel Inbox - Dark Mode](docs/assets/screenshots/04b-omnichannel-dark.png) |

### Mobile Experience & Web Admin Portal

Stay responsive on the go with a compact mobile layout, and manage accounts, roles, connected channels, active devices, and audit history from the dedicated browser-based admin portal.

| Mobile Chat | Admin Portal (Light) | Admin Portal (Dark) |
| :---: | :---: | :---: |
| <img src="docs/assets/screenshots/05-mobile-chat-light.png" alt="Nx Mobile Chat" width="230" /> | <img src="docs/assets/screenshots/06-admin-portal-light.png" alt="Nx Admin Portal - Light Mode" width="380" /> | <img src="docs/assets/screenshots/06b-admin-portal-dark.png" alt="Nx Admin Portal - Dark Mode" width="380" /> |

### Secure First-Time Connection & Sign-In

Connect directly to your organization's server, verify its security code on first visit so you always know you are talking to the right workspace, and sign in with an admin-issued work account.

| 1. Choose Server | 2. Verify Server Security Code | 3. Sign In |
| :---: | :---: | :---: |
| ![Choose Server](docs/assets/screenshots/01-choose-server-dark.png) | ![Verify Server](docs/assets/screenshots/01b-choose-server-tofu-dark.png) | ![Sign In](docs/assets/screenshots/01c-choose-server-signin-dark.png) |

---

## Features

### Internal Team Chat

- **Direct messages & channels** — 1-on-1 chats, organization-wide public channels, private team rooms, and automatic groups for departments, classes, or campuses.
- **Rich everyday messaging** — Inline quote-replies, emoji reactions, message editing and recall, read receipts, typing indicators, `@member` / `@all` mentions, drafts, and pinned messages.
- **Files & media** — Share photos, videos, and documents with preview galleries organized per conversation.
- **Search & organization** — Fast Vietnamese-aware search (with or without diacritics), unread filters, custom labels, contacts directory, and friend/group invitation controls inside your organization.
- **Audited oversee mode** — Authorized compliance roles can review conversations in read-only mode with full audit visibility.

### Customer Inbox (Omnichannel)

- **Multi-channel support** — Connect **Facebook Page Messenger** and **Zalo** personal accounts into a single shared agent inbox.
- **Team coordination** — Assign conversations manually or auto-distribute them by round-robin or workload.
- **Customer context** — Unified customer profiles (merging Zalo and Facebook identities), tags, private amber internal notes, and quick replies.
- **Agent-initiated Zalo tools** — Support for existing Zalo group chats (viewing participants and replying), individual friend requests and phone lookups with daily safety limits, and optional pin/mute/unread sync.

### Organization Administration

Dedicated **Nx Admin** web portal for administrators only — keeping day-to-day chat separate from sensitive controls:

- Pre-provision and manage member accounts (no open public sign-up).
- Create custom roles and fine-grained permissions with escalation protection.
- Organize teams and units for automatic group membership.
- Connect and monitor external messaging channels (including QR login for Zalo).
- Review active device sessions, revoke lost devices, inspect audit logs, and handle personal data requests.

---

## Platforms

| Platform | Experience |
| :--- | :--- |
| **Windows & macOS** | Full desktop workspace with multi-server support, light/dark themes, keyboard shortcuts, and screenshot capture |
| **Android & iOS** | Native mobile apps with push notifications and offline message caching |
| **Web Browser** | Dedicated organization admin portal (**Nx Admin**) with automatic light/dark mode and silent updates |

---

## Security & Privacy

- **Strict organization isolation** — Data is strictly separated per organization; cross-organization messaging and contact discovery are not allowed.
- **Verified server identity** — Apps display a security verification code on first connection and remember your server's identity afterwards, alerting you if it ever unexpectedly changes.
- **Encrypted in transit & at rest** — Connections, local device caches, backups, and stored media are protected with strong modern encryption. *(Nx does not use end-to-end encryption so organizations can search history, keep audit records, and manage shared customer inboxes.)*
- **Private notifications** — Push alerts never include message text, file names, customer names, or phone numbers. The desktop app's own notifications name the sender and show the message; members can hide the message.
- **Compliance-ready** — Built with Vietnam's Personal Data Protection Law **91/2025** and Decree **356/2025** in mind, including retention controls, audit logs, and data request workflows.
- **Transparency on Zalo personal accounts** — Connecting personal Zalo accounts carries platform Terms-of-Service risk and involves personal data. Nx enforces manual, rate-limited workflows and masks sensitive details by default; bulk messaging, bots, auto-replies, and contact scraping are strictly excluded.

---

## Documentation

For administrators, operators, and contributors:

- **[Deployment Guide](docs/deploy/README.md)** — Production, staging, backup, and self-hosting operations (Vietnamese)
- **[Architecture](ARCHITECTURE.md)** — System topology and design principles
- **[Security Policy](SECURITY.md)** — Reporting vulnerabilities and security baselines
- **[Contributing](CONTRIBUTING.md)** — Repository layout, local setup, and contribution rules
- **[Client Secret Storage](docs/client-secret-storage.md)** — How local sessions and encryption keys are protected on each OS

---

<div align="center">

© 2026 PPN Systems. Licensed under the [Business Source License 1.1 (BSL 1.1)](LICENSE) (converts to Apache License 2.0 on **2030-12-21**). For commercial production licensing, contact [ppn.system@gmail.com](mailto:ppn.system@gmail.com).

</div>
