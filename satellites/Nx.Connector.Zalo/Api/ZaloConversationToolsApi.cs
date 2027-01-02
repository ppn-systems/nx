// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Zalo.Net;
using Zalo.Net.Contracts;

namespace Nx.Connector.Zalo.Api;

/// <summary>Conversation pins, reminders, group board notes, poll extensions, archive/hidden/auto-delete, and Cloud Sync V2 behind a fakeable seam.</summary>
internal interface IZaloConversationToolsApi
{
    Task<string> PinMessageAsync(ZaloSession session, string threadId, ZaloThreadType threadType, ZaloPinMessageOptions options, CancellationToken ct);

    Task UnpinMessageAsync(ZaloSession session, string threadId, ZaloThreadType threadType, string topicId, CancellationToken ct);

    Task<IReadOnlyList<ZaloPinnedMessageTopic>> GetPinnedMessagesAsync(ZaloSession session, string threadId, ZaloThreadType threadType, CancellationToken ct);

    Task PinGroupMessageAsync(ZaloSession session, string groupId, string msgId, CancellationToken ct);

    Task<ZaloReminderItem> CreateReminderAsync(ZaloSession session, string threadId, bool isGroup, ZaloReminderOptions options, CancellationToken ct);

    Task<ZaloReminderItem> EditReminderAsync(ZaloSession session, string threadId, bool isGroup, string reminderId, ZaloReminderOptions options, CancellationToken ct);

    Task RemoveReminderAsync(ZaloSession session, string threadId, bool isGroup, string reminderId, CancellationToken ct);

    Task<ZaloReminderItem> GetReminderAsync(ZaloSession session, string reminderId, CancellationToken ct);

    Task<IReadOnlyList<ZaloReminderItem>> GetListReminderAsync(ZaloSession session, string threadId, bool isGroup, int page, int count, CancellationToken ct);

    Task<ZaloReminderResponses> GetReminderResponsesAsync(ZaloSession session, string reminderId, CancellationToken ct);

    Task<ZaloBoardItem> CreateGroupNoteAsync(ZaloSession session, string groupId, string title, bool pinToTop, CancellationToken ct);

    Task<ZaloBoardItem> EditGroupNoteAsync(ZaloSession session, string groupId, string topicId, string title, bool pinToTop, CancellationToken ct);

    Task<IReadOnlyList<ZaloBoardItem>> GetGroupBoardListAsync(ZaloSession session, string groupId, int page, int count, CancellationToken ct);

    Task<IReadOnlyList<ZaloPollOption>> AddPollOptionsAsync(ZaloSession session, long pollId, IReadOnlyList<string> newOptions, long[] votedOptionIds, CancellationToken ct);

    Task SharePollAsync(ZaloSession session, long pollId, CancellationToken ct);

    Task<ZaloArchivedChatSnapshot> GetArchivedChatsAsync(ZaloSession session, long version, CancellationToken ct);

    Task<ZaloArchivedChatUpdateResult> SetArchivedChatAsync(ZaloSession session, string threadId, ZaloThreadType threadType, bool archive, long version, CancellationToken ct);

    Task<IReadOnlyList<ZaloAutoDeleteConversation>> GetAutoDeleteConversationsAsync(ZaloSession session, CancellationToken ct);

    Task<IReadOnlyList<ZaloAutoDeleteConversation>> GetAutoDeleteChatAsync(ZaloSession session, CancellationToken ct);

    Task UpdateAutoDeleteChatAsync(ZaloSession session, string threadId, bool isGroup, long ttlMs, CancellationToken ct);

    Task<ZaloHiddenConversationsSnapshot> GetHiddenConversationsAsync(ZaloSession session, CancellationToken ct);

    Task SetHiddenConversationAsync(ZaloSession session, string threadId, ZaloThreadType threadType, bool hide, CancellationToken ct);

    Task UpdateHiddenConversPinAsync(ZaloSession session, string fourDigitPin, CancellationToken ct);

    Task ResetHiddenConversPinAsync(ZaloSession session, CancellationToken ct);

    Task DeleteMessageForMeAsync(ZaloSession session, string threadId, ZaloThreadType threadType, string msgId, string cliMsgId, string uidFrom, CancellationToken ct);

