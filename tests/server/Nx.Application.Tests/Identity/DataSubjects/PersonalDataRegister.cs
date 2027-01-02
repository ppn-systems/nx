// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Nx.Infrastructure.Persistence.DataSubjects;
using Nx.Infrastructure.Persistence.Identity.Organizations;
using Nx.Infrastructure.Persistence.Identity.StaffRecords;
using Nx.Infrastructure.Persistence.Omnichannel.Conversations;
using Nx.Infrastructure.Persistence.Omnichannel.Deals;
using Nx.Infrastructure.Persistence.Omnichannel.Inbound;
using Nx.Infrastructure.Persistence.Retention;

namespace Nx.Application.Tests.Identity.DataSubjects;

/// <summary>A SQL statement and the name it was written with.</summary>
internal sealed record RegisteredStatement(string Name, string Sql);

/// <summary>
/// How one of erasure, export or retention deals with a table: statements that reach it, a reason why something needs none,
/// an issue for what nothing reaches yet, or several of these when each answers a part.
/// </summary>
internal sealed record RegisterCell(IReadOnlyList<RegisteredStatement> Statements, string? Reason = null, int? OpenIssue = null, string? Missing = null)
{
    public RegisterCell AndBecause(string reason) => this with { Reason = reason };

    public RegisterCell AndOpen(int issue, string missing) => this with { OpenIssue = issue, Missing = missing };
}

internal sealed record RegisterRow(string Table, RegisterCell Erase, RegisterCell Export, RegisterCell Retention);

/// <summary>
/// One row for each table that holds, or may hold, personal data; <see cref="PersonalDataCoverageTests"/> keeps it complete.
/// A reason states what the SQL, the foreign keys or a written decision show. Where nothing does, the cell is open.
/// </summary>
internal static class PersonalDataRegister
{
    // The one issue that lists what no export, erasure or retention reaches yet.
    private const int Gaps = 1130;

    // Reasons that hold for many tables.
    private const string ActStamp =
        "The id says who did an act on a record of the organization, which stays; ScrubMember empties the member row it points to.";

    private const string AuthoredContent =
        "Authored content stays under an anonymised author (owner decision 2026-12-19, docs/pdp-compliance.md); ScrubMember empties the member row.";

    private const string EmployerRecord =
        "A staff record belongs to the employer: erasure only cuts the link from it to the account (UnlinkStaffRecord, docs/pdp-compliance.md, Staff records).";

    private const string EmployerExport =
        "A member export holds nothing of a staff record and its manifest says one may exist (docs/pdp-compliance.md, Staff records).";

    private const string WithStaffRecord =
        "Nothing is deleted by term: a person deletes the record once its term is over, and the row goes with it (ON DELETE CASCADE, docs/pdp-compliance.md).";

    private const string NotPersonal = "Holds the organization's own settings and names, nothing about a person.";

    private const string NoTerm = "No retention term: no statement of RetentionSql ages the row out.";

    private const string AfterMemberErasure = "Rows of an erased member stay";

    private const string NotInMemberExport = "The member export does not read it";

