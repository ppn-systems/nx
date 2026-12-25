// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Microsoft.Extensions.Logging;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.FriendRequests;
using Nx.Domain.Omnichannel;

namespace Nx.Connector.Zalo.Internal;

/// <summary>Structured log messages. Parameters are ids, counters, and states only — never text, names, cookies, or QR data.</summary>
internal static partial class Logging
{
    [LoggerMessage(EventId = 5200, Level = LogLevel.Information, Message = "Zalo connector started (environment {Environment}).")]
    public static partial void Started(this ILogger logger, string environment);

    [LoggerMessage(EventId = 5201, Level = LogLevel.Information, Message = "Zalo connector stopped.")]
    public static partial void Stopped(this ILogger logger);

    [LoggerMessage(EventId = 5202, Level = LogLevel.Information, Message = "Runtime started for account {ChannelAccountId} in organization {OrganizationId}.")]
    public static partial void RuntimeStarted(this ILogger logger, Guid channelAccountId, Guid organizationId);

    [LoggerMessage(EventId = 5203, Level = LogLevel.Information, Message = "Runtime stopped for account {ChannelAccountId}.")]
    public static partial void RuntimeStopped(this ILogger logger, Guid channelAccountId);

    [LoggerMessage(EventId = 5204, Level = LogLevel.Warning, Message = "Account {ChannelAccountId} moved to state {State} (reason {Reason}).")]
    public static partial void AccountStateChanged(this ILogger logger, Guid channelAccountId, ChannelAccountState state, string reason);

    [LoggerMessage(EventId = 5206, Level = LogLevel.Warning, Message = "Failed to process inbound message for account {ChannelAccountId} ({ErrorType}).")]
    public static partial void InboundFailed(this ILogger logger, string errorType, Guid channelAccountId);

    [LoggerMessage(EventId = 5208, Level = LogLevel.Information, Message = "Zalo uid lease for account {ChannelAccountId} is held by another replica; not starting.")]
    public static partial void LeaseUnavailable(this ILogger logger, Guid channelAccountId);

    [LoggerMessage(EventId = 5209, Level = LogLevel.Warning, Message = "Lease connection lost; stopping {Count} runtime(s).")]
    public static partial void LeaseLost(this ILogger logger, int count);

    [LoggerMessage(EventId = 5210, Level = LogLevel.Information, Message = "Connector command {CommandId} ({Kind}) finished as {State}.")]
    public static partial void CommandFinished(this ILogger logger, Guid commandId, ConnectorCommandKind kind, ConnectorCommandState state);

    [LoggerMessage(EventId = 5211, Level = LogLevel.Warning, Message = "Connector command {CommandId} crashed ({ErrorType}).")]
    public static partial void CommandCrashed(this ILogger logger, string errorType, Guid commandId);

    [LoggerMessage(EventId = 5212, Level = LogLevel.Information, Message = "Outbound job {JobId} finished as {Outcome}.")]
    public static partial void OutboundFinished(this ILogger logger, Guid jobId, string outcome);

    [LoggerMessage(EventId = 5213, Level = LogLevel.Warning, Message = "Sweep failed ({ErrorType}).")]
    public static partial void SweepFailed(this ILogger logger, string errorType);

    [LoggerMessage(EventId = 5214, Level = LogLevel.Warning, Message = "Runtime for account {ChannelAccountId} did not stop within the shutdown budget.")]
    public static partial void ShutdownTimeout(this ILogger logger, Guid channelAccountId);

    [LoggerMessage(EventId = 5218, Level = LogLevel.Information, Message = "Avatar of a contact of account {ChannelAccountId} was {Outcome}.")]
    public static partial void AvatarChecked(this ILogger logger, Guid channelAccountId, string outcome);

    [LoggerMessage(EventId = 5219, Level = LogLevel.Warning, Message = "Avatar check of account {ChannelAccountId} failed ({ErrorType}); the worker continues.")]
    public static partial void AvatarStoreFailed(this ILogger logger, Guid channelAccountId, string errorType);

