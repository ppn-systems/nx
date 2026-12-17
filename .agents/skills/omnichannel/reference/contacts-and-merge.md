# Contacts & identity merge

## Model

```text
omni_contact            (id, org_id, display_name, phone_e164?, email?, avatar_media_id?, notes_summary?,
                         custom_attributes jsonb, merged_into_id?, created_at, updated_at, deleted_at?)
omni_channel_identity   (id, org_id, contact_id, channel_account_id, channel_kind,
                         provider_user_id,          -- Zalo uid | Facebook PSID
                         provider_display_name, provider_avatar_media_id?, first_seen_at, last_seen_at,
                         unique (channel_account_id, provider_user_id))
omni_contact_merge_log  (id, org_id, survivor_id, merged_id, actor_user_id?, rule?, snapshot jsonb, created_at)
```

- A contact has 1..n channel identities; identities are unique per channel account (a PSID only means something for its Page; a Zalo uid is unique per Zalo but we still scope to the connected account to keep org boundaries trivial).
- Conversations reference the **channel identity** (the thread is on a specific account) and denormalize `contact_id` for the profile pane.
- The unified profile pane shows all identities, all conversations across channels (timeline), tags, notes, attributes.
- Display name precedence: agent-edited name > most recent provider display name. Never overwrite an agent-edited field from provider data.
- Search contacts with `unaccent` + lowercase (Vietnamese diacritics) on name; phone search on normalized E.164 digits.

## Creation

- First inbound from an unknown `(channel_account_id, provider_user_id)` creates a contact + identity in the same transaction (see pipeline step 2). Fill name/avatar lazily via `GetProfileAsync` (media re-hosted).
- Agents may create contacts manually (TBD: agent-initiated outbound to a contact with no existing thread — Messenger forbids it without a window; Zalo personal allowed only with ToS caution).

## Merge rules

- **Manual merge (v1 default):** agent with `omni.contacts.merge` permission picks survivor + merged; preview shows identities/conversations moving. Atomic transaction: move identities, repoint conversations' `contact_id`, union tags, append notes, keep survivor's edited fields (conflicts shown in preview), set `merged.merged_into_id = survivor`, soft-delete merged, write `omni_contact_merge_log` with a snapshot sufficient to unmerge.
- **Suggested merge:** system proposes (never auto-applies) when two contacts in the same org share a normalized phone/email, or identical name + avatar hash across channels. Show as a banner in the profile pane.
- **Auto-merge:** TBD — only on a verified phone number match if/when a channel provides verified phones (Zalo OA may). Off in v1.
- Never merge across orgs. Never merge two identities of the same channel account into one contact without warning (likely two people sharing a name).
- **Unmerge:** restore from merge log snapshot (identities back, conversations repointed by identity). Required because wrong merges leak one customer's history to another customer's handling.
- Clients holding a stale contact id follow `merged_into_id` (server resolves on read).

## Privacy / PDPL

- Contact deletion (data subject request or Meta data-deletion callback): delete/anonymize contact, identities, message bodies and media objects, staged raw events; keep a minimal tombstone (ids + deletion time + legal basis) for audit. Conversations remain as "Deleted contact" shells only if org retention policy requires metrics — TBD.
- Export: contact profile + all conversations/messages/media links (presigned, short-lived) as a machine-readable bundle.
- Access logging: viewing a contact profile or conversation by a supervisor outside their inboxes is audited (consistent with the internal-chat "oversee" audit model).
