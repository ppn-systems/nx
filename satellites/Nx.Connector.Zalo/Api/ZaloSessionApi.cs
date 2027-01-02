// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Omnichannel.Messaging;
using Zalo.Net;
using Zalo.Net.Auth;
using Zalo.Net.Contracts;
using Zalo.Net.Endpoints;

namespace Nx.Connector.Zalo.Api;

/// <summary>Static Zalo.Net operations (session login, text send) behind a fakeable seam.</summary>
internal interface IZaloSessionApi
{
    Task<ZaloSession> LoginWithSessionAsync(ZaloSessionMaterial material, IWebProxy? proxy, CancellationToken ct);

    Task<ZaloSendResult> SendTextAsync(ZaloSession session, string threadId, ZaloThreadType threadType, string text, CancellationToken ct);

    /// <summary>Sends group text with explicit @mentions; the list is never empty.</summary>
    Task<ZaloSendResult> SendMentionTextAsync(ZaloSession session, string threadId, ZaloThreadType threadType, string text, IReadOnlyList<ZaloMention> mentions, CancellationToken ct);

    Task<ZaloSendResult> SendImageAsync(ZaloSession session, string threadId, ZaloThreadType threadType, byte[] bytes, string fileName, string? caption, CancellationToken ct);

    /// <summary>Sends a voice message.</summary>
    Task<ZaloSendResult> SendVoiceAsync(ZaloSession session, string threadId, ZaloThreadType threadType, byte[] bytes, string fileName, long durationSeconds, string mimeType, CancellationToken ct);

    /// <summary>Sends an original uncompressed photo.</summary>
    Task<ZaloSendResult> SendOriginalPhotoAsync(ZaloSession session, string threadId, ZaloThreadType threadType, byte[] bytes, string fileName, string? caption, ZaloMediaAlbumLayout? albumLayout, CancellationToken ct);

    /// <summary>Logs out the current session on the provider.</summary>
    Task<bool> LogoutAsync(ZaloSession session, CancellationToken ct);

    Task<ZaloUserProfile> GetUserProfileAsync(ZaloSession session, string userId, CancellationToken ct);

    /// <summary>Sends text quoting another message; both provider ids of the quoted message are required.</summary>
    Task<ZaloSendResult> SendQuoteAsync(ZaloSession session, string threadId, ZaloThreadType threadType, string text, QuoteDispatch quote, CancellationToken ct);

    /// <summary>Reacts to a message.</summary>
    Task AddReactionAsync(ZaloSession session, string threadId, ZaloThreadType threadType, string msgId, string cliMsgId, ZaloReactionType reaction, CancellationToken ct);

    /// <summary>Marks the thread seen up to a message.</summary>
    Task SendSeenAsync(ZaloSession session, string threadId, ZaloThreadType threadType, string lastMsgId, CancellationToken ct);

    /// <summary>Recalls (undoes) a message sent by the account, for both sides.</summary>
    Task UndoMessageAsync(ZaloSession session, string threadId, ZaloThreadType threadType, string msgId, string cliMsgId, CancellationToken ct);

    /// <summary>Lists the groups the account already belongs to (read-only).</summary>
    Task<IReadOnlyList<ZaloGroupInfo>> GetAllGroupsAsync(ZaloSession session, CancellationToken ct);

    /// <summary>Looks up exactly one user by phone digits; an empty <c>Uid</c> means no visible user.</summary>
    Task<ZaloUserProfile> FindUserByPhoneAsync(ZaloSession session, string phoneDigits, CancellationToken ct);

    /// <summary>Sends one friend request; a <see langword="null"/> greeting sends the package default.</summary>
    Task SendFriendRequestAsync(ZaloSession session, string providerUserId, string? greeting, CancellationToken ct);

    /// <summary>Accepts one friend request this account received; sent at most once.</summary>
    Task AcceptFriendRequestAsync(ZaloSession session, string providerUserId, CancellationToken ct);

    /// <summary>Declines one friend request this account received; sent at most once.</summary>
    Task RejectFriendRequestAsync(ZaloSession session, string providerUserId, CancellationToken ct);

    /// <summary>Withdraws one friend request this account sent; never retried.</summary>
    Task UndoFriendRequestAsync(ZaloSession session, string providerUserId, CancellationToken ct);