    public static IReadOnlyList<RegisterRow> Rows { get; } =
    [
        new("announcement",
            Because(AuthoredContent),
            By(Sql(DataSubjectSql.ListExportAnnouncements)),
            By(Sql(RetentionSql.PurgeAnnouncements))),
        new("announcement_receipt",
            By(Sql(DataSubjectSql.DeleteMemberAnnouncementReceipts)),
            By(Sql(DataSubjectSql.ListExportAnnouncementReceipts)),
            Because("ON DELETE CASCADE from announcement, which PurgeAnnouncements ages out.")),
        new("audit_log",
            Because("Append-only for the runtime role (SELECT and INSERT only) and ids only (AuditDetail): nothing in a row names anybody once the member or contact is scrubbed."),
            By(Sql(DataSubjectSql.ListExportAuditEvents)).AndOpen(Gaps, "The customer export holds no entry about the customer"),
            Because("PurgeAuditLog calls nx_purge_audit_log (migration 0005), which deletes rows past the sign-in and administrative terms.")),
        new("conversation_label",
            By(Sql(DataSubjectSql.DeleteMemberConversationLabels)),
            By(Sql(DataSubjectSql.ListExportConversationLabels)),
            Because(NoTerm)),
        new("conversation_room_label",
            Because("ON DELETE CASCADE from conversation_label, which DeleteMemberConversationLabels deletes."),
            Because("Which conversations carry which private label is left out on purpose (docs/pdp-compliance.md); the manifest says so."),
            Because("No term of its own: goes with its label or its room membership (ON DELETE CASCADE).")),
        new("data_subject_request",
            By(Sql(DataSubjectSql.SaveRequest), Sql(DataSubjectSql.ClearReplayIdentifiers))
                .AndBecause("The row is the record of the request: these drop the raw provider id; the other ids point at scrubbed rows."),
            Open(Gaps, "No export lists the requests made about a person, or who made one"),
            Because("No term for the row; ClearReplayIdentifiers only ends the time its one raw provider id is kept.")),
        new("device_session",
            By(Sql(DataSubjectSql.RevokeMemberSessions)),
            By(Sql(DataSubjectSql.ListExportSessions)),
            By(Sql(RetentionSql.PurgeDeviceSessions))),
        new("device_session_token_lookup",
            By(Sql(DataSubjectSql.DeleteMemberSessionTokenLookups)),
            Because("A token hash and ids; the session it belongs to is exported by ListExportSessions."),
            Because("ON DELETE CASCADE from device_session, which PurgeDeviceSessions ages out.")),
        new("friend_request",
            By(Sql(DataSubjectSql.DeleteMemberFriendRequests)),
            By(Sql(DataSubjectSql.ListExportFriendRequests)),
            Because(NoTerm)),
        new("friendship",
            By(Sql(DataSubjectSql.DeleteMemberFriendships)),
            Open(Gaps, NotInMemberExport),
            Because(NoTerm)),
        new("local_data_key_share",
            By(Sql(DataSubjectSql.DeleteMemberLocalDataKeyShare)),
            Because("The value is a secret half of a device key and is left out on purpose; the export manifest says the server keeps it."),
            Because(NoTerm)),
        new("member",
            By(Sql(DataSubjectSql.ScrubMember)),
            By(Sql(DataSubjectSql.GetExportProfile)),
            Because("No term: the account stays until it is erased, and the anonymised row stays for the foreign keys.")),
        new("member_privacy_ack",
            Open(Gaps, AfterMemberErasure),
            By(Sql(DataSubjectSql.ListExportAcknowledgements)),
            Because(NoTerm)),
        new("member_role",
            By(Sql(DataSubjectSql.DeleteMemberRoles)),
            By(Sql(DataSubjectSql.GetExportProfile)),
            Because("No term: a role stays until it is taken from the member.")),
        new("message",
            Because(AuthoredContent),
            By(Sql(DataSubjectSql.ListExportMessages)).AndOpen(Gaps, "Who pinned or recalled a message is not exported"),
            By(Sql(RetentionSql.TombstoneExpiredMessages), Sql(RetentionSql.TombstoneClearedMessages))),
        new("message_hidden",
            Open(Gaps, AfterMemberErasure),
            Open(Gaps, NotInMemberExport),
            Because("No term: goes only with its message row (ON DELETE CASCADE), and the purge tombstones messages without deleting them.")),
        new("message_mention",
            Because("A mention is part of another member's message, which stays; ScrubMember empties the member row it points to."),
            Open(Gaps, NotInMemberExport),
            By(Sql(RetentionSql.TombstoneExpiredMessages), Sql(RetentionSql.TombstoneClearedMessages))),
        new("message_reaction",
            By(Sql(DataSubjectSql.DeleteMemberReactions)),
            By(Sql(DataSubjectSql.ListExportReactions)),
            By(Sql(RetentionSql.TombstoneExpiredMessages), Sql(RetentionSql.TombstoneClearedMessages))),
        new("notification_outbox",
            By(Sql(DataSubjectSql.DeleteMemberNotificationOutbox))
                .AndBecause("A row about a customer holds ids only, and the customer behind them is scrubbed."),
            Open(Gaps, "No export reads the notifications queued for a member or about a customer"),
            By(Sql(RetentionSql.PurgeNotificationOutbox))),
        new("omni_agent_status",
            Open(Gaps, AfterMemberErasure),
            Open(Gaps, NotInMemberExport),
            Because(NoTerm)),
        new("omni_answered_wait",
            Because("The member id stays, as on sent messages (docs/pdp-compliance.md, Figures about employees at work)."),
            By(Sql(DataSubjectSql.ListExportAnsweredWaits)),
            By(Sql(RetentionSql.PurgeCareFigures))),
        new("omni_care_count",
            Because("The member id stays, as on sent messages (docs/pdp-compliance.md, Figures about employees at work)."),
            By(Sql(DataSubjectSql.ListExportReplyCounts)),
            By(Sql(RetentionSql.PurgeCareFigures))),
        new("omni_channel_account",
            Open(Gaps, "The name, provider id and session of the person whose account is connected are never erased"),
            Open(Gaps, "Neither that person's data nor who set up or manages the account is exported"),
            Open(Gaps, "The row has no term")),
        new("omni_channel_account_registry",
            Open(Gaps, "The provider id of the person whose account is connected is never erased"),
            Open(Gaps, "The provider id of the person whose account is connected is not exported"),
            Open(Gaps, "The row has no term")),
        new("omni_channel_friend_request",
            By(Sql(DataSubjectSql.ScrubContactFriendRequests))
                .AndOpen(Gaps, "A person who is no customer keeps their provider id here"),
            Open(Gaps, "No export reads the requests an account sent, by whom they were asked or to whom"),
            Open(Gaps, "The rows, with provider ids, have no term")),
        new("omni_channel_identity",
            By(Sql(DataSubjectSql.ScrubContactIdentities)),
            By(Sql(DataSubjectSql.ListExportContactIdentities)),
            Because(NoTerm)),
        new("omni_connector_command",
            Open(Gaps, "Neither erasure touches a command: a lookup's phone digits or found name stay until it is removed a day after it expired"),
            Open(Gaps, "No export reads the commands a member asked for, or what they hold about a customer"),
            By(Sql(RetentionSql.PurgeConnectorCommands))),
        new("omni_contact",
            By(Sql(DataSubjectSql.ScrubContact)),
            By(Sql(DataSubjectSql.ListExportContacts)).AndOpen(Gaps, "The member export does not say which customers a member added"),
            Because(NoTerm)),
        new("omni_contact_merge_log",
            Because("Ids and times only: the contacts and the member they point to are scrubbed by their own erasure."),
            Open(Gaps, "Neither the customer export nor the member export reads the merges"),
            Because(NoTerm)),
        new("omni_conversation",
            By(Sql(DataSubjectSql.ScrubContactConversationThreads), Sql(DataSubjectSql.ClearContactStrangerMarks))
                .AndBecause(ActStamp),
            By(Sql(DataSubjectSql.ListExportContactConversations))
                .AndOpen(Gaps, "The member export does not say which conversations a member was assigned to"),
            Because(NoTerm)),
        new("omni_conversation_marker_push",
            Open(Gaps, "Neither erasure removes a change that still waits, with who asked for it and the account's provider id"),
            Open(Gaps, "No export reads who asked for a waiting change, or the account's provider id"),
            By(Sql(ConversationMarkerSql.Complete), Sql(ConversationMarkerSql.Revert))),
        new("omni_conversation_read",
            Open(Gaps, AfterMemberErasure),
            Open(Gaps, NotInMemberExport),
            Because(NoTerm)),
        new("omni_conversation_tag",
            Because("Ids of a tag and a conversation: after erasure the contact behind them has no name, number or provider id."),
            By(Sql(DataSubjectSql.ListExportContactTags)).AndOpen(Gaps, "The member export does not say which tags a member added"),
            Because(NoTerm)),
        new("omni_deal",
            By(Sql(DataSubjectSql.ScrubContactDeals)).AndBecause(ActStamp),
            By(Sql(DataSubjectSql.ListExportContactDeals))
                .AndOpen(Gaps, "The member export does not say which deals a member opened or closed"),
            Because(NoTerm)),
        new("omni_deal_pipeline",
            By(Sql(DealPipelineSql.ReleaseOwned)).AndBecause("The name stays so that no customer is lost (docs/pdp-compliance.md, Pipelines of deals)."),
            By(Sql(DataSubjectSql.ListExportDealPipelines)),
            Because(NoTerm)),
        new("omni_deal_pipeline_member",
            By(Sql(DealPipelineSql.DeleteMemberships)),
            Open(Gaps, NotInMemberExport),
            Because(NoTerm)),
        new("omni_deal_stage",
            Because(NotPersonal),
            Because(NotPersonal),
            Because(NoTerm)),
        new("omni_deal_step",
            Because(ActStamp),
            Open(Gaps, "Neither the member export nor the customer export reads the history of steps"),
            Because(NoTerm)),
        new("omni_egress_proxy",
            Because("The address and credentials of a network proxy of the organization, nothing about a person."),
            Because("The address and credentials of a network proxy of the organization, nothing about a person."),
            Because(NoTerm)),
        new("omni_follow_up",
            By(Sql(DataSubjectSql.ScrubContactFollowUps)).AndBecause(ActStamp),
            By(Sql(DataSubjectSql.ListExportContactFollowUps))
                .AndOpen(Gaps, "The member export does not hold the follow-ups a member has, made or closed"),
            Because(NoTerm)),
        new("omni_friend_invite",
            By(Sql(DataSubjectSql.CloseContactFriendInvites), Sql(DataSubjectSql.ClearContactFriendInviteControlIds)),
            By(Sql(DataSubjectSql.ListExportContactFriendRequests)),
            Because("As long as its message (ON DELETE CASCADE; docs/pdp-compliance.md, Friend requests a Zalo account receives).")),
        new("omni_inbound_event",
            By(Sql(DataSubjectSql.RedactContactInboundEvents)),
            Open(Gaps, "No export reads an event; what a dead-lettered one holds is nowhere else"),
            By(Sql(InboundEventSql.RedactProcessedInboundEventPayloads), Sql(InboundEventSql.RedactDeadLetteredInboundEventPayloads))),
        new("omni_message",
            By(Sql(DataSubjectSql.BlankInboundMessages), Sql(DataSubjectSql.GroupSenderAnonymiseBatch))
                .AndBecause("Replies and notes that members wrote stay: authored content (owner decision 2026-12-19) and text typed into other people's messages (docs/pdp-compliance.md, Residual data)."),
            By(
                    Sql(DataSubjectSql.ListExportContactMessages),
                    Sql(DataSubjectSql.ListExportContactAttachments),
                    Sql(DataSubjectSql.GroupSenderListMessages))
                .AndOpen(Gaps, "The member export holds no reply or internal note the member wrote"),
            Because("No term: the retention purge deletes no customer message (docs/pdp-compliance.md, Polls of a Zalo group).")),
        new("omni_message_mention",
            By(Sql(DataSubjectSql.GroupMentionAnonymiseBatch)),
            By(Sql(DataSubjectSql.GroupMentionList)),
            Because("No term: as long as its message.")),
        new("omni_outbound_job",
            Because("Ids, codes and a reaction on the way to the platform; the text is in omni_message and the ids point at scrubbed rows."),
            Open(Gaps, "The member export does not say what a member asked to be sent, reactions included"),
            Because(NoTerm)),
        new("omni_poll",
            By(Sql(DataSubjectSql.BlankInboundMessages)).AndBecause(ActStamp),
            By(Sql(DataSubjectSql.GroupSenderListMessages))
                .AndOpen(Gaps, "The member export does not say which of these polls a member made or voted in last"),
            Because("As long as its message (ON DELETE CASCADE; docs/pdp-compliance.md, Polls of a Zalo group).")),
        new("omni_poll_action",
            Because("Erasure keeps the rows, which then point at the anonymised member (docs/pdp-compliance.md, Polls of a Zalo group)."),
            By(Sql(DataSubjectSql.ListExportPollActions)),
            By(Sql(RetentionSql.PurgePollActions))),
        new("omni_quick_reply",
            By(Sql(DataSubjectSql.DeleteMemberQuickReplies)).AndBecause("Shared replies belong to the organization and stay. " + ActStamp),
            By(Sql(DataSubjectSql.ListExportQuickReplies)).AndOpen(Gaps, "The member export does not say which shared replies a member changed"),
            Because(NoTerm)),
        new("omni_routing_agent",
            Open(Gaps, AfterMemberErasure),
            Open(Gaps, NotInMemberExport),
            Because(NoTerm)),
        new("omni_routing_cycle",
            Open(Gaps, AfterMemberErasure),
            Open(Gaps, NotInMemberExport),
            Because(NoTerm)),
        new("omni_routing_settings",
            Because(ActStamp),
            Open(Gaps, "The member export does not say which settings a member changed last"),
            Because(NoTerm)),
        new("omni_tag",
            Because(ActStamp),
            Open(Gaps, "The member export does not say which tags a member created"),
            Because(NoTerm)),
        new("organization",
            Because(NotPersonal),
            Because(NotPersonal),
            Because(NoTerm)),
        new("organization_role",
            Because(NotPersonal),
            By(Sql(DataSubjectSql.GetExportProfile)),
            Because(NoTerm)),
        new("organization_unit",
            Because(ActStamp),
            Open(Gaps, "The member export does not say which units a member created"),
            Because(NoTerm)),
        new("organization_unit_member",
            By(Sql(OrganizationUnitSql.DeleteMemberOrganizationUnitAssignmentsBatch)).AndBecause(ActStamp),
            Open(Gaps, "The member export holds neither the units of a member nor the assignments they made"),
            Because(NoTerm)),
        new("poll",
            Because(AuthoredContent),
            By(Sql(DataSubjectSql.ListExportPolls)).AndOpen(Gaps, "The member export does not say which polls a member closed"),
            By(Sql(RetentionSql.TombstoneExpiredMessages), Sql(RetentionSql.TombstoneClearedMessages))),
        new("poll_vote",
            By(Sql(DataSubjectSql.DeleteMemberPollVotes)),
            By(Sql(DataSubjectSql.ListExportPollVotes))
                .AndBecause("Votes in anonymous polls are left out on purpose (docs/pdp-compliance.md, Polls); the manifest says so."),
            Because("ON DELETE CASCADE from poll, which both tombstone statements of RetentionSql delete.")),
        new("push_device",
            By(Sql(DataSubjectSql.DeleteMemberPushDevices)),
            Open(Gaps, NotInMemberExport),
            By(Sql(RetentionSql.PurgeInvalidatedPushDevices)).AndBecause("An active registration is not aged out (docs/pdp-compliance.md, Push registrations).")),
        new("room",
            Because("The ids of its creator and of a direct pair point at member rows that ScrubMember empties.")
                .AndOpen(Gaps, "Names and topics a member wrote stay with the room after their erasure"),
            By(Sql(DataSubjectSql.ListExportMemberships))
                .AndBecause("Names and topics are left out on purpose: the room records only who created it (docs/pdp-compliance.md)."),
            Because(NoTerm)),
        new("room_board_item",
            Because("An erased member's items stay, without the author's name (docs/pdp-compliance.md, Room board)."),
            By(Sql(DataSubjectSql.ListExportBoardItems)),
            Because("The retention purge does not touch the board (docs/pdp-compliance.md, Room board).")),
        new("room_invitation",
            By(Sql(DataSubjectSql.DeleteMemberRoomInvitations)),
            Open(Gaps, NotInMemberExport),
            Because(NoTerm)),
        new("room_member",
            Open(Gaps, AfterMemberErasure),
            By(Sql(DataSubjectSql.ListExportMemberships)),
            Because(NoTerm)),
        new("schema_migrations",
            Because("Names and checksums of migration scripts, nothing about a person."),
            Because("Names and checksums of migration scripts, nothing about a person."),
            Because(NoTerm)),
        new("staff_contract",
            Because(EmployerRecord),
            Because(EmployerExport),
            Because(WithStaffRecord)),
        new("staff_event",
            Because(EmployerRecord),
            Because(EmployerExport),
            Because(WithStaffRecord)),
        new("staff_key_check",
            Because("A check value of the encryption key, nothing about a person."),
            Because("A check value of the encryption key, nothing about a person."),
            Because(NoTerm)),
        new("staff_pay",
            Because(EmployerRecord),
            Because(EmployerExport),
            Because(WithStaffRecord)),
        new("staff_record",
            By(Sql(DataSubjectSql.UnlinkStaffRecord)).AndBecause(EmployerRecord),
            Because(EmployerExport),
            Because("A term per organization; a person deletes the record once it is over, Nx deletes nothing by itself (docs/pdp-compliance.md).")),
        new("staff_record_file",
            By(Sql(StaffFileSql.DeleteCvsOfRecord)).AndBecause("Other files stay with the record (docs/pdp-compliance.md, Staff records)."),
            Because(EmployerExport),
            Because("Nothing is deleted by term: a file is deleted by its own operation or with its record (docs/pdp-compliance.md).")),
        new("staff_record_reminder",
            Because(EmployerRecord),
            Because(EmployerExport),
            Because(WithStaffRecord)),
        new("staff_year",
            Because(EmployerRecord),
            Because(EmployerExport),
            Because(WithStaffRecord)),
        new("storage_object",
            By(
                    Sql(DataSubjectSql.QueueMemberProfileObjects),
                    Sql(DataSubjectSql.QueueMemberExportObjects),
                    Sql(DataSubjectSql.QueueContactExportObjects),
                    Sql(DataSubjectSql.QueueUnreferencedOmniMedia))
                .AndBecause("Files of chat messages stay with their messages (owner decision 2026-12-19, docs/pdp-compliance.md)."),
            By(Sql(DataSubjectSql.ListExportAttachments)),
            By(
                Sql(RetentionSql.QueueRecalledChatAttachments),
                Sql(RetentionSql.QueueUnusedProfilePictures),
                Sql(RetentionSql.QueueUnsentChatAttachments),
                Sql(RetentionSql.QueueUnheldCustomerMedia),
                Sql(RetentionSql.QueueUnreferencedChatAttachments))),
    ];

    private static RegisteredStatement Sql(string sql, [CallerArgumentExpression(nameof(sql))] string name = "") => new(name, sql);

    private static RegisterCell By(params RegisteredStatement[] statements) => new(statements);

    private static RegisterCell Because(string reason) => new([], reason);

    private static RegisterCell Open(int issue, string missing) => new([], null, issue, missing);
}
