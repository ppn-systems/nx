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
/// Every request of the socket clients that waits for a reply takes a side: it is repeated
/// (<c>RequestRetryMode.Idempotent</c>: after a timeout or a retryable rejection, on the same connection), or it is a read
/// that is sent once for a stated reason, or it writes. A mutation (<c>SendMutationAsync</c>) has no retry mode and is
/// always sent once. A read may be repeated only if it writes nothing: no audit row, no counter that locks somebody out,
/// no default row. The tree is scanned because the mode is an argument at the call, which reflection cannot see.
/// </summary>
public sealed partial class SocketRequestRetryTests
{
    // Reads, and the writes that end the same when sent twice or that the server recognises by an id of the client.
    private static readonly HashSet<string> s_repeated = new(StringComparer.Ordinal)
    {
        // Writes.
        "CreatePoll", "ImportCustomers", "MarkConversationRead", "MarkRoomRead", "SendMessage",

        // Reads of chat.
        "GetPolls", "GetRoomHistory", "GetRoomReadStates", "ListAdministeredRooms", "ListMutualGroups", "ListPollVoters",
        "ListPublicChannels", "ListRoomBoardItems", "ListRoomMembers", "SearchRoomMessages", "SyncContacts",
        "SyncConversationLabels", "SyncRoom", "SyncRooms",

        // Reads of identity and of the organization.
        "CountStaffReminders", "GetMemberPictures", "GetMemberProfile", "GetOrganizationChatSettings",
        "GetOrganizationSignInRules", "GetPrivacyNoticeStatus", "GetStaffRecord", "GetStaffRetention", "ListAnnouncements",
        "ListAuditLog", "ListDataSubjectRequests", "ListMemberDeviceSessions", "ListMembersForAdmin", "ListMyAnnouncements",
        "ListOrganizationUnitMembers", "ListOrganizationUnits", "ListPeople", "ListStaffFiles", "ListStaffReminders",
        "SearchOrganizationMembers",

        // Reads of the inbox and of customers.
        "GetCareReport", "GetContact", "GetContactDeals", "GetConversation", "GetCustomerDetails", "GetCustomerTotals",
        "GetFollowUps", "GetGroupParticipants", "GetInboxCounts", "GetRoutingSettings", "ListAgentAvailability",
        "ListChannelAccounts", "ListClosedDeals", "ListCustomerBook", "ListCustomers", "ListEgressProxies",
        "ListInboxConversations", "ListPhoneDuplicates", "ListQuickReplies", "ListTags", "SyncConversation",
        "SyncConversations",

        // Reads of storage.
        "RequestObjectDownload", "RequestStorageLevel", "RequestStorageUsage",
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
        ["GetChannelPollAction"] = "ends an action that waited too long",
        ["RequestObjectDownloadLink"] = "has the Sidecar sign a link",
    };

    private static readonly HashSet<string> s_writes = new(StringComparer.Ordinal)
    {
        "AddInternalNote", "AnswerChannelFriendInvite", "ArchiveDealPipeline", "AuthenticateSession", "ChangeOwnPassword",
        "CloseDeal", "CompleteStaffFileUpload", "CreateChannel", "CreateChannelPoll", "CreateCustomer",
        "CreateDataSubjectRequest", "DeleteLibraryFiles", "EndChannelPoll", "EnsureStaffRecord", "FindChannelFriendByPhone",
        "FinishFollowUp", "GiveSignIn", "LoadOlderConversationHistory", "MergeStaffRecords", "MoveDealStage", "OpenDeal",
        "OpenDirectRoom", "ProvisionMember", "RefreshChannelPoll", "RegisterPushDevice", "ReopenDeal", "RequestObjectUpload",
        "RequestObjectUploadLink", "RequestStaffFileUpload", "ResetMemberPassword", "SendChannelFriendRequest",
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
    public void EveryRequest_IsRepeatedOrSentOnceForAReason()
    {
        List<string> violations = [];
        HashSet<string> seen = new(StringComparer.Ordinal);
        List<string> forwarding = [];
        foreach (string file in RepositoryLayout.SourceFiles("socket/Nx.Socket").Order(StringComparer.Ordinal))
        {
            string relative = RepositoryLayout.Relative(file);
            if (relative.EndsWith("/SocketSession.cs", StringComparison.Ordinal)
                || relative.EndsWith("/ISocketRequestChannel.cs", StringComparison.Ordinal))
            {
                continue;
            }

            foreach ((string packet, bool repeated) in Requests(File.ReadAllText(file)))
            {
                if (packet is "TRequest" or "")
                {
                    forwarding.Add(relative);
                    continue;
                }

                _ = seen.Add(packet);
                violations.AddRange(Check(relative, packet, repeated));
            }
        }

        string[] listed = [.. s_repeated, .. s_readsSentOnce.Keys, .. s_writes];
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
            """;

        (string Packet, bool Repeated)[] requests = [.. Requests(source)];

        Assert.Equal([("ListNewThings", false), ("VotePoll", true), ("ProvisionMember", false), ("OpenDeal", false)], requests);
        _ = Assert.Single(Check("x.cs", "ListNewThings", repeated: false));
        _ = Assert.Single(Check("x.cs", "VotePoll", repeated: true));
        _ = Assert.Single(Check("x.cs", "ListRoomMembers", repeated: false));
    }

    private static IEnumerable<string> Check(string file, string packet, bool repeated)
    {
        if (!s_repeated.Contains(packet) && !s_readsSentOnce.ContainsKey(packet) && !s_writes.Contains(packet))
        {
            yield return $"{file}: {packet} is new. List it as repeated (a read that writes nothing), as a read sent once with its reason, or as a write.";
        }
        else if (repeated != s_repeated.Contains(packet))
        {
            yield return $"{file}: {packet} is {(repeated ? "sent with" : "sent without")} RequestRetryMode.Idempotent, against its list.";
        }
    }

    // The packet of each request in the text, and whether the call names the mode that repeats it. A request that names a
    // type parameter, or no type at all, is a helper sending for its caller.
    private static IEnumerable<(string Packet, bool Repeated)> Requests(string source)
    {
        foreach (Match match in RequestRegex().Matches(source))
        {
            int open = match.Groups["generic"].Success
                ? After(source, match.Groups["generic"].Index, '<', '>')
                : match.Index + match.Length;
            string arguments = source[open..After(source, source.IndexOf('(', open), '(', ')')];
            string packet = match.Groups["reply"].Success ? match.Groups["reply"].Value : match.Groups["packet"].Value;
            yield return (packet, arguments.Contains("RequestRetryMode.Idempotent", StringComparison.Ordinal));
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
    [GeneratedRegex(@"\.(?:(?:RequestPooledAsync|RequestPasswordWriteAsync|WriteAsync)(?:(?<generic><)\s*(?<packet>\w+))?(?(generic)|(?=\())|RequestAsync<(?<reply>\w+?)Reply>)")]
    private static partial Regex RequestRegex();
}