    Task DeleteConversationHistoryAsync(ZaloSession session, string threadId, ZaloThreadType threadType, string lastMsgId, CancellationToken ct);

    Task<string> RequestMessageSyncAsync(ZaloSession session, string clientId, string publicKey, string deviceName, CancellationToken ct);

    Task ConfirmMessageSyncAsync(ZaloSession session, string syncId, bool accepted, CancellationToken ct);

    Task CancelMessageSyncAsync(ZaloSession session, string syncId, string reason, CancellationToken ct);

    Task DeleteMessageSyncSnapshotAsync(ZaloSession session, string syncId, CancellationToken ct);

    Task<string> SendSyncV2RequestAsync(ZaloSession session, ZaloSyncV2RequestOptions options, TimeSpan? timeout, CancellationToken ct);

    Task WakeSyncV2SessionAsync(ZaloSession session, string syncSessionId, CancellationToken ct);

    Task DisposeSyncV2SessionAsync(ZaloSession session, string syncSessionId, int reason, CancellationToken ct);
}

internal sealed class ZaloConversationToolsApi : IZaloConversationToolsApi
{
    public async Task<string> PinMessageAsync(ZaloSession session, string threadId, ZaloThreadType threadType, ZaloPinMessageOptions options, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.PinMessageAsync(session, threadId, threadType, options, ct).ConfigureAwait(false);
    }