    [LoggerMessage(EventId = 5220, Level = LogLevel.Information, Message = "Runtime of account {ChannelAccountId} ended and was removed; its lease was released.")]
    public static partial void RuntimeRemoved(this ILogger logger, Guid channelAccountId);

    [LoggerMessage(EventId = 5230, Level = LogLevel.Warning, Message = "Database role {Role} is privileged (superuser={Super}, bypassrls={Bypass}); row-level security is NOT enforced; allowed only because NX_ENVIRONMENT=Development.")]
    public static partial void PrivilegedRoleAllowedInDevelopment(this ILogger logger, string role, bool super, bool bypass);

    [LoggerMessage(EventId = 5231, Level = LogLevel.Critical, Message = "Refusing to start: database role {Role} has superuser={Super} bypassrls={Bypass}; row-level security would not be enforced. Use a non-superuser, non-BYPASSRLS login role (see docs/deploy/README.md).")]
    public static partial void PrivilegedRoleRefused(this ILogger logger, string role, bool super, bool bypass);

    [LoggerMessage(EventId = 5227, Level = LogLevel.Information, Message = "Expired {Count} stale Zalo connector commands of an organization.")]
    public static partial void CommandsExpired(this ILogger logger, int count);

    [LoggerMessage(EventId = 5232, Level = LogLevel.Warning, Message = "Notification listener failed ({ErrorType}); it reconnects with backoff.")]
    public static partial void ListenerFailed(this ILogger logger, string errorType);

    [LoggerMessage(EventId = 5233, Level = LogLevel.Warning, Message = "Provider call for outbound job {JobId} timed out; the outcome is unknown and the job is not retried.")]
    public static partial void OutboundSendTimedOut(this ILogger logger, Guid jobId);

    [LoggerMessage(EventId = 5234, Level = LogLevel.Warning, Message = "Outbound delivery pass for account {ChannelAccountId} failed ({ErrorType}); later signals still run.")]
    public static partial void OutboundPumpFailed(this ILogger logger, Guid channelAccountId, string errorType);

    [LoggerMessage(EventId = 5235, Level = LogLevel.Warning, Message = "Sweep step {Stage} failed ({ErrorType}); the rest of the sweep continues.")]
    public static partial void SweepItemFailed(this ILogger logger, string stage, string errorType);

    [LoggerMessage(EventId = 5236, Level = LogLevel.Warning, Message = "Audit write for channel account {ChannelAccountId} of organization {OrganizationId} (action {Action}) failed ({ErrorType}); the command result is unchanged.")]
    public static partial void ChannelAccountAuditFailed(this ILogger logger, Guid organizationId, Guid channelAccountId, byte action, string errorType);

    [LoggerMessage(EventId = 5240, Level = LogLevel.Information, Message = "Unclassified Zalo content: msgType {MsgType}, action {Action}, content {ContentKind}, properties [{PropertyNames}].")]
    public static partial void ContentShapeObserved(this ILogger logger, string msgType, string action, string contentKind, string propertyNames);

    [LoggerMessage(EventId = 5241, Level = LogLevel.Information, Message = "History backfill for account {ChannelAccountId} completed: {Enqueued} enqueued, {Duplicates} duplicates, {Skipped} skipped.")]
    public static partial void BackfillCompleted(this ILogger logger, Guid channelAccountId, int enqueued, int duplicates, int skipped);

    [LoggerMessage(EventId = 5242, Level = LogLevel.Information, Message = "History backfill for account {ChannelAccountId} deferred ({Depth} live messages queued, deferral {Deferrals}).")]
    public static partial void BackfillDeferred(this ILogger logger, Guid channelAccountId, int depth, int deferrals);

    [LoggerMessage(EventId = 5243, Level = LogLevel.Warning, Message = "History backfill for account {ChannelAccountId} was refused by the provider; backing off {DelaySeconds} s.")]
    public static partial void BackfillBackedOff(this ILogger logger, Guid channelAccountId, int delaySeconds);