    /// <summary>Reads one page of group history strictly older than the pivot message (Zalo.Net <c>isOld</c> paging); never loops.</summary>
    Task<IReadOnlyList<ZaloHistoryMessage>> GetOlderGroupMessagesAsync(ZaloSession session, string groupId, string beforeMsgId, int count, CancellationToken ct);

    /// <summary>Reads one poll with its options (read-only). Zalo.Net answers an empty poll, not an error, when Zalo sends no data.</summary>
    Task<ZaloPollDetail> GetPollDetailAsync(ZaloSession session, long pollId, CancellationToken ct);

    /// <summary>Sets the account's choice in one poll; an empty list takes it back.</summary>
    Task<ZaloPollDetail> VotePollAsync(ZaloSession session, long pollId, long[] optionIds, CancellationToken ct);

    /// <summary>Ends one poll of the account.</summary>
    Task LockPollAsync(ZaloSession session, long pollId, CancellationToken ct);

    /// <summary>Creates one poll in a group.</summary>
    Task<ZaloPollDetail> CreatePollAsync(ZaloSession session, string groupId, ZaloPollCreateOptions options, CancellationToken ct);
}

internal sealed class ZaloSessionApi : IZaloSessionApi
{
    public Task<ZaloSession> LoginWithSessionAsync(ZaloSessionMaterial material, IWebProxy? proxy, CancellationToken ct)
        => ZaloWebClient.LoginWithSessionAsync(material, ct, proxy);

    public Task<ZaloSendResult> SendTextAsync(ZaloSession session, string threadId, ZaloThreadType threadType, string text, CancellationToken ct)
        => ZaloWebClient.SendTextAsync(session, threadId, threadType, text, ct);

    // The facade has no mention overload: the same session object feeds Zalo.Net's own HTTP client so cookies are shared with plain sends.
    public async Task<ZaloSendResult> SendMentionTextAsync(ZaloSession session, string threadId, ZaloThreadType threadType, string text, IReadOnlyList<ZaloMention> mentions, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(mentions);
        using ZaloHttpClient http = new(session.Material.UserAgent, CookieStore.ForMaterial(session.Material), session.Proxy);
        (string msgId, string cliMsgId) = await MessageApis.SendTextAsync(http, session, threadId, threadType, text, ct, mentions).ConfigureAwait(false);
        return new ZaloSendResult(msgId, cliMsgId);
    }

    public Task<ZaloSendResult> SendImageAsync(ZaloSession session, string threadId, ZaloThreadType threadType, byte[] bytes, string fileName, string? caption, CancellationToken ct)
        => ZaloWebClient.SendAttachmentAsync(session, threadId, threadType, bytes, fileName, caption, ct);

    public async Task<ZaloSendResult> SendVoiceAsync(ZaloSession session, string threadId, ZaloThreadType threadType, byte[] bytes, string fileName, long durationSeconds, string mimeType, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.SendVoiceAsync(session, threadId, threadType, bytes, fileName, durationSeconds, mimeType, ct).ConfigureAwait(false);
    }

    public async Task<ZaloSendResult> SendOriginalPhotoAsync(ZaloSession session, string threadId, ZaloThreadType threadType, byte[] bytes, string fileName, string? caption, ZaloMediaAlbumLayout? albumLayout, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.SendOriginalPhotoAsync(session, threadId, threadType, bytes, fileName, caption, albumLayout, ct).ConfigureAwait(false);
    }

    public async Task<bool> LogoutAsync(ZaloSession session, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.LogoutAsync(session, ct).ConfigureAwait(false);
    }

    public Task<ZaloUserProfile> GetUserProfileAsync(ZaloSession session, string userId, CancellationToken ct)
        => ZaloWebClient.GetUserInfoAsync(session, userId, ct);

    // Zalo.Net returns only the message id of a quote send; the cli id is back-filled when the account's own echo arrives.
    public async Task<ZaloSendResult> SendQuoteAsync(ZaloSession session, string threadId, ZaloThreadType threadType, string text, QuoteDispatch quote, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(quote);
        string msgId = await ZaloWebClient.SendQuoteMessageAsync(
            session,
            threadId,
            threadType,
            text,
            quote.QuotedProviderMessageId,
            quote.QuotedProviderCliMessageId,
            quote.QuotedSenderUid,
            quote.QuoteContent,
            quote.QuotedAtUnixMs,
            ct).ConfigureAwait(false);
        return new ZaloSendResult(msgId, string.Empty);
    }

