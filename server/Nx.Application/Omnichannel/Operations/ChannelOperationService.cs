// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel.Commands;
using Nx.Abstractions.Omnichannel.Operations;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Abstractions.Persistence.Omnichannel.Conversations;
using Nx.Abstractions.Persistence.Omnichannel.Messaging;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Operations;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Messaging;

namespace Nx.Application.Omnichannel.Operations;

/// <summary>Queues and inspects extended platform operations and outbound typing.</summary>
public sealed class ChannelOperationService : IChannelOperationService
{
    private static readonly TimeSpan s_commandLifetime = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan s_typingLifetime = TimeSpan.FromSeconds(10);

    private readonly IChannelAccountStore _accounts;
    private readonly IConnectorCommandStore _commands;
    private readonly IChannelMessageStore _messages;
    private readonly CallerAccessGuard _guard;
    private readonly TimeProvider _time;

    /// <summary>Initializes a new <see cref="ChannelOperationService"/>.</summary>
    public ChannelOperationService(
        IChannelAccountStore accounts,
        IConnectorCommandStore commands,
        IChannelMessageStore messages,
        CallerAccessGuard guard,
        TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(commands);
        ArgumentNullException.ThrowIfNull(messages);
        ArgumentNullException.ThrowIfNull(guard);
        ArgumentNullException.ThrowIfNull(time);
        _accounts = accounts;
        _commands = commands;
        _messages = messages;
        _guard = guard;
        _time = time;
    }

    /// <inheritdoc />
    public async Task<ChannelOperationOutcome> RunAccountOperationAsync(
        RequestContext context,
        RunAccountOperationInput input,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);

        OpStatus gate = await _guard.RequirePermissionAsync(context, Permissions.OmnichannelChannelAccountManage, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return EmptyOutcome(gate);
        }

        if (input.ChannelAccountId == Guid.Empty || !Enum.IsDefined(input.Kind))
        {
            return EmptyOutcome(OpStatus.Invalid);
        }

        ChannelAccountRecord? account = await _accounts
            .GetChannelAccountAsync(context.OrganizationId, input.ChannelAccountId, ct)
            .ConfigureAwait(false);
        if (account is null)
        {
            return EmptyOutcome(OpStatus.NotFound);
        }

        if (!SupportsAccountOperation(ChannelCapabilitiesTable.For(account.Kind), input.Kind))
        {
            return EmptyOutcome(OpStatus.Invalid);
        }

        if (account.State != ChannelAccountState.Active)
        {
            return EmptyOutcome(OpStatus.Conflict);
        }

        DateTimeOffset now = _time.GetUtcNow();
        ConnectorCommandRecord command = await _commands.CreateConnectorCommandAsync(
            new ConnectorCommandRecord
            {
                OrganizationId = context.OrganizationId,
                Id = Guid.CreateVersion7(),
                ChannelKind = account.Kind,
                ChannelAccountId = account.Id,
                Kind = ConnectorCommandKind.RunAccountOperation,
                State = ConnectorCommandState.Pending,
                RequestedByMemberId = context.MemberId,
                PayloadJson = JsonSerializer.Serialize(
                    new ChannelAccountCommandRequest(
                        (int)input.Kind,
                        input.TargetId,
                        input.SecondaryValue,
                        input.TextValue,
                        input.NumberValue,
                        input.FlagValue,
                        input.AttachmentObjectId,
                        input.Items),
                    ConnectorCommandJsonContext.Default.ChannelAccountCommandRequest),
                ExpiresAt = now.Add(s_commandLifetime),
            },
            ct).ConfigureAwait(false);

