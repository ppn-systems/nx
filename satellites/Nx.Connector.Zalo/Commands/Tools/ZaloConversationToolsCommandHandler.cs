// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Omnichannel.Commands;
using Nx.Connector.Zalo.Api;
using Nx.Contracts.Omnichannel.Operations;
using Zalo.Net.Contracts;

namespace Nx.Connector.Zalo.Commands.Tools;

/// <summary>Executes pins, reminders, group board notes, poll extensions, thread state, and Cloud Sync V2 operations.</summary>
internal sealed class ZaloConversationToolsCommandHandler
{
    private readonly IZaloConversationToolsApi _api;

    public ZaloConversationToolsCommandHandler(IZaloConversationToolsApi api)
    {
        ArgumentNullException.ThrowIfNull(api);
        _api = api;
    }

    public async Task<ChannelOperationCommandResult> ExecuteAsync(
        ZaloSession session,
        ChannelWorkspaceOperationKind kind,
        ChannelWorkspaceCommandRequest req,
        CancellationToken ct)
    {
        ZaloThreadType threadType = ZaloOperationCommandSupport.ThreadTypeOf(req.IsGroup);
        switch ((int)kind)
        {
            case (int)ChannelWorkspaceOperationKind.PinMessage:
                {
                    ZaloPinMessageOptions options = new(req.ProviderMessageId, req.ProviderCliMessageId, req.TargetId, req.SecondaryValue, req.TextValue, (int)req.NumberValue);
                    string topicId = await _api.PinMessageAsync(session, req.ProviderThreadId, threadType, options, ct).ConfigureAwait(false);
                    return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed, TextResult: topicId ?? string.Empty);
                }
            case (int)ChannelWorkspaceOperationKind.UnpinMessage:
                await _api.UnpinMessageAsync(session, req.ProviderThreadId, threadType, req.TargetId, ct).ConfigureAwait(false);
                return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed);
            case (int)ChannelWorkspaceOperationKind.ListPinnedMessages:
                {
                    IReadOnlyList<ZaloPinnedMessageTopic> pins = await _api.GetPinnedMessagesAsync(session, req.ProviderThreadId, threadType, ct).ConfigureAwait(false);
                    return new ChannelOperationCommandResult(
                        ConnectorCommandStatuses.Completed,
                        NumberResult: pins.Count,
                        Items: [.. pins.Select(static p => new ChannelOperationItemPayload(p.TopicId ?? string.Empty, Title: p.PreviewText ?? string.Empty, Subtitle: p.SenderName ?? string.Empty, Count: p.BoardVersion))]);
                }
            case (int)ChannelWorkspaceOperationKind.PinGroupMessage:
                await _api.PinGroupMessageAsync(session, req.ProviderThreadId, req.ProviderMessageId, ct).ConfigureAwait(false);
                return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed);
            case (int)ChannelWorkspaceOperationKind.CreateReminder:
                {
                    ZaloReminderOptions options = new(req.TextValue, req.SecondaryValue, req.NumberValue, (ZaloReminderRepeatMode)req.SecondNumberValue, req.FlagValue);
                    ZaloReminderItem item = await _api.CreateReminderAsync(session, req.ProviderThreadId, req.IsGroup, options, ct).ConfigureAwait(false);
                    return MapReminderResult(item);
                }
            case (int)ChannelWorkspaceOperationKind.EditReminder:
                {
                    ZaloReminderOptions options = new(req.TextValue, req.SecondaryValue, req.NumberValue, (ZaloReminderRepeatMode)req.SecondNumberValue, req.FlagValue);
                    ZaloReminderItem item = await _api.EditReminderAsync(session, req.ProviderThreadId, req.IsGroup, req.TargetId, options, ct).ConfigureAwait(false);
                    return MapReminderResult(item);
                }
            case (int)ChannelWorkspaceOperationKind.RemoveReminder:
                await _api.RemoveReminderAsync(session, req.ProviderThreadId, req.IsGroup, req.TargetId, ct).ConfigureAwait(false);
                return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed);
            case (int)ChannelWorkspaceOperationKind.GetReminder:
                {
                    ZaloReminderItem item = await _api.GetReminderAsync(session, req.TargetId, ct).ConfigureAwait(false);
                    return MapReminderResult(item);
                }
            case (int)ChannelWorkspaceOperationKind.ListReminders:
                {
                    int page = req.NumberValue > 0 ? (int)req.NumberValue : 1;
                    int count = req.SecondNumberValue > 0 ? (int)req.SecondNumberValue : 20;
                    IReadOnlyList<ZaloReminderItem> items = await _api.GetListReminderAsync(session, req.ProviderThreadId, req.IsGroup, page, count, ct).ConfigureAwait(false);
                    return new ChannelOperationCommandResult(
                        ConnectorCommandStatuses.Completed,
                        NumberResult: items.Count,
                        Items: [.. items.Select(static r => new ChannelOperationItemPayload(r.ReminderId ?? string.Empty, SecondaryId: r.ThreadId ?? string.Empty, Title: r.Title ?? string.Empty, Badge: r.Emoji ?? string.Empty, TimestampUnixMs: r.StartTimeMs, Enabled: r.IsGroup))]);
                }
            case (int)ChannelWorkspaceOperationKind.GetReminderResponses:
                {
                    ZaloReminderResponses responses = await _api.GetReminderResponsesAsync(session, req.TargetId, ct).ConfigureAwait(false);
                    int total = (responses.AcceptedUids?.Count ?? 0) + (responses.RejectedUids?.Count ?? 0);
                    return new ChannelOperationCommandResult(
                        ConnectorCommandStatuses.Completed,
                        NumberResult: total,
                        Items:
                        [
                            .. (responses.AcceptedUids ?? []).Select(static u => new ChannelOperationItemPayload(u, Title: u, Enabled: true)),
                        .. (responses.RejectedUids ?? []).Select(static u => new ChannelOperationItemPayload(u, Title: u, Enabled: false)),
                        ]);
                }
            case (int)ChannelWorkspaceOperationKind.CreateGroupNote:
                {
                    ZaloBoardItem note = await _api.CreateGroupNoteAsync(session, req.ProviderThreadId, req.TextValue, req.FlagValue, ct).ConfigureAwait(false);
                    return MapBoardResult([note]);
                }
            case (int)ChannelWorkspaceOperationKind.EditGroupNote:
                {
                    ZaloBoardItem note = await _api.EditGroupNoteAsync(session, req.ProviderThreadId, req.TargetId, req.TextValue, req.FlagValue, ct).ConfigureAwait(false);
                    return MapBoardResult([note]);
                }
            case (int)ChannelWorkspaceOperationKind.ListGroupBoard:
                {
                    int page = req.NumberValue > 0 ? (int)req.NumberValue : 1;
                    int count = req.SecondNumberValue > 0 ? (int)req.SecondNumberValue : 20;
                    IReadOnlyList<ZaloBoardItem> board = await _api.GetGroupBoardListAsync(session, req.ProviderThreadId, page, count, ct).ConfigureAwait(false);
                    return MapBoardResult(board);
                }
            case (int)ChannelWorkspaceOperationKind.AddPollOptions:
                {
                    IReadOnlyList<ZaloPollOption> added = await _api.AddPollOptionsAsync(session, req.NumberValue, req.Items ?? [], [], ct).ConfigureAwait(false);
                    return new ChannelOperationCommandResult(
                        ConnectorCommandStatuses.Completed,
                        NumberResult: added.Count,
                        Items: [.. added.Select(static o => new ChannelOperationItemPayload(o.OptionId.ToString(CultureInfo.InvariantCulture), Title: o.Content ?? string.Empty, Count: o.Votes, Enabled: o.Voted))]);
                }
            case (int)ChannelWorkspaceOperationKind.SharePoll:
                await _api.SharePollAsync(session, req.NumberValue, ct).ConfigureAwait(false);
                return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed);
            case (int)ChannelWorkspaceOperationKind.ListArchivedChats:
                {
                    ZaloArchivedChatSnapshot snap = await _api.GetArchivedChatsAsync(session, req.NumberValue, ct).ConfigureAwait(false);
                    return new ChannelOperationCommandResult(
                        ConnectorCommandStatuses.Completed,
                        NumberResult: snap.Version,
                        Items: [.. (snap.Items ?? []).Select(static i => new ChannelOperationItemPayload(i.ThreadId ?? string.Empty, Title: i.ThreadId ?? string.Empty, Badge: i.ThreadType.ToString()))]);
                }
            case (int)ChannelWorkspaceOperationKind.SetArchivedChat:
                {
                    ZaloArchivedChatUpdateResult res = await _api.SetArchivedChatAsync(session, req.ProviderThreadId, threadType, req.FlagValue, req.NumberValue, ct).ConfigureAwait(false);
                    return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed, NumberResult: res.Version);
                }
            case (int)ChannelWorkspaceOperationKind.ListAutoDeleteChats:
                return MapAutoDelete(await _api.GetAutoDeleteConversationsAsync(session, ct).ConfigureAwait(false));
            case (int)ChannelWorkspaceOperationKind.GetAutoDeleteChat:
                return MapAutoDelete(await _api.GetAutoDeleteChatAsync(session, ct).ConfigureAwait(false));
            case (int)ChannelWorkspaceOperationKind.UpdateAutoDeleteChat:
                await _api.UpdateAutoDeleteChatAsync(session, req.ProviderThreadId, req.IsGroup, req.NumberValue, ct).ConfigureAwait(false);
                return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed);
            case (int)ChannelWorkspaceOperationKind.ListHiddenConversations:
                {
                    ZaloHiddenConversationsSnapshot hidden = await _api.GetHiddenConversationsAsync(session, ct).ConfigureAwait(false);
                    return new ChannelOperationCommandResult(
                        ConnectorCommandStatuses.Completed,
                        NumberResult: hidden.Threads?.Count ?? 0,
                        Items: [.. (hidden.Threads ?? []).Select(static t => new ChannelOperationItemPayload(t.ThreadId ?? string.Empty, Title: t.ThreadId ?? string.Empty, Enabled: t.IsGroup))]);
                }
            case (int)ChannelWorkspaceOperationKind.SetHiddenConversation:
                await _api.SetHiddenConversationAsync(session, req.ProviderThreadId, threadType, req.FlagValue, ct).ConfigureAwait(false);
                return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed);
            case (int)ChannelWorkspaceOperationKind.UpdateHiddenPin:
                await _api.UpdateHiddenConversPinAsync(session, req.TargetId, ct).ConfigureAwait(false);
                return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed);
            case (int)ChannelWorkspaceOperationKind.ResetHiddenPin:
                await _api.ResetHiddenConversPinAsync(session, ct).ConfigureAwait(false);
                return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed);
            case (int)ChannelWorkspaceOperationKind.DeleteMessageForMe:
                await _api.DeleteMessageForMeAsync(session, req.ProviderThreadId, threadType, req.ProviderMessageId, req.ProviderCliMessageId, req.TargetId, ct).ConfigureAwait(false);
                return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed);
            case (int)ChannelWorkspaceOperationKind.DeleteConversationHistory:
                await _api.DeleteConversationHistoryAsync(session, req.ProviderThreadId, threadType, req.ProviderMessageId, ct).ConfigureAwait(false);
                return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed);
            case (int)ChannelWorkspaceOperationKind.RequestMessageSync:
                {
                    string syncId = await _api.RequestMessageSyncAsync(session, req.TargetId, req.SecondaryValue, req.TextValue, ct).ConfigureAwait(false);
                    return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed, TextResult: syncId ?? string.Empty);
                }
            case (int)ChannelWorkspaceOperationKind.ConfirmMessageSync:
                await _api.ConfirmMessageSyncAsync(session, req.TargetId, req.FlagValue, ct).ConfigureAwait(false);
                return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed);
            case (int)ChannelWorkspaceOperationKind.CancelMessageSync:
                await _api.CancelMessageSyncAsync(session, req.TargetId, req.TextValue, ct).ConfigureAwait(false);
                return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed);
            case (int)ChannelWorkspaceOperationKind.DeleteMessageSyncSnapshot:
                await _api.DeleteMessageSyncSnapshotAsync(session, req.TargetId, ct).ConfigureAwait(false);
                return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed);
            case (int)ChannelWorkspaceOperationKind.SendSyncV2Request:
                {
                    ZaloSyncV2RequestOptions options = new(req.TargetId, req.SecondaryValue, req.TextValue, req.ProviderThreadId, (int)req.NumberValue, 1, string.Empty, string.Empty, [], 10_000);
                    string res = await _api.SendSyncV2RequestAsync(session, options, null, ct).ConfigureAwait(false);
                    return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed, TextResult: res ?? string.Empty);
                }
            case (int)ChannelWorkspaceOperationKind.WakeSyncV2Session:
                await _api.WakeSyncV2SessionAsync(session, req.TargetId, ct).ConfigureAwait(false);
                return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed);
            case (int)ChannelWorkspaceOperationKind.DisposeSyncV2Session:
                await _api.DisposeSyncV2SessionAsync(session, req.TargetId, (int)req.NumberValue, ct).ConfigureAwait(false);
                return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed);
            default:
                return new ChannelOperationCommandResult(ConnectorCommandStatuses.Failed, Reason: ConnectorCommandReasons.UnsupportedCommand);
        }
    }

    private static ChannelOperationCommandResult MapReminderResult(ZaloReminderItem item)
        => new(
            ConnectorCommandStatuses.Completed,
            TextResult: item.ReminderId ?? string.Empty,
            Items: [new ChannelOperationItemPayload(item.ReminderId ?? string.Empty, SecondaryId: item.ThreadId ?? string.Empty, Title: item.Title ?? string.Empty, Badge: item.Emoji ?? string.Empty, TimestampUnixMs: item.StartTimeMs, Enabled: item.IsGroup)]);

    private static ChannelOperationCommandResult MapBoardResult(IReadOnlyList<ZaloBoardItem> items)
        => new(
            ConnectorCommandStatuses.Completed,
            NumberResult: items.Count,
            Items: [.. items.Select(static b => new ChannelOperationItemPayload(b.Id ?? string.Empty, SecondaryId: b.CreatorId ?? string.Empty, Title: b.Title ?? string.Empty, Count: b.BoardType, TimestampUnixMs: b.UpdatedTime))]);

    private static ChannelOperationCommandResult MapAutoDelete(IReadOnlyList<ZaloAutoDeleteConversation> items)
        => new(
            ConnectorCommandStatuses.Completed,
            NumberResult: items.Count,
            Items: [.. items.Select(static c => new ChannelOperationItemPayload(c.ThreadId ?? string.Empty, Title: c.ThreadId ?? string.Empty, Count: c.TtlMs, TimestampUnixMs: c.CreatedAt, Enabled: c.IsGroup))]);
}