    public async Task UnpinMessageAsync(ZaloSession session, string threadId, ZaloThreadType threadType, string topicId, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        await client.UnpinMessageAsync(session, threadId, threadType, topicId, ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ZaloPinnedMessageTopic>> GetPinnedMessagesAsync(ZaloSession session, string threadId, ZaloThreadType threadType, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.GetPinnedMessagesAsync(session, threadId, threadType, ct).ConfigureAwait(false);
    }

    public async Task PinGroupMessageAsync(ZaloSession session, string groupId, string msgId, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        await client.PinGroupMessageAsync(session, groupId, msgId, ct).ConfigureAwait(false);
    }

    public async Task<ZaloReminderItem> CreateReminderAsync(ZaloSession session, string threadId, bool isGroup, ZaloReminderOptions options, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.CreateReminderAsync(session, threadId, isGroup, options, ct).ConfigureAwait(false);
    }

    public async Task<ZaloReminderItem> EditReminderAsync(ZaloSession session, string threadId, bool isGroup, string reminderId, ZaloReminderOptions options, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.EditReminderAsync(session, threadId, isGroup, reminderId, options, ct).ConfigureAwait(false);
    }

    public async Task RemoveReminderAsync(ZaloSession session, string threadId, bool isGroup, string reminderId, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        await client.RemoveReminderAsync(session, threadId, isGroup, reminderId, ct).ConfigureAwait(false);
    }

    public async Task<ZaloReminderItem> GetReminderAsync(ZaloSession session, string reminderId, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.GetReminderAsync(session, reminderId, ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ZaloReminderItem>> GetListReminderAsync(ZaloSession session, string threadId, bool isGroup, int page, int count, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.GetListReminderAsync(session, threadId, isGroup, page, count, ct).ConfigureAwait(false);
    }

    public async Task<ZaloReminderResponses> GetReminderResponsesAsync(ZaloSession session, string reminderId, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.GetReminderResponsesAsync(session, reminderId, ct).ConfigureAwait(false);
    }

    public async Task<ZaloBoardItem> CreateGroupNoteAsync(ZaloSession session, string groupId, string title, bool pinToTop, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.CreateGroupNoteAsync(session, groupId, title, pinToTop, ct).ConfigureAwait(false);
    }

    public async Task<ZaloBoardItem> EditGroupNoteAsync(ZaloSession session, string groupId, string topicId, string title, bool pinToTop, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.EditGroupNoteAsync(session, groupId, topicId, title, pinToTop, ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ZaloBoardItem>> GetGroupBoardListAsync(ZaloSession session, string groupId, int page, int count, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.GetGroupBoardListAsync(session, groupId, page, count, ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ZaloPollOption>> AddPollOptionsAsync(ZaloSession session, long pollId, IReadOnlyList<string> newOptions, long[] votedOptionIds, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.AddPollOptionsAsync(session, pollId, newOptions, votedOptionIds, ct).ConfigureAwait(false);
    }

    public async Task SharePollAsync(ZaloSession session, long pollId, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        await client.SharePollAsync(session, pollId, ct).ConfigureAwait(false);
    }

    public async Task<ZaloArchivedChatSnapshot> GetArchivedChatsAsync(ZaloSession session, long version, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.GetArchivedChatsAsync(session, version, ct).ConfigureAwait(false);
    }

    public async Task<ZaloArchivedChatUpdateResult> SetArchivedChatAsync(ZaloSession session, string threadId, ZaloThreadType threadType, bool archive, long version, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.SetArchivedChatAsync(session, threadId, threadType, archive, version, ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ZaloAutoDeleteConversation>> GetAutoDeleteConversationsAsync(ZaloSession session, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.GetAutoDeleteConversationsAsync(session, ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ZaloAutoDeleteConversation>> GetAutoDeleteChatAsync(ZaloSession session, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.GetAutoDeleteChatAsync(session, ct).ConfigureAwait(false);
    }

    public async Task UpdateAutoDeleteChatAsync(ZaloSession session, string threadId, bool isGroup, long ttlMs, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        await client.UpdateAutoDeleteChatAsync(session, threadId, isGroup, ttlMs, ct).ConfigureAwait(false);
    }

    public async Task<ZaloHiddenConversationsSnapshot> GetHiddenConversationsAsync(ZaloSession session, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.GetHiddenConversationsAsync(session, ct).ConfigureAwait(false);
    }

    public async Task SetHiddenConversationAsync(ZaloSession session, string threadId, ZaloThreadType threadType, bool hide, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        await client.SetHiddenConversationAsync(session, threadId, threadType, hide, ct).ConfigureAwait(false);
    }

    public async Task UpdateHiddenConversPinAsync(ZaloSession session, string fourDigitPin, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        await client.UpdateHiddenConversPinAsync(session, fourDigitPin, ct).ConfigureAwait(false);
    }

    public async Task ResetHiddenConversPinAsync(ZaloSession session, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        await client.ResetHiddenConversPinAsync(session, ct).ConfigureAwait(false);
    }

    public async Task DeleteMessageForMeAsync(ZaloSession session, string threadId, ZaloThreadType threadType, string msgId, string cliMsgId, string uidFrom, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        await client.DeleteMessageForMeAsync(session, threadId, threadType, msgId, cliMsgId, uidFrom, ct).ConfigureAwait(false);
    }

    public async Task DeleteConversationHistoryAsync(ZaloSession session, string threadId, ZaloThreadType threadType, string lastMsgId, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        await client.DeleteConversationHistoryAsync(session, threadId, threadType, lastMsgId, ct).ConfigureAwait(false);
    }

    public async Task<string> RequestMessageSyncAsync(ZaloSession session, string clientId, string publicKey, string deviceName, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.RequestMessageSyncAsync(session, clientId, publicKey, deviceName, ct).ConfigureAwait(false);
    }

    public async Task ConfirmMessageSyncAsync(ZaloSession session, string syncId, bool accepted, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        await client.ConfirmMessageSyncAsync(session, syncId, accepted, ct).ConfigureAwait(false);
    }

    public async Task CancelMessageSyncAsync(ZaloSession session, string syncId, string reason, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        await client.CancelMessageSyncAsync(session, syncId, reason, ct).ConfigureAwait(false);
    }

    public async Task DeleteMessageSyncSnapshotAsync(ZaloSession session, string syncId, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        await client.DeleteMessageSyncSnapshotAsync(session, syncId, ct).ConfigureAwait(false);
    }

    public async Task<string> SendSyncV2RequestAsync(ZaloSession session, ZaloSyncV2RequestOptions options, TimeSpan? timeout, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.SendSyncV2RequestAsync(options, timeout, ct).ConfigureAwait(false);
    }

    public async Task WakeSyncV2SessionAsync(ZaloSession session, string syncSessionId, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        await client.WakeSyncV2SessionAsync(syncSessionId, ct).ConfigureAwait(false);
    }

    public async Task DisposeSyncV2SessionAsync(ZaloSession session, string syncSessionId, int reason, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        await client.DisposeSyncV2SessionAsync(syncSessionId, reason, ct).ConfigureAwait(false);
    }
}
