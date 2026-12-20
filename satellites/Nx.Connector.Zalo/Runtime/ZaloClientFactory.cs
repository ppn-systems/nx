// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Nx.Connector.Zalo.Internal;
using Nx.Domain.Omnichannel;
using Zalo.Net;
using Zalo.Net.Contracts;
using Zalo.Net.Endpoints;

namespace Nx.Connector.Zalo.Runtime;

/// <summary>Creates Zalo.Net clients; replaced by a fake in tests.</summary>
internal interface IZaloClientFactory
{
    IZaloClient Create(IWebProxy? proxy);
}

/// <summary>Static Zalo.Net operations (session login, text send) behind a fakeable seam.</summary>
internal interface IZaloSessionApi
{
    Task<ZaloSession> LoginWithSessionAsync(ZaloSessionMaterial material, IWebProxy? proxy, CancellationToken ct);

    Task<ZaloSendResult> SendTextAsync(ZaloSession session, string threadId, ZaloThreadType threadType, string text, CancellationToken ct);

    Task<ZaloSendResult> SendImageAsync(ZaloSession session, string threadId, ZaloThreadType threadType, byte[] bytes, string fileName, string? caption, CancellationToken ct);

    Task<ZaloUserProfile> GetUserProfileAsync(ZaloSession session, string userId, CancellationToken ct);

    /// <summary>Sends text quoting another message; both provider ids of the quoted message are required.</summary>
    Task<ZaloSendResult> SendQuoteAsync(ZaloSession session, string threadId, ZaloThreadType threadType, string text, QuoteDispatch quote, CancellationToken ct);

    /// <summary>Reacts to a message.</summary>
    Task AddReactionAsync(ZaloSession session, string threadId, ZaloThreadType threadType, string msgId, string cliMsgId, ZaloReactionType reaction, CancellationToken ct);

    /// <summary>Marks the customer's thread seen up to a message; direct-only until a follow-up carries the thread kind in the command payload.</summary>
    Task SendSeenAsync(ZaloSession session, string threadId, string lastMsgId, CancellationToken ct);

    /// <summary>Recalls (undoes) a message sent by the account, for both sides; direct-only until a follow-up carries the thread kind in the command payload.</summary>
    Task UndoMessageAsync(ZaloSession session, string threadId, string msgId, string cliMsgId, CancellationToken ct);

    /// <summary>Lists the groups the account already belongs to (read-only).</summary>
    Task<IReadOnlyList<ZaloGroupInfo>> GetAllGroupsAsync(ZaloSession session, CancellationToken ct);
}

internal sealed class ZaloClientFactory : IZaloClientFactory
{
    public IZaloClient Create(IWebProxy? proxy) => new ZaloWebClient(proxy);
}

internal sealed class ZaloSessionApi : IZaloSessionApi
{
    public Task<ZaloSession> LoginWithSessionAsync(ZaloSessionMaterial material, IWebProxy? proxy, CancellationToken ct)
        => ZaloWebClient.LoginWithSessionAsync(material, ct, proxy);

    public Task<ZaloSendResult> SendTextAsync(ZaloSession session, string threadId, ZaloThreadType threadType, string text, CancellationToken ct)
        => ZaloWebClient.SendTextAsync(session, threadId, threadType, text, ct);

    public Task<ZaloSendResult> SendImageAsync(ZaloSession session, string threadId, ZaloThreadType threadType, byte[] bytes, string fileName, string? caption, CancellationToken ct)
        => ZaloWebClient.SendAttachmentAsync(session, threadId, threadType, bytes, fileName, caption, ct);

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

    public Task UndoMessageAsync(ZaloSession session, string threadId, string msgId, string cliMsgId, CancellationToken ct)
        => ZaloWebClient.UndoMessageAsync(session, threadId, msgId, cliMsgId, ZaloThreadTypes.Direct, ct);

    public Task<IReadOnlyList<ZaloGroupInfo>> GetAllGroupsAsync(ZaloSession session, CancellationToken ct)
        => ZaloWebClient.GetAllGroupsAsync(session, ct);

    // Seen is an instance call; the session carries the cookies, so a short-lived direct client suffices.
    public async Task SendSeenAsync(ZaloSession session, string threadId, string lastMsgId, CancellationToken ct)
    {
        using ZaloWebClient client = new(null);
        await client.SendSeenV2Async(session, threadId, ZaloThreadTypes.Direct, lastMsgId, ct).ConfigureAwait(false);
    }
}
