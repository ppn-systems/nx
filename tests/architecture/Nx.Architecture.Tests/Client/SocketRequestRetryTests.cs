// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests.Client;

/// <summary>
/// Every request of the socket clients that waits for a reply takes one of three sides. A pure read
/// (<c>RequestRetryMode.PureRead</c>) is repeated after a timeout or a retryable rejection and, when its connection is
/// lost, once more on the next one. A request repeated only on the same connection
/// (<c>RequestRetryMode.Idempotent</c>) is a write that ends the same when sent twice, or a read whose screen reads it
/// again by itself. Every other request is never repeated: a read with a stated reason, or a write. A mutation
/// (<c>SendMutationAsync</c>) has no retry mode and is always sent once. A read may be repeated only if it writes
/// nothing: no audit row, no counter that locks somebody out, no default row. The tree is scanned because the mode is an
/// argument at the call, which reflection cannot see.
/// </summary>
public sealed partial class SocketRequestRetryTests
{
    private static readonly HashSet<string> s_pureReads = new(StringComparer.Ordinal)
    {
        // Reads of chat.
        "GetPolls", "GetRoomHistory", "GetRoomReadStates", "ListAdministeredRooms", "ListMutualGroups",
        "ListPollVoters", "ListPublicChannels", "ListRoomBoardItems", "ListRoomMembers", "SearchRoomMessages",
        "SyncRooms",

        // Reads of identity and of the organization.
        "CountStaffReminders", "GetMemberPictures", "GetMemberProfile", "GetOrganizationChatSettings",
        "GetOrganizationSignInRules", "GetPrivacyNoticeStatus", "GetStaffRecord", "GetStaffRetention",
        "ListAnnouncements", "ListAuditLog", "ListDataSubjectRequests", "ListMemberDeviceSessions",
        "ListMembersForAdmin", "ListMyAnnouncements", "ListOrganizationUnitMembers", "ListOrganizationUnits",
        "ListPeople", "ListStaffFiles", "ListStaffReminders", "SearchOrganizationMembers",

        // Reads of the inbox and of customers.
        "GetCareReport", "GetConversation", "GetCustomerTotals", "GetInboxCounts", "GetRoutingSettings",
        "ListAgentAvailability", "ListClosedDeals", "ListCustomerBook", "ListCustomers", "ListEgressProxies",
        "ListPhoneDuplicates", "SyncConversations",

        // Reads of storage.
        "RequestObjectDownload", "RequestStorageLevel", "RequestStorageUsage",
    };

    // Never sent on a second connection.
    private static readonly Dictionary<string, string> s_repeatedOnSameConnection = new(StringComparer.Ordinal)
    {
        // Writes that end the same when sent twice, or that the server recognises by an id of the client.
        ["CreatePoll"] = "a write, recognised by the id of the client",
        ["ImportCustomers"] = "a write that ends the same",
        ["MarkConversationRead"] = "a write that ends the same",
        ["MarkRoomRead"] = "a write that ends the same",
        ["SendMessage"] = "a write, recognised by the id of the client",

        // Reads that their screen sends again by itself: a second send on the next connection would load it twice.
        ["ListInboxConversations"] = "the inbox reads again once the read under way ends",
        ["GetGroupParticipants"] = "the panel reads again once the read under way ends",
        ["GetContactDeals"] = "the care card reads again after a reconnect and would apply both answers",
        ["GetFollowUps"] = "the care card reads again after a reconnect and would apply both answers",
        ["GetCustomerDetails"] = "the record details read again after a reconnect and would apply both answers",
        ["GetContact"] = "the record details read again after a reconnect and would apply both answers",
        ["ListQuickReplies"] = "the workspace loads it again after a reconnect",
        ["SyncConversationLabels"] = "the workspace loads it again after a reconnect",
        ["ListTags"] = "the workspace loads it again after a reconnect",
        ["ListChannelAccounts"] = "the workspace loads it again after a reconnect",
        ["SyncContacts"] = "the workspace loads it again after a reconnect",
        ["SyncRoom"] = "the open conversation is refreshed after a reconnect",
        ["SyncConversation"] = "the open conversation is refreshed after a reconnect",
    };