    [LoggerMessage(EventId = 5244, Level = LogLevel.Warning, Message = "History backfill for account {ChannelAccountId} failed; it is retried on the next reconnect ({ErrorType}).")]
    public static partial void BackfillFailed(this ILogger logger, string errorType, Guid channelAccountId);

    [LoggerMessage(EventId = 5245, Level = LogLevel.Debug, Message = "Group directory refreshed for account {ChannelAccountId}: {Groups} groups.")]
    public static partial void GroupDirectoryRefreshed(this ILogger logger, Guid channelAccountId, int groups);

    [LoggerMessage(EventId = 5247, Level = LogLevel.Information, Message = "Friend command {CommandId} ({Kind}) finished as {Status}.")]
    public static partial void FriendCommandFinished(this ILogger logger, Guid commandId, ConnectorCommandKind kind, ChannelFriendRequestStatus status);

    [LoggerMessage(EventId = 5248, Level = LogLevel.Warning, Message = "Friend command {CommandId} ({Kind}) refused: {Reason}.")]
    public static partial void FriendCommandRefused(this ILogger logger, Guid commandId, ConnectorCommandKind kind, string reason);

    [LoggerMessage(EventId = 5246, Level = LogLevel.Warning, Message = "Group directory refresh failed for account {ChannelAccountId} ({Failure}); the stale list is kept.")]
    public static partial void GroupDirectoryRefreshFailed(this ILogger logger, Guid channelAccountId, string failure);

    [LoggerMessage(EventId = 5250, Level = LogLevel.Information, Message = "Conversation marker {Kind} of conversation {ConversationId} was sent to the provider.")]
    public static partial void MarkerFlushed(this ILogger logger, Guid conversationId, ConversationMarkerKind kind);

    [LoggerMessage(EventId = 5251, Level = LogLevel.Warning, Message = "Conversation marker {Kind} of conversation {ConversationId} failed on attempt {Attempts} ({ErrorCode}).")]
    public static partial void MarkerFailed(this ILogger logger, Guid conversationId, ConversationMarkerKind kind, int attempts, string errorCode);

    [LoggerMessage(EventId = 5252, Level = LogLevel.Warning, Message = "Conversation marker {Kind} of conversation {ConversationId} was reverted ({ErrorCode}).")]
    public static partial void MarkerReverted(this ILogger logger, Guid conversationId, ConversationMarkerKind kind, string errorCode);

    [LoggerMessage(EventId = 5253, Level = LogLevel.Warning, Message = "Marker sync of account {ChannelAccountId} was throttled by the provider; paused for {BackoffSeconds} s.")]
    public static partial void MarkerBlocked(this ILogger logger, Guid channelAccountId, int backoffSeconds);

    [LoggerMessage(EventId = 5254, Level = LogLevel.Warning, Message = "Marker sync pass for account {ChannelAccountId} failed ({ErrorType}); later signals still run.")]
    public static partial void MarkerPassFailed(this ILogger logger, Guid channelAccountId, string errorType);

    [LoggerMessage(EventId = 5255, Level = LogLevel.Information, Message = "Marker pull of account {ChannelAccountId} changed {ChangedCount} conversations.")]
    public static partial void MarkerPulled(this ILogger logger, Guid channelAccountId, int changedCount);

    [LoggerMessage(EventId = 5256, Level = LogLevel.Warning, Message = "Marker pull of account {ChannelAccountId} failed ({ErrorType}); it is retried later.")]
    public static partial void MarkerPullFailed(this ILogger logger, Guid channelAccountId, string errorType);

    [LoggerMessage(EventId = 5257, Level = LogLevel.Information, Message = "Group history backfill for account {ChannelAccountId} completed: {Groups} groups ({FailedGroups} failed), {Enqueued} enqueued, {Duplicates} duplicates, {Skipped} skipped.")]
    public static partial void BackfillGroupsCompleted(this ILogger logger, Guid channelAccountId, int groups, int failedGroups, int enqueued, int duplicates, int skipped);