        return new ChannelOperationOutcome(OpStatus.Ok, command.Id, ChannelOperationState.Pending, string.Empty, string.Empty, 0, account.Id, string.Empty, []);
    }

    /// <inheritdoc />
    public async Task<ChannelOperationOutcome> RunWorkspaceOperationAsync(
        RequestContext context,
        RunWorkspaceOperationInput input,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);

        if (!Enum.IsDefined(input.Kind))
        {
            return EmptyOutcome(OpStatus.Invalid);
        }

        string requiredPermission = IsReadOnlyWorkspaceOperation(input.Kind)
            ? Permissions.OmnichannelConversationRead
            : Permissions.OmnichannelConversationHandle;

        OpStatus gate = await _guard.RequirePermissionAsync(context, requiredPermission, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return EmptyOutcome(gate);
        }

        Guid accountId;
        string providerThreadId = string.Empty;
        bool isGroup = false;
        if (input.ConversationId != Guid.Empty)
        {
            RoutedConversation? visible = await _guard.FindVisibleAsync(context, input.ConversationId, ct).ConfigureAwait(false);
            if (visible is null)
            {
                return EmptyOutcome(OpStatus.NotFound);
            }

            accountId = visible.Conversation.ChannelAccountId;
            providerThreadId = visible.Conversation.ProviderThreadId;
            isGroup = visible.Conversation.Kind == ChannelConversationKind.Group;
        }
        else if (input.ChannelAccountId != Guid.Empty)
        {
            accountId = input.ChannelAccountId;
        }
        else
        {
            return EmptyOutcome(OpStatus.Invalid);
        }

        ChannelAccountRecord? account = await _accounts
            .GetChannelAccountAsync(context.OrganizationId, accountId, ct)
            .ConfigureAwait(false);
        if (account is null)
        {
            return EmptyOutcome(OpStatus.NotFound);
        }

        if (!SupportsWorkspaceOperation(ChannelCapabilitiesTable.For(account.Kind), input.Kind))
        {
            return EmptyOutcome(OpStatus.Invalid);
        }

        if (account.State != ChannelAccountState.Active)
        {
            return EmptyOutcome(OpStatus.Conflict);
        }

        string providerMessageId = string.Empty;
        string providerCliMessageId = string.Empty;
        long numberValue = input.NumberValue;
        if (input.MessageId != Guid.Empty)
        {
            ChannelMessageRecord? message = await _messages
                .GetMessageAsync(context.OrganizationId, input.MessageId, ct)
                .ConfigureAwait(false);
            if (message is null || (input.ConversationId != Guid.Empty && message.ConversationId != input.ConversationId))
            {
                return EmptyOutcome(OpStatus.NotFound);
            }

            providerMessageId = message.ProviderMessageId ?? string.Empty;
            providerCliMessageId = message.ProviderCliMessageId ?? string.Empty;
            if (numberValue == 0 && message.Poll is not null)
            {
                numberValue = message.Poll.ProviderPollId;
            }
        }

        DateTimeOffset now = _time.GetUtcNow();
        ConnectorCommandRecord command = await _commands.CreateConnectorCommandAsync(
            new ConnectorCommandRecord
            {
                OrganizationId = context.OrganizationId,
                Id = Guid.CreateVersion7(),
                ChannelKind = account.Kind,
                ChannelAccountId = account.Id,
                Kind = ConnectorCommandKind.RunWorkspaceOperation,
                State = ConnectorCommandState.Pending,
                RequestedByMemberId = context.MemberId,
                PayloadJson = JsonSerializer.Serialize(
                    new ChannelWorkspaceCommandRequest(
                        (int)input.Kind,
                        providerThreadId,
                        isGroup,
                        providerMessageId,
                        providerCliMessageId,
                        input.TargetId,
                        input.SecondaryValue,
                        input.TextValue,
                        numberValue,
                        input.SecondNumberValue,
                        input.FlagValue,
                        input.AttachmentObjectId,
                        input.Items),
                    ConnectorCommandJsonContext.Default.ChannelWorkspaceCommandRequest),
                ExpiresAt = now.Add(s_commandLifetime),
            },
            ct).ConfigureAwait(false);

        return new ChannelOperationOutcome(OpStatus.Ok, command.Id, ChannelOperationState.Pending, string.Empty, string.Empty, 0, account.Id, string.Empty, []);
    }

    /// <inheritdoc />
    public async Task<ChannelOperationOutcome> GetOperationResultAsync(
        RequestContext context,
        Guid commandId,
        CancellationToken ct = default)
    {
        if (commandId == Guid.Empty)
        {
            return EmptyOutcome(OpStatus.Invalid);
        }

        ConnectorCommandRecord? command = await _commands
            .GetConnectorCommandAsync(context.OrganizationId, commandId, ct)
            .ConfigureAwait(false);
        if (command is null
            || command.Kind is not (ConnectorCommandKind.RunAccountOperation or ConnectorCommandKind.RunWorkspaceOperation)
            || command.RequestedByMemberId != context.MemberId)
        {
            return EmptyOutcome(OpStatus.NotFound);
        }

        string requiredPermission = command.Kind == ConnectorCommandKind.RunWorkspaceOperation
            ? Permissions.OmnichannelConversationRead
            : Permissions.OmnichannelChannelAccountManage;
        OpStatus gate = await _guard.RequirePermissionAsync(context, requiredPermission, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return EmptyOutcome(gate);
        }

        if (command.State is ConnectorCommandState.Pending or ConnectorCommandState.Running)
        {
            if (command.ExpiresAt <= _time.GetUtcNow())
            {
                await _commands.UpdateConnectorCommandAsync(
                    context.OrganizationId,
                    command.Id,
                    ConnectorCommandState.Expired,
                    JsonSerializer.Serialize(
                        new ChannelOperationCommandResult(ConnectorCommandStatuses.Expired, Reason: ConnectorCommandReasons.Expired),
                        ConnectorCommandJsonContext.Default.ChannelOperationCommandResult),
                    ct).ConfigureAwait(false);
                return new ChannelOperationOutcome(OpStatus.Ok, command.Id, ChannelOperationState.Expired, string.Empty, string.Empty, 0, Guid.Empty, ConnectorCommandReasons.Expired, []);
            }

            return new ChannelOperationOutcome(OpStatus.Ok, command.Id, ChannelOperationState.Pending, string.Empty, string.Empty, 0, command.ChannelAccountId ?? Guid.Empty, string.Empty, []);
        }

        ChannelOperationCommandResult? parsed = TryParseResult(command.PayloadJson);
#pragma warning disable IDE0072 // Pending and Running return above; remaining states map to terminal outcomes.
        ChannelOperationState terminal = command.State switch
        {
            ConnectorCommandState.Succeeded => ChannelOperationState.Succeeded,
            ConnectorCommandState.Expired => ChannelOperationState.Expired,
            _ => ChannelOperationState.Failed,
        };
#pragma warning restore IDE0072

        List<ChannelOperationItemResult> items = [];
        if (parsed?.Items is { Length: > 0 })
        {
            for (int i = 0; i < parsed.Items.Length; i++)
            {
                ChannelOperationItemPayload item = parsed.Items[i];
                items.Add(new ChannelOperationItemResult(
                    item.Id,
                    item.SecondaryId,
                    item.Title,
                    item.Subtitle,
                    item.Detail,
                    item.Badge,
                    item.Count,
                    item.TimestampUnixMs,
                    item.Enabled));
            }
        }

        return new ChannelOperationOutcome(
            OpStatus.Ok,
            command.Id,
            terminal,
            parsed?.SummaryCode ?? string.Empty,
            parsed?.TextResult ?? string.Empty,
            parsed?.NumberResult ?? 0,
            command.ChannelAccountId ?? Guid.Empty,
            parsed?.Reason ?? string.Empty,
            items);
    }

    /// <inheritdoc />
    public async Task<OpStatus> SendConversationTypingAsync(
        RequestContext context,
        Guid conversationId,
        bool isTyping,
        CancellationToken ct = default)
    {
        OpStatus gate = await _guard.RequirePermissionAsync(context, Permissions.OmnichannelConversationHandle, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return gate;
        }

        if (conversationId == Guid.Empty)
        {
            return OpStatus.Invalid;
        }

        RoutedConversation? visible = await _guard.FindVisibleAsync(context, conversationId, ct).ConfigureAwait(false);
        if (visible is null)
        {
            return OpStatus.NotFound;
        }

        ChannelAccountRecord? account = await _accounts
            .GetChannelAccountAsync(context.OrganizationId, visible.Conversation.ChannelAccountId, ct)
            .ConfigureAwait(false);
        if (account is null)
        {
            return OpStatus.NotFound;
        }

        if (!ChannelCapabilitiesTable.For(account.Kind).MessagePinsAndReceipts)
        {
            return OpStatus.Invalid;
        }

        if (account.State != ChannelAccountState.Active)
        {
            return OpStatus.Conflict;
        }

        DateTimeOffset now = _time.GetUtcNow();
        _ = await _commands.CreateConnectorCommandAsync(
            new ConnectorCommandRecord
            {
                OrganizationId = context.OrganizationId,
                Id = Guid.CreateVersion7(),
                ChannelKind = account.Kind,
                ChannelAccountId = account.Id,
                Kind = ConnectorCommandKind.SendTyping,
                State = ConnectorCommandState.Pending,
                RequestedByMemberId = context.MemberId,
                PayloadJson = JsonSerializer.Serialize(
                    new ChannelWorkspaceCommandRequest(
                        0,
                        visible.Conversation.ProviderThreadId,
                        visible.Conversation.Kind == ChannelConversationKind.Group,
                        FlagValue: isTyping),
                    ConnectorCommandJsonContext.Default.ChannelWorkspaceCommandRequest),
                ExpiresAt = now.Add(s_typingLifetime),
            },
            ct).ConfigureAwait(false);

        return OpStatus.Ok;
    }

    private static ChannelOperationOutcome EmptyOutcome(OpStatus status)
        => new(status, Guid.Empty, ChannelOperationState.Failed, string.Empty, string.Empty, 0, Guid.Empty, string.Empty, []);

    private static ChannelOperationCommandResult? TryParseResult(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize(json, ConnectorCommandJsonContext.Default.ChannelOperationCommandResult);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool SupportsAccountOperation(ChannelCapabilities caps, ChannelAccountOperationKind kind)
#pragma warning disable IDE0072 // Range arms cover all defined ChannelAccountOperationKind values.
        => kind switch
        {
            >= ChannelAccountOperationKind.FetchAccountInfo and <= ChannelAccountOperationKind.UpdateActiveStatus
                => caps.AccountProfileManagement,
            >= ChannelAccountOperationKind.ListProviderLabels and <= ChannelAccountOperationKind.UpdateProviderLabels
                => caps.ProviderLabels,
            >= ChannelAccountOperationKind.ListProviderQuickMessages and <= ChannelAccountOperationKind.RemoveProviderQuickMessages
                => caps.ProviderQuickMessages,
            _ => false,
        };
#pragma warning restore IDE0072

    private static bool SupportsWorkspaceOperation(ChannelCapabilities caps, ChannelWorkspaceOperationKind kind)
#pragma warning disable IDE0072 // Range arms cover all defined ChannelWorkspaceOperationKind values.
        => kind switch
        {
            ChannelWorkspaceOperationKind.SendOriginalPhoto => caps.OriginalPhoto,
            >= ChannelWorkspaceOperationKind.SendVideo and <= ChannelWorkspaceOperationKind.ForwardMessage => caps.RichVideoAndLinks,
            >= ChannelWorkspaceOperationKind.SendSticker and <= ChannelWorkspaceOperationKind.ListTenorStickers => caps.StickersAndGifs,
            >= ChannelWorkspaceOperationKind.PinMessage and <= ChannelWorkspaceOperationKind.PinGroupMessage => caps.MessagePinsAndReceipts,
            >= ChannelWorkspaceOperationKind.CreateReminder and <= ChannelWorkspaceOperationKind.GetReminderResponses => caps.RemindersAndAutoReply,
            >= ChannelWorkspaceOperationKind.CreateGroupNote and <= ChannelWorkspaceOperationKind.ListGroupBoard => caps.GroupBoard,
            >= ChannelWorkspaceOperationKind.AddPollOptions and <= ChannelWorkspaceOperationKind.SharePoll => caps.PollManagement,
            >= ChannelWorkspaceOperationKind.ListArchivedChats and <= ChannelWorkspaceOperationKind.DisposeSyncV2Session => caps.ConversationTools,
            >= ChannelWorkspaceOperationKind.GetGroupInfo and <= ChannelWorkspaceOperationKind.DeleteGroupInviteBox => caps.GroupManagement,
            >= ChannelWorkspaceOperationKind.ListAllFriends and <= ChannelWorkspaceOperationKind.DecryptGlobalIds => caps.FriendDirectory,
            >= ChannelWorkspaceOperationKind.RequestVoipCall and <= ChannelWorkspaceOperationKind.SendVoipSignal => caps.VoipCalling,
            _ => false,
        };
#pragma warning restore IDE0072

    private static bool IsReadOnlyWorkspaceOperation(ChannelWorkspaceOperationKind kind)
        => kind is ChannelWorkspaceOperationKind.ParseLink
            or ChannelWorkspaceOperationKind.ListStickerPacks
            or ChannelWorkspaceOperationKind.ListStickerItems
            or ChannelWorkspaceOperationKind.SearchStickers
            or ChannelWorkspaceOperationKind.ListStickerKeywords
            or ChannelWorkspaceOperationKind.ListGiphyCategories
            or ChannelWorkspaceOperationKind.ListGiphyDictionaries
            or ChannelWorkspaceOperationKind.ListGiphyTrending
            or ChannelWorkspaceOperationKind.SearchGiphyGifs
            or ChannelWorkspaceOperationKind.ListTenorStickers
            or ChannelWorkspaceOperationKind.ListPinnedMessages
            or ChannelWorkspaceOperationKind.GetReminder
            or ChannelWorkspaceOperationKind.ListReminders
            or ChannelWorkspaceOperationKind.GetReminderResponses
            or ChannelWorkspaceOperationKind.ListGroupBoard
            or ChannelWorkspaceOperationKind.ListArchivedChats
            or ChannelWorkspaceOperationKind.ListAutoDeleteChats
            or ChannelWorkspaceOperationKind.GetAutoDeleteChat
            or ChannelWorkspaceOperationKind.ListHiddenConversations
            or ChannelWorkspaceOperationKind.GetGroupInfo
            or ChannelWorkspaceOperationKind.GetGroupInfos
            or ChannelWorkspaceOperationKind.ListGroupMembers
            or ChannelWorkspaceOperationKind.ListPendingGroupMembers
            or ChannelWorkspaceOperationKind.ListGroupBlockedMembers
            or ChannelWorkspaceOperationKind.GetGroupLinkDetail
            or ChannelWorkspaceOperationKind.GetGroupLinkInfo
            or ChannelWorkspaceOperationKind.ListGroupInviteBox
            or ChannelWorkspaceOperationKind.GetGroupInviteBoxInfo
            or ChannelWorkspaceOperationKind.ListAllFriends
            or ChannelWorkspaceOperationKind.ListCloseFriends
            or ChannelWorkspaceOperationKind.ListSentFriendRequests
            or ChannelWorkspaceOperationKind.ListFriendRecommendations
            or ChannelWorkspaceOperationKind.GetFriendRequestStatus
            or ChannelWorkspaceOperationKind.GetFriendProfilesV2
            or ChannelWorkspaceOperationKind.GetMiniProfiles
            or ChannelWorkspaceOperationKind.GetRelatedFriendGroups
            or ChannelWorkspaceOperationKind.FindUserByUsername
            or ChannelWorkspaceOperationKind.GetUserQr
            or ChannelWorkspaceOperationKind.GetUserQrUrls
            or ChannelWorkspaceOperationKind.GetUserLastOnline
            or ChannelWorkspaceOperationKind.ListFriendOnlines
            or ChannelWorkspaceOperationKind.ListFriendAliases;
}
