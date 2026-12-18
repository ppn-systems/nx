// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Application.Chat;
using Nx.Application.Omnichannel.Routing;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Storage;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Domain.Omnichannel;
using Nx.Domain.Omnichannel.Routing;
using Nx.Domain.Storage;

namespace Nx.Application.Omnichannel;

/// <summary>
/// Omnichannel inbox application service. Permissions are re-checked here for every operation (defense in depth);
/// the organization always comes from the authenticated <see cref="RequestContext"/>.
/// </summary>
public sealed partial class OmnichannelService : IOmnichannelService
{
    /// <summary>Version of the Zalo personal-account ToS warning the client shows before a QR login is started.</summary>
    public const int ZaloTosWarningVersion = 1;

    private const int MaxBodyLength = 4000;
    private const int MaxAssignees = 20;
    private const int DefaultPageSize = 100;
    private const int MaxPageSize = 200;
    private static readonly TimeSpan s_qrLoginLifetime = TimeSpan.FromMinutes(3);

    private readonly IChannelAccountStore _accounts;
    private readonly IConnectorCommandStore _commands;
    private readonly IConversationStore _conversations;
    private readonly IMessageStore _messages;
    private readonly IOutboundMessageStore _outbound;
    private readonly IMessageActionStore _actions;
    private readonly IMediaObjectStore _media;
    private readonly IMemberDirectoryReader _memberDirectory;
    private readonly IOmnichannelRealtimeNotifier _realtime;
    private readonly IOmniRoutingStore? _routing;
    private readonly TimeProvider _time;
    private readonly ILogger<OmnichannelService> _logger;