    private static readonly Dictionary<string, string> s_readsSentOnce = new(StringComparer.Ordinal)
    {
        ["DownloadStaffFile"] = "writes an audit row",
        ["ExportCustomers"] = "writes an audit row",
        ["GetDataSubjectExportDownload"] = "writes an audit row",
        ["ListAdministeredRoomMembers"] = "writes an audit row for a private channel",
        ["ListLibraryFiles"] = "writes an audit row",
        ["ListOverseeRooms"] = "writes an audit row",
        ["OpenStaffFile"] = "writes an audit row",
        ["ReadOverseeRoomHistory"] = "writes an audit row",
        ["RequestLibraryFigures"] = "writes an audit row",
        ["RequestLibraryLinks"] = "writes an audit row and counts against the hourly limit of the member",
        ["RevealStaffValue"] = "writes an audit row",
        ["ListDealPipelines"] = "creates the first pipeline where there is none",
        ["ListDealStages"] = "creates the first pipeline where there is none",
        ["ListOrganizationRoles"] = "creates the system roles where they are missing",
        ["GetLocalDataKeyShare"] = "creates the value of the member where there is none",
        ["GetChannelFriendRequest"] = "ends requests that waited too long",
        ["GetChannelOperationResult"] = "ends an operation that waited too long",
        ["GetChannelPollAction"] = "ends an action that waited too long",
        ["RequestObjectDownloadLink"] = "has the Sidecar sign a link",
        ["WireHello"] = "negotiates the connection it is sent on",
    };

    private static readonly HashSet<string> s_writes = new(StringComparer.Ordinal)
    {
        "AddInternalNote", "AnswerChannelFriendInvite", "ArchiveDealPipeline", "AuthenticateSession", "ChangeOwnPassword",
        "CloseDeal", "CompleteStaffFileUpload", "CreateChannel", "CreateChannelPoll", "CreateCustomer",
        "CreateDataSubjectRequest", "DeleteLibraryFiles", "EndChannelPoll", "EnsureStaffRecord", "FindChannelFriendByPhone",
        "FinishFollowUp", "GiveSignIn", "LoadOlderConversationHistory", "MergeStaffRecords", "MoveDealStage", "OpenDeal",
        "OpenDirectRoom", "ProvisionMember", "RefreshChannelPoll", "RegisterPushDevice", "ReopenDeal", "RequestObjectUpload",
        "RequestObjectUploadLink", "RequestStaffFileUpload", "ResetMemberPassword", "RunChannelAccountOperation",
        "RunChannelWorkspaceOperation", "SendChannelFriendRequest",
        "SendChannelMessage", "SendFriendRequest", "SetContactFollowUp", "SetCustomerDetails", "SetFollowUp",
        "SetOrganizationUnitMembers", "SignInWithPassword", "StartQrLogin", "UndoChannelFriendRequest",
        "UnregisterPushDevice", "UpdateDeal", "UpdateOwnProfile", "UpsertConversationLabel", "UpsertDealPipeline",
        "UpsertDealStage", "UpsertEgressProxy", "UpsertOrganizationRole", "UpsertOrganizationUnit",
        "UpsertQuickReplyTemplate", "UpsertRoomBoardItem", "UpsertTag", "VoteChannelPoll", "VotePoll",
    };

    // Helpers that send for their callers. Their callers are read by the name of the helper, and none of them repeats.
    private static readonly Dictionary<string, string> s_helpers = new(StringComparer.Ordinal)
    {
        ["socket/Nx.Socket/Identity/Members/PasswordWriteRequest.cs"] = "RequestPasswordWriteAsync",
        ["socket/Nx.Socket/Omnichannel/Customers/DealSocketClient.cs"] = "WriteAsync",
    };

