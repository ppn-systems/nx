# Personal data protection: obligations, decisions and open questions

Nx must comply with Vietnam's Personal Data Protection Law 91/2025/QH15 and Decree 356/2025/ND-CP, both in force since 2026-01-01. This page is an engineering summary of public summaries of that law. It is not legal advice: every item marked "verify" needs counsel before launch, and implementing circulars may change it.

It records what the code cannot tell a reader: who is responsible, what the owner decided, and what is still open. How the features work is in the code under `server/Nx.Application` and `server/Nx.Infrastructure/Persistence/DataSubjects`; the rules for changing them are in `.agents/skills/identity-and-privacy/SKILL.md`.

## Roles

| Deployment | Controller | Processor |
|:--|:--|:--|
| SaaS | the customer organization (school or company) | the Nx operator, under a data processing agreement per organization |
| Self-host | the customer organization | none; Nx ships the tools the organization needs |
| Omnichannel contacts (Zalo and Facebook customers) | the customer organization, which gives notice and holds the legal basis | the Nx operator in SaaS |

Verify: an operator whose core business is processing personal data is reported to be excluded from the small-enterprise grace period. Assume the SaaS operator has no exemption from the impact assessment or the data protection officer.

## Decisions taken by the owner

- **Erasure anonymises authored messages; it does not delete them** (2026-12-19). The member's profile data, credentials and personal relations are removed and every session is revoked; message rows, bodies and attachments stay, and clients show a placeholder for the author.
- **Zalo group senders are anonymised the same way**: the sender's provider id is replaced by a random token and the stored name removed; message text and attachments stay.
- An organization legal hold blocks erasure. It never blocks export. A room-level hold does not block erasure.
- Push payloads carry ids and counts, never text; logs and audit rows carry ids only.

## What reaches each table

`PersonalDataRegister` in `tests/server/Nx.Application.Tests/Identity/DataSubjects` says for each table that may hold personal data what erasure, export and retention do with it, and `PersonalDataCoverageTests` fails when a table has no row. A cell marked open is a gap that nobody has decided on; the gaps are listed in issue 1130.

## Announcements

- **Purpose** (owner decision 2026-12-23): an administrator tells every member of the organization something. Stored: the title and text the administrator wrote, the level, the period, the author's account id, and per member who closed or confirmed it, the account id and the time.
- **Retention:** an announcement and its confirmations are deleted once it has been over (ended or withdrawn) for as long as administrative audit rows are kept. A legal hold keeps them.
- **Erasure and export:** an erased member's confirmations are deleted; an announcement an erased member wrote stays and shows a placeholder for the author. A member's export holds the announcements they wrote and their own confirmations.
- Logs, audit rows, push payloads and queued notifications carry ids only, never the title or the text. The app keeps announcements in memory, not on the device.

## File library

Decided on 2026-12-31. The admin portal lists, opens and deletes the files as written here. The server deletes files of messages of chat rooms and of customer conversations for who holds both rights. The portal offers it for files of messages in chat rooms and in customer conversations (not for a customer's picture or a quick reply's file, which no message holds), at most 200 chosen at once, after a confirmation that names no file, person or room and says, for files of customers, that the platform keeps its own copy. The portal loads by itself only the small pictures (at most 3 MB) of the cards on screen that it may open; each of them is a link and is recorded like any other.

