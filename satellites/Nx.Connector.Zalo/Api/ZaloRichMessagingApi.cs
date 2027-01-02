// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Zalo.Net;
using Zalo.Net.Contracts;

namespace Nx.Connector.Zalo.Api;

/// <summary>Rich messaging, media, sticker, and GIF operations behind a fakeable seam.</summary>
internal interface IZaloRichMessagingApi
{
    Task SendTypingAsync(ZaloSession session, string threadId, ZaloThreadType threadType, CancellationToken ct);

    Task<ZaloSendResult> SendOriginalPhotoAsync(ZaloSession session, string threadId, ZaloThreadType threadType, byte[] imageBytes, string fileName, string? caption, ZaloMediaAlbumLayout? albumLayout, CancellationToken ct);

    Task<ZaloSendResult> SendVideoAsync(ZaloSession session, string threadId, ZaloThreadType threadType, ZaloSendVideoOptions options, CancellationToken ct);

    Task<ZaloLinkMetadata> ParseLinkAsync(ZaloSession session, string url, CancellationToken ct);

    Task<ZaloSendResult> SendLinkAsync(ZaloSession session, string threadId, ZaloThreadType threadType, string url, string message, ZaloLinkMetadata metadata, CancellationToken ct);

    Task SendContactCardAsync(ZaloSession session, string threadId, ZaloThreadType threadType, ZaloContactCard contactCard, CancellationToken ct);

    Task SendBankCardAsync(ZaloSession session, string threadId, ZaloThreadType threadType, ZaloBankCard bankCard, CancellationToken ct);

    Task<ZaloSendResult> ForwardMessageAsync(ZaloSession session, string targetThreadId, ZaloThreadType targetThreadType, string text, int? stickerId, int? stickerCateId, int stickerType, CancellationToken ct);

    Task<ZaloSendResult> SendStickerAsync(ZaloSession session, string threadId, int stickerId, int cateId, int stickerType, ZaloThreadType threadType, CancellationToken ct);

    Task<IReadOnlyList<ZaloStickerPack>> GetStickerStorePacksAsync(ZaloSession session, CancellationToken ct);

    Task<IReadOnlyList<ZaloStickerItem>> GetStickerPackItemsAsync(ZaloSession session, int cateId, string packName, CancellationToken ct);

    Task<IReadOnlyList<ZaloStickerItem>> SearchStickersAsync(ZaloSession session, string keyword, CancellationToken ct);

    Task<IReadOnlyList<string>> GetStickerSuggestKeywordsAsync(ZaloSession session, CancellationToken ct);

    Task<IReadOnlyList<ZaloGiphyCategory>> GetGiphyCategoriesAsync(ZaloSession session, int offset, int limit, CancellationToken ct);

    Task<IReadOnlyList<ZaloGiphyDictionaryEntry>> GetGiphyDictionariesAsync(ZaloSession session, int offset, int limit, CancellationToken ct);

    Task<IReadOnlyList<ZaloGiphyGif>> GetGiphyTrendingAsync(ZaloSession session, int offset, int limit, CancellationToken ct);

    Task<IReadOnlyList<ZaloGiphyGif>> SearchGiphyGifsAsync(ZaloSession session, string keyword, int offset, int limit, CancellationToken ct);

    Task<IReadOnlyList<ZaloTenorSticker>> GetTenorStickerMappingAsync(ZaloSession session, CancellationToken ct);
}

internal sealed class ZaloRichMessagingApi : IZaloRichMessagingApi
{
    public async Task SendTypingAsync(ZaloSession session, string threadId, ZaloThreadType threadType, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        await client.SendTypingAsync(session, threadId, threadType, ct).ConfigureAwait(false);
    }

    public async Task<ZaloSendResult> SendOriginalPhotoAsync(ZaloSession session, string threadId, ZaloThreadType threadType, byte[] imageBytes, string fileName, string? caption, ZaloMediaAlbumLayout? albumLayout, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.SendOriginalPhotoAsync(session, threadId, threadType, imageBytes, fileName, caption, albumLayout, ct).ConfigureAwait(false);
    }

    public async Task<ZaloSendResult> SendVideoAsync(ZaloSession session, string threadId, ZaloThreadType threadType, ZaloSendVideoOptions options, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.SendVideoAsync(session, threadId, threadType, options, ct).ConfigureAwait(false);
    }

    public async Task<ZaloLinkMetadata> ParseLinkAsync(ZaloSession session, string url, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.ParseLinkAsync(session, url, ct).ConfigureAwait(false);
    }

    public async Task<ZaloSendResult> SendLinkAsync(ZaloSession session, string threadId, ZaloThreadType threadType, string url, string message, ZaloLinkMetadata metadata, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.SendLinkAsync(session, threadId, threadType, url, message, metadata, ct).ConfigureAwait(false);
    }

    public async Task SendContactCardAsync(ZaloSession session, string threadId, ZaloThreadType threadType, ZaloContactCard contactCard, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        await client.SendContactCardAsync(session, threadId, threadType, contactCard, ct).ConfigureAwait(false);
    }

    public async Task SendBankCardAsync(ZaloSession session, string threadId, ZaloThreadType threadType, ZaloBankCard bankCard, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        await client.SendBankCardAsync(session, threadId, threadType, bankCard, ct).ConfigureAwait(false);
    }

    public async Task<ZaloSendResult> ForwardMessageAsync(ZaloSession session, string targetThreadId, ZaloThreadType targetThreadType, string text, int? stickerId, int? stickerCateId, int stickerType, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.ForwardMessageAsync(session, targetThreadId, targetThreadType, text, stickerId, stickerCateId, stickerType, ct).ConfigureAwait(false);
    }

    public Task<ZaloSendResult> SendStickerAsync(ZaloSession session, string threadId, int stickerId, int cateId, int stickerType, ZaloThreadType threadType, CancellationToken ct)
        => ZaloWebClient.SendStickerAsync(session, threadId, stickerId, cateId, stickerType, threadType, ct);

    public async Task<IReadOnlyList<ZaloStickerPack>> GetStickerStorePacksAsync(ZaloSession session, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.GetStickerStorePacksAsync(session, ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ZaloStickerItem>> GetStickerPackItemsAsync(ZaloSession session, int cateId, string packName, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.GetStickerPackItemsAsync(session, cateId, packName, ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ZaloStickerItem>> SearchStickersAsync(ZaloSession session, string keyword, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.SearchStickersAsync(session, keyword, ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<string>> GetStickerSuggestKeywordsAsync(ZaloSession session, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.GetStickerSuggestKeywordsAsync(session, ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ZaloGiphyCategory>> GetGiphyCategoriesAsync(ZaloSession session, int offset, int limit, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.GetGiphyCategoriesAsync(session, offset, limit, ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ZaloGiphyDictionaryEntry>> GetGiphyDictionariesAsync(ZaloSession session, int offset, int limit, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.GetGiphyDictionariesAsync(session, offset, limit, ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ZaloGiphyGif>> GetGiphyTrendingAsync(ZaloSession session, int offset, int limit, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.GetGiphyTrendingAsync(session, offset, limit, ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ZaloGiphyGif>> SearchGiphyGifsAsync(ZaloSession session, string keyword, int offset, int limit, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.SearchGiphyGifsAsync(session, keyword, offset, limit, ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ZaloTenorSticker>> GetTenorStickerMappingAsync(ZaloSession session, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.GetTenorStickerMappingAsync(session, ct).ConfigureAwait(false);
    }
}