    [Fact]
    public void EveryRequest_TakesOneOfTheThreeSides()
    {
        List<string> violations = [];
        HashSet<string> seen = new(StringComparer.Ordinal);
        List<string> forwarding = [];
        foreach (string file in RepositoryLayout.SourceFiles("socket/Nx.Socket").Order(StringComparer.Ordinal))
        {
            string relative = RepositoryLayout.Relative(file);
            foreach ((string packet, string mode) in Requests(File.ReadAllText(file)))
            {
                if (packet is "TRequest" or "")
                {
                    forwarding.Add(relative);
                    continue;
                }

                _ = seen.Add(packet);
                violations.AddRange(Check(relative, packet, mode));
            }
        }

        string[] listed = [.. s_pureReads, .. s_repeatedOnSameConnection.Keys, .. s_readsSentOnce.Keys, .. s_writes];
        violations.AddRange(listed.GroupBy(static name => name).Where(static g => g.Count() > 1).Select(static g => $"{g.Key} is on two lists"));
        violations.AddRange(listed.Distinct().Where(name => !seen.Contains(name)).Select(static name => $"{name} is listed and no client sends it"));

        Assert.Equal(s_helpers.Keys.Order(StringComparer.Ordinal), forwarding.Order(StringComparer.Ordinal));
        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public void TheScan_SeesARequestOnNoListAndOneOnTheWrongSide()
    {
        const string source = """
            _channel.RequestPooledAsync<ListNewThings, ListNewThingsReply, (OpStatus, Guid[])>(p => { }, static r => (r.Status, r.Ids), ct);
            _channel.RequestPooledAsync<VotePoll, VotePollReply, OpStatus>(p => p.Id = Of(id), static r => r.Status, ct, RequestRetryMode.Idempotent);
            await _channel.RequestAsync<ProvisionMemberReply>(lease.Value, RequestTimeouts.Default, ct);
            this.WriteAsync<OpenDeal>(populate, ct);
            await this.SendAsync<ListRoomMembersReply>(lease.Value, RequestTimeouts.Default, RequestRetryMode.PureRead, ct);
            """;

        (string Packet, string Mode)[] requests = [.. Requests(source)];

        Assert.Equal(
            [("ListNewThings", ""), ("VotePoll", "Idempotent"), ("ProvisionMember", ""), ("OpenDeal", ""), ("ListRoomMembers", "PureRead")],
            requests);
        _ = Assert.Single(Check("x.cs", "ListNewThings", string.Empty));
        _ = Assert.Single(Check("x.cs", "VotePoll", "Idempotent"));
        _ = Assert.Single(Check("x.cs", "ListRoomMembers", "Idempotent"));
        _ = Assert.Single(Check("x.cs", "SendMessage", "PureRead"));
    }

    private static IEnumerable<string> Check(string file, string packet, string mode)
    {
        string? listed = s_pureReads.Contains(packet) ? "PureRead"
            : s_repeatedOnSameConnection.ContainsKey(packet) ? "Idempotent"
            : s_readsSentOnce.ContainsKey(packet) || s_writes.Contains(packet) ? string.Empty
            : null;
        if (listed is null)
        {
            yield return $"{file}: {packet} is new. List it as a pure read, as repeated on the same connection only with its reason, as a read sent once with its reason, or as a write.";
        }
        else if (mode != listed)
        {
            yield return $"{file}: {packet} is sent with the retry mode '{mode}' and its list asks for '{listed}'.";
        }
    }

    // The packet of each request in the text, and the retry mode that the call names, if any. A request that names a type
    // parameter, or no type at all, is a helper sending for its caller.
    private static IEnumerable<(string Packet, string Mode)> Requests(string source)
    {
        foreach (Match match in RequestRegex().Matches(source))
        {
            int open = match.Groups["generic"].Success
                ? After(source, match.Groups["generic"].Index, '<', '>')
                : match.Index + match.Length;
            string arguments = source[open..After(source, source.IndexOf('(', open), '(', ')')];
            string packet = match.Groups["reply"].Success ? match.Groups["reply"].Value : match.Groups["packet"].Value;
            yield return (packet, ModeRegex().Match(arguments).Groups["mode"].Value);
        }
    }

    // The index behind the bracket that closes the one at <paramref name="start"/>.
    private static int After(string source, int start, char open, char close)
    {
        int depth = 0;
        for (int i = start; i < source.Length; i++)
        {
            if (source[i] == open)
            {
                depth++;
            }
            else if (source[i] == close && --depth == 0)
            {
                return i + 1;
            }
        }

        throw new InvalidOperationException($"No '{close}' closes the '{open}' at {start}.");
    }

    // The declaration of a helper is not a call: it follows a return type, never a dot.
    [GeneratedRegex(@"\.(?:(?:RequestPooledAsync|RequestPasswordWriteAsync|WriteAsync)(?:(?<generic><)\s*(?<packet>\w+))?(?(generic)|(?=\())|(?:RequestAsync|SendAsync)<(?!TReply>)(?<reply>\w+?)Reply>)")]
    private static partial Regex RequestRegex();

    [GeneratedRegex(@"RequestRetryMode\.(?<mode>Idempotent|PureRead)\b")]
    private static partial Regex ModeRegex();
}