- **Purpose** (owner decision 2026-12-31): freeing storage, and checking what is kept in the organization's name. It covers every file the organization keeps in its storage, those kept before the decision included: pictures, videos and documents of channels, of 1-1 messages and of conversations with customers (sent by a customer too), profile pictures and logos. Never the text beside a file. A file of a staff record and an export of personal data appear by size and kind only. A history cleared for all, a recalled and an expired message are not in it.
- **What is opened:** the files of public channels and of conversations with customers, profile pictures and logos, each with who, when and where. A file of a private channel or of a 1-1 message is never opened there, by anybody: the list gives its sender, time, kind and size, not its name, its place or the other person. It can be deleted. The figures and filter of the list do give the name of a private channel to who holds `chat.room.administer`, who sees the same name on the page of the chat rooms.
- **Who has access:** `compliance.file.read` to see the list and open what the library opens, and `compliance.file.delete` to delete the files of messages. Only the Owner system role is to have them, and only an owner is to give them to anyone else. A file of a staff record and an export are opened and deleted only by their own operations and rights. Oversight of messages still covers channels only. For a member of a customer group chat the list says only "a member of the group"; the name comes with the audited reply that opens the file.
- **What is recorded:** every list, every link given out and every deletion, as an audit entry with ids and numbers only, written before anything leaves the server. There are no small copies, so each link gives the original, and somebody who was given it can save the file outside Nx. The server limits how many files one member may be given in an hour.
- **How long:** the library keeps no copy of its own, so a file stays as long as what it belongs to keeps it. Its audit entries are kept as long as other administrative audit entries. A deletion takes Nx's copy of a message's file and keeps the message's text; a platform keeps its own copy of a file of a customer conversation.
- **Deleting a message's file:** it takes both rights. A member deletes their own files and those of members of a strictly lower rank; an owner deletes everyone's; the files of an erased member need no rank. The message keeps its text, reactions and edit time and says that its file was removed, and the audit log says who removed it, when, whose it was and its size, never a name. A file that no member sent (from a customer, a member of a customer group, or sent from the account's phone) needs no rank. Forwarded copies stay unless asked for, and the answer says that some are still kept elsewhere without saying where or whose; a copy sent to a customer is never touched. The stored file leaves the store at a purge pass at least an hour later, unless another message or record still holds the same bytes, **never while `NX_RETENTION_PURGE_ENABLED=false`** and not while a legal hold is on. A file of a customer conversation is marked on every message that holds it, and the audit log has one entry per message with the conversation's id. Nothing is sent to Zalo or Facebook. It is refused while a quick reply holds the file or a message with it is still waiting to be sent, and for a file that a chat room also holds. A file whose message is stored twice (the account's own echo arriving before the answer) is two stored objects, and deleting one leaves the other. A download link given before the deletion works for a few minutes more; a device that is offline drops its copy when it connects again; copies that people saved or took out of Nx stay.
- **Legal hold:** deleting a message's file is refused while the organization or the room of the message is under a legal hold, as deleting a staff file is under the organization's. A file of a customer conversation is refused under the organization's hold.
- **Export and erasure:** a member's export holds the audit entries in which they are the actor or the target, and says which of their files an administrator removed and when. The export of a contact and of a customer group member says the same of their files, and erasing a contact clears the removal from the erased messages. Erasing a member does not delete the files of their messages: they stay, under a placeholder for the sender.
- **Legal review is open** and belongs to the owner: whether, and on what basis, an organization may view files of customers and files of minors, and delete files of private messages. Nothing here says that it is lawful (verify with counsel).

## Polls

- **Purpose:** members of an internal room collect a choice. Stored: the question (the message), the options, and per voter the account id, the chosen options and the time.
- **Who sees a choice:** in a named poll, whoever may read the message. In an anonymous poll nobody is shown who voted, neither the author, an administrator nor an overseer. The database still holds the choice per account, so "anonymous" means hidden from other people, not from whoever operates the database (verify the wording with counsel).
- **Retention:** recalling the message and both retention tombstones delete the poll and its votes. A legal hold keeps them.
- **Erasure and export:** an erased member's votes are deleted; polls they created stay, like their other messages. A member's export holds their votes on named polls and the options of the polls they created. Votes in anonymous polls are left out entirely (no room, message, option, time or count), because an administrator downloads the file, and the manifest says so. Accepted residual: erasing a member lowers a poll's counts by their vote, so whoever compares the counts before and after can see which option that member had chosen.

## Polls of a Zalo group

- **Purpose** (owner decision 2026-12-31): an agent sees a poll of a group the connected account already belongs to, and reads its results when asking for them. Stored beside the message: the question (the message), the provider's poll id, the option texts, the count of each option, which options the connected account chose, the poll's settings and the times. No voter, voter id or creator id is stored: the connector drops them before anything is written.
- **Retention:** as long as the message. A recall hides the poll and keeps it, like the message's text; the retention purge deletes no customer message. A legal hold keeps it.
- **Erasure and export:** erasing a contact clears the option texts, counts and choices with the message's text. A group sender's export holds the option texts of the polls that sender created.
- Logs, audit rows, push payloads and command results carry ids and codes only, never the question or an option.
- **Acting on a poll:** an agent may vote, end and create one. Each act is stored as who asked, the account, the conversation, its kind, its status and its times: no question, option or choice. A create's command holds the question and the options only until it ends, then they are overwritten. The poll also keeps who in Nx created it and who voted last.
- **Retention of acts:** 90 days, by the retention purge. A legal hold keeps them.
- **Export and erasure of acts:** a member's export lists that member's acts (kind, status, time). Erasing a member keeps the rows, which then point to the anonymised member.

## Friend requests a Zalo account receives

- **Purpose** (owner decision 2026-12-31): an agent sees that a person asked the connected account to be a friend, and accepts or declines. Stored: the greeting the person wrote, as a message of their conversation; the card's state and times; the provider's request id; and the person as a contact, marked a stranger.
- **Retention:** as long as the message. A legal hold keeps it.
- **Erasure and export:** erasing the contact closes an open card, clears the mark and the request id, blanks the greeting with the other messages and removes the person's id from the friend-request ledger. A contact's export holds the state and times of the cards; the greeting is among the messages.
- Logs, audit rows, push payloads and command results carry ids and codes only, never the person's id, name or greeting. An inbound event is keyed by the request's id or a random one.
- **The friend-request ledger** (`omni_channel_friend_request`: who asked, on which account, about which platform user, the state and times) keeps its rows, and the retention purge empties the platform user's id from a row 90 days after it was made, once the request is no longer pending. A legal hold keeps it. A request that old can no longer be withdrawn from Nx, and a person who was never a customer is reached by nothing else until then.

## Connector commands

- **Purpose:** a connector command asks a channel connector to act for an agent or an administrator, and carries the answer back. A find-by-phone or a friend request holds the phone digits or the greeting until it is carried out; a finished lookup then holds the display name found, who may never have written to the organization. A sign-in holds the QR image while it waits and then the linked account's display name; seen, recall and history loading hold provider thread and message ids.
- **Who reads it:** the connector that carries it out, and the server while it answers the member who asked. The name of a lookup is shown to that agent only.
- **Retention:** a command is deleted 24 hours after it expires, whatever its state, by the retention purge. A legal hold keeps it.
- **Accepted warning:** starting a sign-in by code of a channel account is recorded in the audit log: who, when, the kind of channel, the version of the warning shown and, for a known account, its id. It is kept as long as other administrative audit entries and is part of the member's export. Sign-ins made before this record have none. The version is the one the server expects the portal to show: the portal sends none, so a portal left over from an earlier release is recorded under the new version.

## Other short-lived rows

The retention purge removes these, and a legal hold keeps them:

- A seen, pin or mute change still waiting for the platform (`omni_conversation_marker_push`: who asked, and the connected account's platform id), 7 days after it was made.
- A queued notification (`notification_outbox`: ids only), 7 days after it was due; one left half sent, 7 days after a push worker claimed it.

## Push registrations

- **Purpose:** the push token of a member's phone or computer, an identifier of that device, so that a notification reaches it. Sign-out, an ended session, a token the provider refuses and the limit of devices per member end a registration.
- **Retention:** an ended registration is deleted 7 days later by the retention purge, the time sent notifications are kept, so that a phone that gets no notification can be looked into. A legal hold keeps it. An active registration is not deleted by age. Erasing a member deletes their registrations.

## Room board

- **Purpose:** the notes and reminders of a room. Stored: the title and the text, the kind, a reminder's due time, whether it is pinned, the times, the room and the account id of the member who created it. An edit by somebody else, such as a moderator, does not change that id.
- **Who sees it:** the members of the room, with the creator's name. A note made with the quick dialog also exists as a message; one made or edited in the board pane exists only on the board.
- **Retention:** kept until somebody deletes it in the room. The retention purge does not touch it, and deleting the room keeps it stored.
- **Erasure and export:** an erased member's items stay, without the author's name. A member's export holds the items they created, those of deleted rooms included, with the text as it is now, which may be someone else's edit.

## Inbox filters

The filtered inbox (`ListInboxConversations`, `GetInboxCounts`) stores nothing new. Its phone filter answers only whether a contact has a number: the rows carry no number, and no filter, name or message is logged.

## Added sections of a member's export

- `board-items.json`: the board items above.
- `friend-requests.json`: requests sent and received. The other person appears by id only, and the greeting and where the request came from only on requests the member sent.
- `conversation-labels.json`: the names, colour and order of the member's private conversation labels.
- `reactions.json`: the member's reactions, by room and message id.
- `contacts.json`: the other members the member has as contacts, by id, and since when.
- `room-invitations.json`: invitations sent and received, with the room and the other member by id.
- `devices.json`: the devices registered for notifications: platform, language and dates. The token is left out.
- `organization-units.json`: the units the member is in, with the date.
- `deal-pipeline-memberships.json`: the pipelines of deals the member is listed on.
- `mentions.json` and `hidden-messages.json`: where the member was mentioned and which messages they hid, by room, message number and time, with no text.
- `conversation-reads.json`: how far the member read each customer conversation.
- `agent-availability.json` and `agent-places.json`: the member's availability and place in the distribution of each channel account.

Names of other people are in none of them.

Left out on purpose:

- Internal notes on customer conversations and replies to customers: they can hold data of customers, and an administrator downloads the file. The manifest says so. The owner has been asked whether to add them.
- Votes in anonymous polls (see Polls).
- Names and topics of rooms the member created or changed: the room records only who created it, so a later edit cannot be attributed.
- Which conversations the member filed under each private label: the file holds the labels only.

## The book of all customers

The server keeps, beside a contact's name and phone, what a member records about the customer: birthday (day and month, the year only if given), e-mail address and gender, plus the member who added a customer by hand and the time of the customer's newest message.

- **Access:** reading needs `omnichannel.conversation.read`, adding and changing `omnichannel.conversation.handle`; without `omnichannel.conversation.assign` a member sees the contacts of conversations they may see and the contacts they added that have no conversation. The list carries a phone number only as its last three digits.
- **Logs and audit:** no name, phone number, e-mail address, birthday or search text is written to a log or an audit payload.
- **Erasure and export:** erasing a contact empties birthday, e-mail address and gender. The export of one customer holds them.

## Import and export of the customer list

- **Import** (`omnichannel.conversation.assign`): a CSV file of name, phone, birthday, e-mail and gender is read in the browser and never sent as a file. The lines the member confirms become customers added by hand, by the rules of adding one; existing customers are not changed. One audit entry per packet holds the number added.
- **Export** (`compliance.export` with `omnichannel.conversation.assign`): the customers of the search and filters set, at most 10,000, saved by the browser as a CSV file with **full phone numbers**, name, channels, step, tags, person in charge, times bought, last purchase, last message and date added; no amount. The confirmation says the file holds personal data. Before the first number leaves the server an audit entry records who, when, how many and which kinds of filter, never a name, a number or the search text. The server keeps no copy. The saved file is in the member's hands and outside Nx's access control, erasure and retention.
- Neither file, nor a line or a row of one, is written to browser storage or a log; leaving the page, locking, signing out or losing the right drops it and stops the work.

## Staff records

A record about an employee that the organization keeps beside the account, or without one: personal details, a contact e-mail, emergency contact, identity paper, work, pay and insurance, leaving, contracts, pay history, training, discipline, accidents, occupational disease, and days off and overtime by year. It holds what the labour management book of Article 3(2) of Decree 145/2020 asks for; the organization is the controller.

- **Access:** three permission nodes, `staff.record.read`, `.manage` and `.reveal`, that no system role but Owner has and only an owner can grant. Deleting a record and setting the retention term also take an administrator's rank.
- **Contact e-mail:** an address to reach the person, typed by whoever keeps the record. It opens nothing: no sign-in, lookup or notification reads it, and it is independent of the account's e-mail.
- **People without an account:** they have no credential, and no erasure request of a member reaches them. A person has to empty their contact data (phone, e-mail, emergency contact) on the record, or delete the record once its term is over.
- **One list of people:** someone with `staff.record.read` sees of accounts only what their member permissions already show. With `organization.member.read` alone, a locked account without a record is in no answer. With it and without `staff.record.read` the answer holds accounts only, those with a record included: the account's name, which also orders and continues the list, and what the member rights show of it, never a record's id or field; search looks at account names and e-mails, and whoever lacks the administrative right gets active accounts only. A total is of the rows the reader may be given, and department names go only to readers of records.
- **Audit list:** a reader without `staff.record.read` sees rows about staff records without the record's id and without the detail, and does not see the change that only tied an account to a record, so that the new account's row does not tell whose record there is.
- **Protected values:** the ID or passport number, tax code, bank account number and every salary are encrypted with `NX_STAFF_RECORD_KEY` and shown one at a time, each opening written to the audit log first. The proof of an opening goes when the audit log's retention removes it. The key lies on the same server as the data: it protects a database dump, not a host that has been taken over.
- **Files:** copies of papers kept with a record (contract, both sides of the ID card, degree, CV, decision, health certificate, other). The ID number is encrypted by Nx in the database; **its picture is not encrypted by Nx**, and neither is any other file. Cloudflare R2 encrypts what it stores by itself; the self-host store of this repository does not at all. So Nx takes staff files only where the operator stated that the store encrypts (`NX_STORAGE_ENCRYPTED_AT_REST`), and it does not check that statement. Whoever holds the key of the storage can read the scans. Nx checks the declared type and size, not the content, and scans for no virus. A file that someone has downloaded in the portal is outside the access control, retention and deletion of Nx.
- **Who sees a file:** `read` shows that a file is there, its kind, type, size and date; its name and who added it only with `manage` or `reveal`, and the two ID card kinds have no name. The file library counts these files too, by size and kind only, for whoever holds its right. Adding, changing and deleting take `manage`; opening and downloading take `reveal`, for every kind. The audit log shows that a link was given, not how often it was used in its five minutes; "opened" is what the client said it wanted, and whoever can open can also save.
- **Removing a file:** deleting a file or its record queues the object, which leaves the store at the next purge pass, not at once, after a legal hold ends, and **never while `NX_RETENTION_PURGE_ENABLED=false`**. Deleting a file is refused under a legal hold. Deleting a contract row or an event keeps its files and only unties them. Nothing is deleted by term. An upload that was never filed is removed about an hour later, under a legal hold too. A database restored to before a deletion shows files whose objects are gone, and a versioned bucket keeps a deleted scan until its own term ends. Removing a whole organization is manual work, which includes the objects under its key prefix.
- **Sensitive data:** accidents and occupational disease are health data, and so are health certificates and the papers kept about accidents and occupational disease.
- **Logs and audit:** ids, field names and dates only; no name, number or text.
- **Retention:** a term in months after leaving, per organization, not set by default. Nx proposes no number and deletes nothing by itself; a person deletes a record once the term is over, or one made by mistake. A legal hold stops deletion and the emptying of values. A record deleted here comes back with an older backup.
- **Reminders:** the admin portal says to whoever holds `read` which contracts and identity papers end soon or have ended, and whose retention term is over; nothing is sent, and whoever never opens the portal is not reminded. A reminder can be hidden for a while, with `manage`, and the one of a term that is over only by whoever may delete the record; it comes back on the day told when it was hidden, and each hiding and showing is audited without a name. Without a retention term nothing is said of terms, and under a legal hold nothing may be deleted, so the term reminders wait until it ends.
- **Erasure:** erasing the account cuts the link and keeps the record, so an erased account may leave an employment record behind, which without a term stays without limit. Once a leaving date is set, phone, contact e-mail and emergency contact are emptied at erasure. Tax code and bank account number stay, encrypted. Files stay with the record; only once a leaving date is set do the CVs go, each written to the audit log as deleted on behalf of whoever asked for the erasure. A leaving date entered after the erasure removes no CV.
- **Export:** the member's export holds nothing of the record or its files, neither for the person on the record nor for whoever uploaded them; its manifest says they may exist and the employer shows them on request. Audit entries about staff records appear with action and time only.
- **Passwords:** an administrator who set an account's first password can still know it when the owner grants that account these nodes. Grant them only to an account whose holder has set their own password.

For counsel to confirm: whether the ID card, degree and health certificate of a former employee may be kept after their account is erased; whether the tax code and bank account number of a former employee may be kept after their account is erased, and how long the legal minimum of a record must be kept.

## Export of one customer's data

A member with `compliance.export` asks for it from the customer's details in the app and, like a member export, downloads it on the portal's data-requests page (the requester only). It is refused for an erased contact and allowed under a legal hold. A contact merged into another is exported as that one, with everything merged into it.

It holds the contact's fields (birthday, e-mail address and gender included) and channel identities, the direct conversations, their messages and attachment metadata, internal notes, tags, deals and follow-ups. Members appear as "agent", without name or id. A recalled message is marked and keeps the text the server still holds, as in the member export. Left out: group conversations and channel account secrets.

A deal or a follow-up of a customer with no conversation, such as one added by hand, is exported like the others, with no channel and an empty conversation, and erasure scrubs its note and need with the rest.

The export also holds the steps each deal went through, with their times (`deal-steps.json`), when other records were merged into this one (`merges.json`), and the earlier data-subject requests about the customer with their kind, state and times (`requests.json`). None of these names a member.

## Erasure of a member's own state

Erasing a member also deletes which messages they hid, how far they read customer conversations, their availability, and their places in the distribution of channel accounts, so that they take no part in it. Their room memberships stay; mute, notification level, pin and hidden go back to the defaults, and the read position and history floor stay. The acknowledgement of the privacy notice stays as the proof that the notice was given.

## Pipelines of deals

A member may keep pipelines of their own, and a shared one may list who uses it. The name is chosen by its maker. A member's export holds the names of the pipelines they own (`deal-pipelines.json`). Erasing a member removes them from every list of users and turns their own pipelines into shared ones for nobody but managers, so that no customer is lost. The name is kept, and may hold personal data its maker typed into it. No pipeline, step or customer name is put in a log, push or audit payload.

## Residual data, for counsel to confirm

- A literal "@Name" typed into a message, and personal data typed into other people's messages, are not scrubbed by erasure.
- After a Zalo group sender is anonymised, a later message from the same person is stored under the real id again. There is no suppression list.
- A backup restored after an erasure brings the erased data back. `db-backup` keeps an encrypted journal of the erasure requests of every organization, and `docs/deploy/restore.md` replays it on the restored database before anyone can connect. Not covered: requests accepted after the last journal upload, installations with no backup configured, and a group-sender erasure whose provider user id did not reach the journal within the 48 hours the database keeps it after completion.

## Not built yet

- Consent records and a minor or guardian-consent flow. Schools are a core market; Vietnamese law treats people under 16 as children and requires guardian consent (verify the age bands under Decree 356).
- A notice shown to Zalo and Facebook contacts on first contact, and a do-not-process marker for a contact who withdraws consent.
- Per-organization retention settings and a way to set the legal hold from the product.

## Deadlines and defaults that need sign-off

- Data-subject requests carry a due date. The shipped default period and the shipped retention periods (sign-in audit rows, other audit rows, expired sessions) are configurable by environment variable and are placeholders until counsel confirms them. Check them against other Vietnamese rules too, for example log-retention duties under cybersecurity law.
- Breach notification: the competent authority within 72 hours of discovering an incident that is likely to harm data subjects; a processor notifies the controller promptly (contract target: 24 hours). The procedure is `docs/deploy/breach-notification-runbook.md`.

## Cross-border transfer and data location

Processing personal data of people in Vietnam outside Vietnam requires a transfer impact assessment dossier filed with the Ministry of Public Security (reported: within 60 days of starting; verify the update cadence). Flows that are likely cross-border and must be in the dossier or removed:

- Cloudflare R2 for SaaS file storage (no Vietnam jurisdiction option). Open: keep R2 with a dossier, or use storage hosted in Vietnam.
- The location of SaaS compute, database and backups. Open; a Vietnamese data centre is strongly preferred for schools and the public sector.
- Push providers (device tokens and ids, never text), Facebook Messenger and Zalo (customer messages pass through their platforms).
- Any error-reporting or telemetry vendor: avoid, or self-host.

Self-hosting in Vietnam removes the Nx-side flows except push, Facebook and Zalo.

## Customers on the admin portal

The portal's CRM (permission `omnichannel.conversation.read`; changes need `omnichannel.conversation.handle`) shows the customers in care that the server already lets that member see: name, channel, tags, deals, follow-ups and, on one customer's record only, the phone number, masked until the member asks for it. The table of all customers shows the book above: the phone number only as the server masks it, and a customer's record shows birthday, e-mail address and gender, which a member with `omnichannel.conversation.handle` may change. The CRM shows no message or conversation content. Nothing about a customer is written to browser storage or a page title, and an address holds only ids and filter choices, never a name, a phone number or what was searched for. It all is dropped from memory when the member leaves the CRM, signs out, is locked or loses the permission. The same export and erasure as above cover what it shows.

## Figures about employees at work

The customer-care figures of the portal (permission `omnichannel.report.read`: owner, administrator, supervisor) are personal data about employees: how many replies a member sent, how long customers waited for them and how many conversations they hold. The organization is the controller and should tell its staff that these figures exist, who reads them and why. Nx does not rank or rate anyone.

- Stored: ids, times and counts only, no name, no text and nothing about the customer. One row per answered wait and quarter-hour counters per channel account and member.
- Retention: 400 days, removed by the retention purge; a legal hold stops the removal.
- Erasure: the member id stays, as it does on sent messages. The report shows an erased member without a name.
- Export: the member's export holds `answered-waits.json` and `reply-counts.json`.

## Sensitive data

Chat can contain health, biometric, children's, location, financial, political or religious data, and Nx cannot classify content. The platform is therefore meant to run at sensitive-data grade: encryption at rest, audited access, minimal staff access. Encryption at rest of stored files is the object store's and the operator's: Nx does not encrypt them itself, and the self-host store of this repository writes in clear.

## Launch checklist (product and counsel)

- [ ] Data processing agreement template and sub-processor list for SaaS customers.
- [ ] Processing impact assessment and cross-border dossier filed.
- [ ] Privacy notice, consent capture and the minor or guardian flow.
- [ ] Export, erasure and retention tested per organization.
- [ ] Breach procedure exercised, including the processor-to-controller path.
- [ ] Data location decided and recorded for compute, database, objects and backups.
