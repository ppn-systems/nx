// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identity.Audit;

namespace Nx.Application.Omnichannel;

/// <summary>The detail of the audit rows of channel accounts, polls and friends.</summary>
internal static class ChannelAuditDetail
{
    /// <summary>A poll act: its kind, the ids it is about and, when it was refused, the code. Never a question, option or choice.</summary>
    public static string ChannelPollAction(byte kind, Guid conversationId, Guid requestId, Guid? messageId, string? refusal = null)
        => AuditDetailJson.Write(w =>
        {
            w.WriteString(AuditDetailKeys.PollAct, kind == 1 ? "vote" : kind == 2 ? "end" : "create");
            w.WriteString(AuditDetailKeys.ConversationId, conversationId);
            w.WriteString(AuditDetailKeys.RequestId, requestId);
            if (messageId is { } message)
            {
                w.WriteString(AuditDetailKeys.MessageId, message);
            }

            if (refusal is not null)
            {
                w.WriteString(AuditDetailKeys.PollLimit, refusal);
            }
        });

    /// <summary>
    /// Accepted warning before a sign-in of a channel account: the platform and the version of the text as integers, and
    /// the identifier of the account when it is a known one.
    /// </summary>
    public static string ChannelAccountWarning(ChannelKind kind, int warningVersion, System.Guid? channelAccountId)
        => AuditDetailJson.Write(w =>
        {
            w.WriteNumber(AuditDetailKeys.ChannelKind, (int)kind);
            w.WriteNumber(AuditDetailKeys.WarningVersion, warningVersion);
            if (channelAccountId is { } account)
            {
                w.WriteString(AuditDetailKeys.ChannelAccountId, account);
            }
        });

    /// <summary>Friend lookup, request or withdrawal detail: the channel account and request identifiers only.</summary>
    public static string FriendRequest(System.Guid channelAccountId, System.Guid requestId)
        => AuditDetailJson.Write(w =>
        {
            w.WriteString(AuditDetailKeys.ChannelAccountId, channelAccountId);
            w.WriteString(AuditDetailKeys.RequestId, requestId);
        });

    /// <summary>Answer to a received friend request: ids only.</summary>
    public static string FriendInvite(System.Guid channelAccountId, System.Guid conversationId, System.Guid messageId, System.Guid? requestId)
        => AuditDetailJson.Write(w =>
        {
            w.WriteString(AuditDetailKeys.ChannelAccountId, channelAccountId);
            w.WriteString(AuditDetailKeys.ConversationId, conversationId);
            w.WriteString(AuditDetailKeys.MessageId, messageId);
            if (requestId is { } request)
            {
                w.WriteString(AuditDetailKeys.RequestId, request);
            }
        });

    /// <summary>Refused friend attempt detail: the channel account identifier and the refusal code only.</summary>
    public static string FriendAttemptRefused(System.Guid channelAccountId, int refusal)
        => AuditDetailJson.Write(w =>
        {
            w.WriteString(AuditDetailKeys.ChannelAccountId, channelAccountId);
            w.WriteNumber(AuditDetailKeys.Refusal, refusal);
        });
}
