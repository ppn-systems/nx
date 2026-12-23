# 491 — A push that is no longer worth showing is not delivered hours later

> **Type:** fix
> **Scope:** push
> **Depends on:** none
> **Declared paths:**
> - `satellites/Nx.FCM/**`
> - `docs/deploy/push-providers.md`
> - `tests/satellites/Nx.FCM.Tests/**`

Read the `csharp-conventions`, `identity-and-privacy` and `testing` skills first.

## Finding

The worker fails a push that has waited longer than one hour (`PushWorker.MaxJobAge`): it is no longer worth showing. That rule ends when a provider accepts the push. The requests carry no lifetime: `FcmSender.BuildBody` writes only `priority` and `channel_id` for Android, `ApnsSender` sends only the topic, push type and priority, and `WnsSender` sends no time to live. The provider then applies its own default. A phone that was off for a weekend may show a long row of old notifications, for messages that were read elsewhere or recalled since.

## Tasks

1. Read the current provider documentation for the lifetime of a message (FCM HTTP v1 `android.ttl`, APNs `apns-expiration`, the WNS time-to-live header), what the default is, how each value is written, and what a value of zero means. Cite the pages in the PR. If a page cannot be reached, say so and do not guess a format.
2. Every request carries a lifetime of `PushWorker.MaxJobAge`, counted from the send. The claim does not return when a push was created, so the longest possible delay is that hour of waiting here plus the same hour at the provider; that is accepted, and the PR says so. One constant, not a second number.
3. The FCM request for a device that is not Android has an `apns` block: it gets the same lifetime.
4. Do not add a collapse key in this prompt: whether several messages may show as one notification is a product decision. Say in the PR what each provider would do with one.
5. Add one sentence to `docs/deploy/push-providers.md`.

## Constraints

- The payload stays free of message text, member names and phone numbers (D17).
- No migration and no change under `server/`.
- Time comes from `TimeProvider`.

## Definition of done

- [ ] For each provider a test of the exact field or header and its value (APNs takes a point in time: set the clock in the test). They fail on the old code.
- [ ] The AOT build of `Nx.FCM` has no warning. `Nx.FCM.Tests` and `Nx.Architecture.Tests` pass.
- [ ] The PR says that no real provider was contacted.

## Verification

Build `satellites/Nx.FCM/Nx.FCM.csproj` and run the two test projects above, one `dotnet` command at a time, with the flags in `AGENTS.md`.

## Out of scope

- Removing notifications already shown, badges, grouping, retry rules, two accounts on one phone.