    public Task AddReactionAsync(ZaloSession session, string threadId, ZaloThreadType threadType, string msgId, string cliMsgId, ZaloReactionType reaction, CancellationToken ct)
        => ZaloWebClient.AddReactionAsync(session, threadId, msgId, cliMsgId, threadType, reaction, ct);

    public Task UndoMessageAsync(ZaloSession session, string threadId, ZaloThreadType threadType, string msgId, string cliMsgId, CancellationToken ct)
        => ZaloWebClient.UndoMessageAsync(session, threadId, msgId, cliMsgId, threadType, ct);

    public Task<IReadOnlyList<ZaloGroupInfo>> GetAllGroupsAsync(ZaloSession session, CancellationToken ct)
        => ZaloWebClient.GetAllGroupsAsync(session, ct);

    public Task<ZaloUserProfile> FindUserByPhoneAsync(ZaloSession session, string phoneDigits, CancellationToken ct)
        => ZaloWebClient.FindUserByPhoneAsync(session, phoneDigits, ct);

    public Task SendFriendRequestAsync(ZaloSession session, string providerUserId, string? greeting, CancellationToken ct)
        => ZaloWebClient.SendFriendRequestAsync(session, providerUserId, greeting, ct);

    public Task AcceptFriendRequestAsync(ZaloSession session, string providerUserId, CancellationToken ct)
        => ZaloWebClient.AcceptFriendRequestAsync(session, providerUserId, ct);

    public async Task RejectFriendRequestAsync(ZaloSession session, string providerUserId, CancellationToken ct)
    {
        using ZaloWebClient client = new(null);
        await client.RejectFriendRequestAsync(session, providerUserId, ct).ConfigureAwait(false);
    }

    // Undo is an instance call that builds its own HTTP client from the session.
    public async Task UndoFriendRequestAsync(ZaloSession session, string providerUserId, CancellationToken ct)
    {
        using ZaloWebClient client = new(null);
        await client.UndoFriendRequestAsync(session, providerUserId, ct).ConfigureAwait(false);
    }

    // The cloud paging call is an instance call that builds its own HTTP client from the session; this is the only place it is named.
    public async Task<IReadOnlyList<ZaloHistoryMessage>> GetOlderGroupMessagesAsync(ZaloSession session, string groupId, string beforeMsgId, int count, CancellationToken ct)
    {
        using ZaloWebClient client = new(null);
        return await client.GetCloudMessagesAsync(session, groupId, beforeMsgId, isOld: true, count: count, ct).ConfigureAwait(false);
    }

    // The poll calls are instance calls too.
    public async Task<ZaloPollDetail> GetPollDetailAsync(ZaloSession session, long pollId, CancellationToken ct)
    {
        using ZaloWebClient client = new(null);
        return await client.GetPollDetailAsync(session, pollId, ct).ConfigureAwait(false);
    }

    public async Task<ZaloPollDetail> VotePollAsync(ZaloSession session, long pollId, long[] optionIds, CancellationToken ct)
    {
        using ZaloWebClient client = new(null);
        return await client.VotePollAsync(session, pollId, optionIds, ct).ConfigureAwait(false);
    }

    public async Task LockPollAsync(ZaloSession session, long pollId, CancellationToken ct)
    {
        using ZaloWebClient client = new(null);
        await client.LockPollAsync(session, pollId, ct).ConfigureAwait(false);
    }

    public async Task<ZaloPollDetail> CreatePollAsync(ZaloSession session, string groupId, ZaloPollCreateOptions options, CancellationToken ct)
    {
        using ZaloWebClient client = new(null);
        return await client.CreatePollAsync(session, groupId, options, ct).ConfigureAwait(false);
    }

    // Seen is an instance call; the session carries the cookies, so a short-lived direct client suffices.
    public async Task SendSeenAsync(ZaloSession session, string threadId, ZaloThreadType threadType, string lastMsgId, CancellationToken ct)
    {
        using ZaloWebClient client = new(null);
        await client.SendSeenV2Async(session, threadId, threadType, lastMsgId, ct).ConfigureAwait(false);
    }
}
