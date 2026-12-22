# Facebook Page Messenger

Scope: messages on Facebook Pages only. No comments, no Instagram (D14).

## Webhook (the only platform webhook, D3)

- `satellites/Nx.Sidecar` verifies `X-Hub-Signature-256` over the raw request bytes before it parses anything or touches the database, and rejects a mismatch.
- It stages the event and acknowledges only after the staging commit.
- An event for an unknown Page stages nothing and is still answered with success, so that Meta does not retry forever.
- The Sidecar only stages. The connector `Nx.Connector.Messenger` sends outbound messages, re-hosts inbound media and decrypts the Page token.

## Identity

- A PSID is scoped to one Page. Never use it as an identity across Pages or organizations.
- A Page can be connected to one organization in the whole deployment.

## Page token

- Write-only: the administrator pastes it in the portal, where it lives only in the dialog field until the request is sent. It is never returned, logged, audited or put in a notification.
- It is stored encrypted. Its key reaches only the Host and the Messenger connector (`MessengerDeploymentWiringTests`); the Host itself makes no HTTP call.
- When downloading media, never send the token to a CDN host. Downloads go through the guarded downloader in `satellites/Nx.Satellites.Http`.

## Not built: the 24-hour window

Meta allows free-form replies within 24 hours of the customer's last message, and a human-agent tag for up to 7 days. The owner intends Nx to respect this, but no code enforces it today. A task that touches outbound Messenger delivery should say so in its PR; implementing the window is its own prompt. Retired message tags must not be implemented.

## Operations notes

The operator subscribes the Page to the app's webhook by hand, and when a Page uses several Messenger apps, Nx must be the primary one or messages do not arrive. Setup is described in `docs/deploy/messenger-webhook.md`.