    [LoggerMessage(EventId = 5258, Level = LogLevel.Information, Message = "Older history load for account {ChannelAccountId} finished {Status}: {Enqueued} enqueued, {Duplicates} duplicates, {Skipped} skipped.")]
    public static partial void HistoryLoadCompleted(this ILogger logger, Guid channelAccountId, string status, int enqueued, int duplicates, int skipped);

    [LoggerMessage(EventId = 5259, Level = LogLevel.Warning, Message = "Connector command {CommandId} failed at the provider ({ErrorType}).")]
    public static partial void CommandProviderFailed(this ILogger logger, string errorType, Guid commandId);

    [LoggerMessage(EventId = 5262, Level = LogLevel.Warning, Message = "Connector command {CommandId} ({Kind}) has an unknown or unrecorded outcome; it is left to expire.")]
    public static partial void CommandOutcomeUnknown(this ILogger logger, Guid commandId, ConnectorCommandKind kind);

    [LoggerMessage(EventId = 5260, Level = LogLevel.Warning, Message = "Runtime of account {ChannelAccountId} ended with an unreported failure ({ErrorType}).")]
    public static partial void RuntimeEndFailed(this ILogger logger, Guid channelAccountId, string errorType);

    [LoggerMessage(EventId = 5263, Level = LogLevel.Warning, Message = "Listener of account {ChannelAccountId} did not end after its stop; its lease stays held until it does.")]
    public static partial void ListenerAbandoned(this ILogger logger, Guid channelAccountId);

    [LoggerMessage(EventId = 5264, Level = LogLevel.Warning, Message = "Listener of account {ChannelAccountId} was not connected and reported nothing within its limit; ending it.")]
    public static partial void ListenerSilent(this ILogger logger, Guid channelAccountId);

    [LoggerMessage(EventId = 5265, Level = LogLevel.Warning, Message = "Account {ChannelAccountId} could not sign in through its proxy ({ErrorType}).")]
    public static partial void ProxyConnectFailed(this ILogger logger, string errorType, Guid channelAccountId);

    [LoggerMessage(EventId = 5266, Level = LogLevel.Information, Message = "NX_CHANNEL_PROXY_KEY is not set; proxies with a user name and password cannot be used.")]
    public static partial void ProxyKeyAbsent(this ILogger logger);

    [LoggerMessage(EventId = 5267, Level = LogLevel.Warning, Message = "NX_CHANNEL_PROXY_KEY is not the base64 encoding of 32 bytes; proxies with a user name and password cannot be used.")]
    public static partial void ProxyKeyInvalid(this ILogger logger);

    [LoggerMessage(EventId = 5268, Level = LogLevel.Warning, Message = "A sign-in could not go through its proxy ({ErrorType}); command {CommandId}.")]
    public static partial void ProxyLoginFailed(this ILogger logger, string errorType, Guid commandId);

    [LoggerMessage(EventId = 5269, Level = LogLevel.Information, Message = "Account {ChannelAccountId} lost its connection after {ConnectedSeconds} s (loss {LossCount} of this run).")]
    public static partial void ConnectionLost(this ILogger logger, Guid channelAccountId, long connectedSeconds, int lossCount);

    [LoggerMessage(EventId = 5280, Level = LogLevel.Information, Message = "A recall on account {ChannelAccountId} was dropped: {Outcome}.")]
    public static partial void RecallDropped(this ILogger logger, Guid channelAccountId, string outcome);

    [LoggerMessage(EventId = 5261, Level = LogLevel.Warning, Message = "Releasing a Zalo uid lease failed ({ErrorType}); the lock ends with its connection.")]
    public static partial void LeaseReleaseFailed(this ILogger logger, string errorType);
}