    /// <summary>Initializes a new <see cref="OmnichannelService"/>.</summary>
    public OmnichannelService(
        IChannelAccountStore accounts,
        IConnectorCommandStore commands,
        IConversationStore conversations,
        IMessageStore messages,
        IOutboundMessageStore outbound,
        IMessageActionStore actions,
        IMediaObjectStore media,
        IMemberDirectoryReader memberDirectory,
        IOmnichannelRealtimeNotifier realtime,
        TimeProvider time,
        ILogger<OmnichannelService> logger,
        IOmniRoutingStore? routing = null)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(commands);
        ArgumentNullException.ThrowIfNull(conversations);
        ArgumentNullException.ThrowIfNull(messages);
        ArgumentNullException.ThrowIfNull(outbound);
        ArgumentNullException.ThrowIfNull(actions);
        ArgumentNullException.ThrowIfNull(media);
        ArgumentNullException.ThrowIfNull(memberDirectory);
        ArgumentNullException.ThrowIfNull(realtime);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);

        _accounts = accounts;
        _commands = commands;
        _conversations = conversations;
        _messages = messages;
        _outbound = outbound;
        _actions = actions;
        _media = media;
        _memberDirectory = memberDirectory;
        _realtime = realtime;
        _routing = routing;
        _time = time;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<StartZaloQrLoginResult> StartZaloQrLoginAsync(RequestContext context, Guid channelAccountId, CancellationToken ct = default)
    {
        OpStatus gate = await this.GateAsync(context, Permissions.OmnichannelChannelAccountManage, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return new StartZaloQrLoginResult(gate, Guid.Empty);
        }

        if (channelAccountId != Guid.Empty)
        {
            ChannelAccountRecord? target = await _accounts
                .GetChannelAccountAsync(context.OrganizationId, channelAccountId, ct)
                .ConfigureAwait(false);
            if (target is null || target.Kind != ChannelKind.ZaloPersonal)
            {
                return new StartZaloQrLoginResult(OpStatus.NotFound, Guid.Empty);
            }
        }

        // The wire packet carries no acknowledgement field, so the server records "an admin started a login
        // after the client showed warning version N" on the command row.
        ConnectorCommandRecord command = await _commands.CreateConnectorCommandAsync(
            new ConnectorCommandRecord
            {
                OrganizationId = context.OrganizationId,
                Id = Guid.CreateVersion7(),
                ChannelKind = ChannelKind.ZaloPersonal,
                ChannelAccountId = channelAccountId == Guid.Empty ? null : channelAccountId,
                Kind = ConnectorCommandKind.StartQrLogin,
                State = ConnectorCommandState.Pending,
                RequestedByMemberId = context.MemberId,
                ResultJson = string.Concat("{\"tosWarningVersion\":", ZaloTosWarningVersion.ToString(System.Globalization.CultureInfo.InvariantCulture), "}"),
                ExpiresAt = _time.GetUtcNow().Add(s_qrLoginLifetime),
            },
            ct).ConfigureAwait(false);

        _logger.ZaloQrLoginRequested(context.OrganizationId.Value, context.MemberId.Value, command.Id, ZaloTosWarningVersion);
        return new StartZaloQrLoginResult(OpStatus.Ok, command.Id);
    }

    /// <inheritdoc />
    public async Task<OpStatus> CancelZaloQrLoginAsync(RequestContext context, Guid loginId, CancellationToken ct = default)
    {
        OpStatus gate = await this.GateAsync(context, Permissions.OmnichannelChannelAccountManage, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return gate;
        }

        ConnectorCommandRecord? login = loginId == Guid.Empty
            ? null
            : await _commands.GetConnectorCommandAsync(context.OrganizationId, loginId, ct).ConfigureAwait(false);
        if (login is null
            || login.Kind != ConnectorCommandKind.StartQrLogin
            || login.RequestedByMemberId != context.MemberId)
        {
            return OpStatus.NotFound;
        }

        _ = await _commands.CreateConnectorCommandAsync(
            new ConnectorCommandRecord
            {
                OrganizationId = context.OrganizationId,
                Id = Guid.CreateVersion7(),
                ChannelKind = ChannelKind.ZaloPersonal,
                Kind = ConnectorCommandKind.CancelQrLogin,
                State = ConnectorCommandState.Pending,
                RequestedByMemberId = context.MemberId,
                ExpiresAt = _time.GetUtcNow().Add(s_qrLoginLifetime),
            },
            ct).ConfigureAwait(false);
        return OpStatus.Ok;
    }

    /// <inheritdoc />
    public async Task<ListChannelAccountsResult> ListChannelAccountsAsync(RequestContext context, CancellationToken ct = default)
    {
        OpStatus gate = await this.GateAsync(context, Permissions.OmnichannelConversationRead, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return new ListChannelAccountsResult(gate, [], false);
        }

        bool canManage = context.Permissions.HasPermission(Permissions.OmnichannelChannelAccountManage);
        IReadOnlyList<ChannelAccountRecord> accounts = await _accounts
            .ListChannelAccountsAsync(context.OrganizationId, ct)
            .ConfigureAwait(false);
        if (!canManage)
        {
            // The reason and last connection time are for managers only; redact here so no caller path can skip it.
            ChannelAccountRecord[] redacted = new ChannelAccountRecord[accounts.Count];
            for (int i = 0; i < redacted.Length; i++)
            {
                redacted[i] = accounts[i] with { StateReason = string.Empty, LastConnectedAt = null };
            }

            accounts = redacted;
        }

        return new ListChannelAccountsResult(OpStatus.Ok, accounts, canManage);
    }

    /// <inheritdoc />
    public Task<OpStatus> DisconnectChannelAccountAsync(RequestContext context, Guid channelAccountId, CancellationToken ct = default)
        => this.QueueAccountCommandAsync(context, channelAccountId, ConnectorCommandKind.DisconnectAccount, ct);

    /// <inheritdoc />
    public Task<OpStatus> ReconnectChannelAccountAsync(RequestContext context, Guid channelAccountId, CancellationToken ct = default)
        => this.QueueAccountCommandAsync(context, channelAccountId, ConnectorCommandKind.ReconnectAccount, ct);

    /// <inheritdoc />
    public async Task<SyncOmniConversationsResult> SyncConversationsAsync(RequestContext context, int limit, CancellationToken ct = default)
    {
        OpStatus gate = await this.GateAsync(context, Permissions.OmnichannelConversationRead, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return new SyncOmniConversationsResult(gate, []);
        }

        IReadOnlyList<OmniConversationSummary> conversations = await _conversations
            .ListConversationsForMemberAsync(
                context.OrganizationId,
                context.MemberId,
                ClampPage(limit),
                _routing is not null && !HasAssign(context),
                ct)
            .ConfigureAwait(false);
        return new SyncOmniConversationsResult(OpStatus.Ok, conversations);
    }

    /// <inheritdoc />
    public async Task<SyncOmniConversationResult> SyncConversationAsync(
        RequestContext context,
        Guid conversationId,
        long afterSeq,
        int limit,
        CancellationToken ct = default)
    {
        OpStatus gate = await this.GateAsync(context, Permissions.OmnichannelConversationRead, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return new SyncOmniConversationResult(gate, conversationId, 0, false, []);
        }

        if (afterSeq < 0)
        {
            return new SyncOmniConversationResult(OpStatus.Invalid, conversationId, 0, false, []);
        }

        OmniConversationRecord? conversation = await _conversations
            .GetConversationAsync(context.OrganizationId, conversationId, ct)
            .ConfigureAwait(false);
        if (conversation is null || !await this.CanSeeAsync(context, conversation, ct).ConfigureAwait(false))
        {
            return new SyncOmniConversationResult(OpStatus.NotFound, conversationId, 0, false, []);
        }

        int page = ClampPage(limit);
        IReadOnlyList<OmniMessageRecord> rows = await _messages
            .GetConversationMessagesAsync(context.OrganizationId, conversationId, afterSeq, page + 1, ct)
            .ConfigureAwait(false);

        bool limited = rows.Count > page;
        List<OmniMessageRecord> messages = new(Math.Min(rows.Count, page));
        for (int i = 0; i < rows.Count && i < page; i++)
        {
            messages.Add(rows[i]);
        }

        return new SyncOmniConversationResult(OpStatus.Ok, conversationId, conversation.LastSeq, limited, messages);
    }

    /// <inheritdoc />
    public async Task<OmniAppendMessageResult> SendReplyAsync(
        RequestContext context,
        SendOmniReplyCommand command,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        OpStatus gate = await this.GateAsync(context, Permissions.OmnichannelConversationHandle, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return Failed(gate);
        }

        string body = command.Body?.Trim() ?? string.Empty;
        bool hasAttachment = command.AttachmentObjectId != Guid.Empty;
        if (command.ConversationId == Guid.Empty
            || command.ClientMessageId == Guid.Empty
            || body.Length > MaxBodyLength
            || (body.Length == 0 && !hasAttachment)
            || (hasAttachment && command.QuotedMessageId != Guid.Empty))
        {
            return Failed(OpStatus.Invalid);
        }

        // Only an image the organization already holds (an agent upload or re-hosted provider media) may be sent; an
        // object of another organization is invisible to the tenant-scoped lookup and therefore invalid.
        OmniAttachment? attachment = null;
        if (hasAttachment)
        {
            attachment = await this.ResolveOutboundImageAsync(context, command.AttachmentObjectId, ct).ConfigureAwait(false);
            if (attachment is null)
            {
                return Failed(OpStatus.Invalid);
            }
        }

        OmniConversationRecord? conversation = await _conversations
            .GetConversationAsync(context.OrganizationId, command.ConversationId, ct)
            .ConfigureAwait(false);
        if (conversation is null || !await this.CanSeeAsync(context, conversation, ct).ConfigureAwait(false))
        {
            return Failed(OpStatus.NotFound);
        }

        Guid? quotedMessageId = null;
        if (command.QuotedMessageId != Guid.Empty)
        {
            // A quote must target a delivered, non-recalled, non-note message of the same conversation that the provider can address.
            OmniMessageRecord? quoted = await _messages
                .GetMessageAsync(context.OrganizationId, command.QuotedMessageId, ct)
                .ConfigureAwait(false);
            if (quoted is null || !IsQuotable(quoted, conversation.Id))
            {
                return Failed(OpStatus.Invalid);
            }

            quotedMessageId = quoted.Id;
        }

        if (!IsAssignee(conversation, context) && !HasAssign(context))
        {
            // Self-claim inbox: the first agent who replies to an unassigned conversation becomes its assignee.
            bool firstReplier = conversation.AssigneeMemberIds.Count == 0
                && await this.IsFirstReplierClaimEnabledAsync(context, conversation, ct).ConfigureAwait(false);
            if (!firstReplier)
            {
                return Failed(OpStatus.Forbidden);
            }

            OpStatus claimed = await OmniClaim
                .TryClaimAsync(_conversations, _routing!, context.OrganizationId, conversation, context.MemberId, ct)
                .ConfigureAwait(false);
            if (claimed != OpStatus.Ok)
            {
                return Failed(claimed == OpStatus.Conflict ? OpStatus.Forbidden : claimed);
            }

            await this.PublishConversationChangedAsync(context.OrganizationId, conversation.Id, ct).ConfigureAwait(false);
        }

        ChannelAccountRecord? account = await _accounts
            .GetChannelAccountAsync(context.OrganizationId, conversation.ChannelAccountId, ct)
            .ConfigureAwait(false);
        if (account is null)
        {
            return Failed(OpStatus.NotFound);
        }

        if (account.State != ChannelAccountState.Active)
        {
            return Failed(OpStatus.Unavailable);
        }

        AppendOutboundResult? appended = await _outbound
            .AppendOutboundMessageAsync(
                context.OrganizationId,
                conversation.Id,
                command.ClientMessageId,
                context.MemberId,
                body,
                attachment,
                quotedMessageId,
                ct)
            .ConfigureAwait(false);
        return await this.FinishAppendAsync(context, conversation.Id, appended, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<OmniAppendMessageResult> AddInternalNoteAsync(
        RequestContext context,
        Guid conversationId,
        Guid clientMessageId,
        string body,
        CancellationToken ct = default)
    {
        OpStatus gate = await this.GateAsync(context, Permissions.OmnichannelNoteWrite, ct).ConfigureAwait(false);
        if (gate == OpStatus.Ok && !context.Permissions.HasPermission(Permissions.OmnichannelConversationRead))
        {
            gate = OpStatus.Forbidden;
        }

        if (gate != OpStatus.Ok)
        {
            return Failed(gate);
        }

        string trimmed = body?.Trim() ?? string.Empty;
        if (conversationId == Guid.Empty || clientMessageId == Guid.Empty || trimmed.Length is 0 or > MaxBodyLength)
        {
            return Failed(OpStatus.Invalid);
        }

        if (!await this.CanSeeConversationAsync(context, conversationId, ct).ConfigureAwait(false))
        {
            return Failed(OpStatus.NotFound);
        }

        AppendOutboundResult? appended = await _outbound
            .AppendInternalNoteAsync(context.OrganizationId, conversationId, clientMessageId, context.MemberId, trimmed, ct)
            .ConfigureAwait(false);
        return await this.FinishAppendAsync(context, conversationId, appended, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<OpStatus> SetAssigneesAsync(
        RequestContext context,
        Guid conversationId,
        IReadOnlyList<Guid> assigneeMemberIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(assigneeMemberIds);

        OpStatus gate = await this.GateAsync(context, Permissions.OmnichannelConversationAssign, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return gate;
        }

        if (conversationId == Guid.Empty || assigneeMemberIds.Count > MaxAssignees)
        {
            return OpStatus.Invalid;
        }

        List<MemberId> candidates = new(assigneeMemberIds.Count);
        for (int i = 0; i < assigneeMemberIds.Count; i++)
        {
            candidates.Add(new MemberId(assigneeMemberIds[i]));
        }

        (OpStatus validation, List<MemberId> active) = await OrganizationMemberValidator
            .ValidateTargetMembersAsync(_memberDirectory, context.OrganizationId, candidates, true, ct)
            .ConfigureAwait(false);
        if (validation != OpStatus.Ok)
        {
            return validation == OpStatus.Forbidden ? OpStatus.Invalid : validation;
        }

        List<Guid> ids = new(active.Count);
        for (int i = 0; i < active.Count; i++)
        {
            ids.Add(active[i].Value);
        }

        bool updated = await _conversations
            .SetConversationAssigneesAsync(context.OrganizationId, conversationId, ids, ct)
            .ConfigureAwait(false);
        if (!updated)
        {
            return OpStatus.NotFound;
        }

        await this.PublishConversationChangedAsync(context.OrganizationId, conversationId, ct).ConfigureAwait(false);
        return OpStatus.Ok;
    }

    /// <inheritdoc />
    public async Task<OpStatus> SetStateAsync(
        RequestContext context,
        Guid conversationId,
        ConversationState state,
        CancellationToken ct = default)
    {
        OpStatus gate = await this.GateAsync(context, Permissions.OmnichannelConversationRead, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return gate;
        }

        if (conversationId == Guid.Empty || !Enum.IsDefined(state))
        {
            return OpStatus.Invalid;
        }

        OmniConversationRecord? conversation = await _conversations
            .GetConversationAsync(context.OrganizationId, conversationId, ct)
            .ConfigureAwait(false);
        if (conversation is null || !await this.CanSeeAsync(context, conversation, ct).ConfigureAwait(false))
        {
            return OpStatus.NotFound;
        }

        bool mayAssign = HasAssign(context);
        bool assigneeWithHandle = IsAssignee(conversation, context)
            && context.Permissions.HasPermission(Permissions.OmnichannelConversationHandle);
        if (!mayAssign && !assigneeWithHandle)
        {
            return OpStatus.Forbidden;
        }

        bool updated = await _conversations
            .SetConversationStateAsync(context.OrganizationId, conversationId, state, ct)
            .ConfigureAwait(false);
        if (!updated)
        {
            return OpStatus.NotFound;
        }

        await this.PublishConversationChangedAsync(context.OrganizationId, conversationId, ct).ConfigureAwait(false);
        return OpStatus.Ok;
    }

    /// <inheritdoc />
    public async Task<OpStatus> MarkReadAsync(RequestContext context, Guid conversationId, long upToSeq, CancellationToken ct = default)
    {
        OpStatus gate = await this.GateAsync(context, Permissions.OmnichannelConversationRead, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return gate;
        }

        if (conversationId == Guid.Empty || upToSeq < 0)
        {
            return OpStatus.Invalid;
        }

        if (!await this.CanSeeConversationAsync(context, conversationId, ct).ConfigureAwait(false))
        {
            return OpStatus.NotFound;
        }

        OmniConversationSummary? before = await _conversations
            .GetConversationSummaryAsync(context.OrganizationId, context.MemberId, conversationId, ct)
            .ConfigureAwait(false);
        long? stored = await _conversations
            .MarkConversationReadAsync(context.OrganizationId, conversationId, context.MemberId, upToSeq, ct)
            .ConfigureAwait(false);
        if (stored is not { } position)
        {
            return OpStatus.NotFound;
        }

        if (before is not null)
        {
            await this.TryEnqueueSeenAsync(context, before.Conversation, before.LastReadSeq, position, ct).ConfigureAwait(false);
        }

        return OpStatus.Ok;
    }

    private async Task<OmniAttachment?> ResolveOutboundImageAsync(RequestContext context, Guid objectId, CancellationToken ct)
    {
        StorageObjectRecord? stored = await _media.GetMediaObjectAsync(context.OrganizationId, objectId, ct).ConfigureAwait(false);
        bool usable = stored is { Status: StorageObjectStatus.Committed }
            && stored.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase)
            && (stored.Purpose == StorageObjectPurpose.OmniMedia
                || (stored.Purpose == StorageObjectPurpose.ChatAttachment && stored.RoomId is null));
        return usable ? new OmniAttachment(objectId, stored!.OriginalFileName, stored.ContentType, stored.SizeBytes) : null;
    }

    private static bool HasAssign(RequestContext context)
        => context.Permissions.HasPermission(Permissions.OmnichannelConversationAssign);

    private static OmniAppendMessageResult Failed(OpStatus status) => new(status, Guid.Empty, 0, 0);

    private static int ClampPage(int limit) => limit <= 0 ? DefaultPageSize : Math.Min(limit, MaxPageSize);

    private static bool IsAssignee(OmniConversationRecord conversation, RequestContext context)
    {
        for (int i = 0; i < conversation.AssigneeMemberIds.Count; i++)
        {
            if (conversation.AssigneeMemberIds[i] == context.MemberId.Value)
            {
                return true;
            }
        }

        return false;
    }

    private async Task<bool> CanSeeAsync(RequestContext context, OmniConversationRecord conversation, CancellationToken ct)
    {
        if (_routing is null || HasAssign(context))
        {
            return true;
        }

        RoutingSettings settings = await _routing
            .GetSettingsAsync(context.OrganizationId, conversation.ChannelAccountId, ct)
            .ConfigureAwait(false);
        return OmniVisibilityPolicy.CanSee(settings.Visibility, false, conversation.AssigneeMemberIds, context.MemberId.Value);
    }

    private async Task<bool> CanSeeConversationAsync(RequestContext context, Guid conversationId, CancellationToken ct)
    {
        if (_routing is null || HasAssign(context))
        {
            return true;
        }

        OmniConversationRecord? conversation = await _conversations
            .GetConversationAsync(context.OrganizationId, conversationId, ct)
            .ConfigureAwait(false);
        // A missing conversation is reported by the store call itself.
        return conversation is null || await this.CanSeeAsync(context, conversation, ct).ConfigureAwait(false);
    }

    private async Task<bool> IsFirstReplierClaimEnabledAsync(RequestContext context, OmniConversationRecord conversation, CancellationToken ct)
    {
        if (_routing is null)
        {
            return false;
        }

        RoutingSettings settings = await _routing
            .GetSettingsAsync(context.OrganizationId, conversation.ChannelAccountId, ct)
            .ConfigureAwait(false);
        return settings.Mode == RoutingMode.SelfClaim && settings.AutoAssignFirstReplier;
    }

    private async Task<OpStatus> GateAsync(RequestContext context, string permission, CancellationToken ct)
    {
        MemberRecord? caller = await OrganizationMemberValidator
            .GetActiveCallerAsync(_memberDirectory, context, ct)
            .ConfigureAwait(false);
        if (caller is null)
        {
            return OpStatus.Unauthorized;
        }

        return context.Permissions.HasPermission(permission) ? OpStatus.Ok : OpStatus.Forbidden;
    }

    private async Task<OpStatus> QueueAccountCommandAsync(
        RequestContext context,
        Guid channelAccountId,
        ConnectorCommandKind kind,
        CancellationToken ct)
    {
        OpStatus gate = await this.GateAsync(context, Permissions.OmnichannelChannelAccountManage, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return gate;
        }

        ChannelAccountRecord? account = channelAccountId == Guid.Empty
            ? null
            : await _accounts.GetChannelAccountAsync(context.OrganizationId, channelAccountId, ct).ConfigureAwait(false);
        if (account is null)
        {
            return OpStatus.NotFound;
        }

        _ = await _commands.CreateConnectorCommandAsync(
            new ConnectorCommandRecord
            {
                OrganizationId = context.OrganizationId,
                Id = Guid.CreateVersion7(),
                ChannelKind = account.Kind,
                ChannelAccountId = account.Id,
                Kind = kind,
                State = ConnectorCommandState.Pending,
                RequestedByMemberId = context.MemberId,
                ExpiresAt = _time.GetUtcNow().Add(s_qrLoginLifetime),
            },
            ct).ConfigureAwait(false);
        return OpStatus.Ok;
    }

    private async Task<OmniAppendMessageResult> FinishAppendAsync(
        RequestContext context,
        Guid conversationId,
        AppendOutboundResult? appended,
        CancellationToken ct)
    {
        if (appended is not { } result)
        {
            return Failed(OpStatus.NotFound);
        }

        OmniMessageRecord? message = await _messages
            .GetMessageBySeqAsync(context.OrganizationId, conversationId, result.Seq, ct)
            .ConfigureAwait(false);
        if (message is null)
        {
            return Failed(OpStatus.Fault);
        }

        _logger.ReplyQueued(context.OrganizationId.Value, conversationId, result.Seq, result.Created);

        // Commit first, fan out second, and only when this call created the row (exactly-once effects).
        if (result.Created)
        {
            await this.PublishMessageAsync(context.OrganizationId, message, ct).ConfigureAwait(false);
            await this.PublishConversationChangedAsync(context.OrganizationId, conversationId, ct).ConfigureAwait(false);
        }

        return new OmniAppendMessageResult(OpStatus.Ok, message.Id, message.Seq, message.CreatedAt.ToUnixTimeMilliseconds());
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Realtime push is best-effort; clients converge through the sync operations.")]
    private async Task PublishMessageAsync(OrganizationId organizationId, OmniMessageRecord message, CancellationToken ct)
    {
        try
        {
            await _realtime.PublishOmniMessageAsync(organizationId, message, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _logger.RealtimePublishFailed(ex, organizationId.Value, message.ConversationId);
        }
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Realtime push is best-effort; clients converge through the sync operations.")]
    private async Task PublishConversationChangedAsync(OrganizationId organizationId, Guid conversationId, CancellationToken ct)
    {
        try
        {
            OmniConversationSummary? summary = await _conversations
                .GetConversationSummaryAsync(organizationId, MemberId.Empty, conversationId, ct)
                .ConfigureAwait(false);
            if (summary is not null)
            {
                await _realtime.PublishOmniConversationChangedAsync(organizationId, summary, ct).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _logger.RealtimePublishFailed(ex, organizationId.Value, conversationId);
        }
    }
}
