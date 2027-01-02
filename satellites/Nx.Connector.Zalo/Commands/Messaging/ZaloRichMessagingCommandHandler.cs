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
using Nx.Domain.Omnichannel.Accounts;
using Zalo.Net.Builders;
using Zalo.Net.Contracts;

namespace Nx.Connector.Zalo.Commands.Messaging;

/// <summary>Executes typing indicators and rich messaging / sticker / GIF workspace operations.</summary>
internal sealed class ZaloRichMessagingCommandHandler
{
    private readonly IZaloRichMessagingApi _api;
    private readonly ZaloOperationCommandSupport _support;

    public ZaloRichMessagingCommandHandler(IZaloRichMessagingApi api, ZaloOperationCommandSupport support)
    {
        ArgumentNullException.ThrowIfNull(api);
        ArgumentNullException.ThrowIfNull(support);
        _api = api;
        _support = support;
    }

    public async Task SendTypingAsync(ConnectorCommandRecord command, CancellationToken ct)
    {
        ChannelWorkspaceCommandRequest? req = ZaloCommandPayload.TryRead(command.PayloadJson, ConnectorCommandJsonContext.Default.ChannelWorkspaceCommandRequest);
        if (req is null || string.IsNullOrEmpty(req.ProviderThreadId))
        {
            await _support.WriteFailureAsync(command, ConnectorCommandReasons.InvalidRequest).ConfigureAwait(false);
            return;
        }

        (ZaloSession? session, string? error) = await _support.ResolveActiveSessionAsync(command, ct).ConfigureAwait(false);
        if (session is null)
        {
            await _support.WriteFailureAsync(command, error!).ConfigureAwait(false);
            return;
        }

        _ = await _support.ExecuteAsync(
            command,
            async token =>
            {
                await _api.SendTypingAsync(session, req.ProviderThreadId, ZaloOperationCommandSupport.ThreadTypeOf(req.IsGroup), token).ConfigureAwait(false);
                return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed);
            },
            ct).ConfigureAwait(false);
    }

    public Task<ChannelOperationCommandResult> ExecuteAsync(
        ConnectorCommandRecord command,
        ZaloSession session,
        ChannelWorkspaceOperationKind kind,
        ChannelWorkspaceCommandRequest req,
        CancellationToken ct)
#pragma warning disable IDE0072 // Only rich-messaging operation kinds are handled here.
        => kind switch
        {
            ChannelWorkspaceOperationKind.SendOriginalPhoto => this.SendOriginalPhotoAsync(command, session, req, ct),
            ChannelWorkspaceOperationKind.SendVideo => this.SendVideoAsync(session, req, ct),
            ChannelWorkspaceOperationKind.ParseLink => this.ParseLinkAsync(session, req, ct),
            ChannelWorkspaceOperationKind.SendLink => this.SendLinkAsync(session, req, ct),
            ChannelWorkspaceOperationKind.SendContactCard => this.SendContactCardAsync(session, req, ct),
            ChannelWorkspaceOperationKind.SendBankCard => this.SendBankCardAsync(session, req, ct),
            ChannelWorkspaceOperationKind.ForwardMessage => this.ForwardMessageAsync(session, req, ct),
            ChannelWorkspaceOperationKind.SendSticker => this.SendStickerAsync(session, req, ct),
            ChannelWorkspaceOperationKind.ListStickerPacks => this.ListStickerPacksAsync(session, ct),
            ChannelWorkspaceOperationKind.ListStickerItems => this.ListStickerItemsAsync(session, req, ct),
            ChannelWorkspaceOperationKind.SearchStickers => this.SearchStickersAsync(session, req, ct),
            ChannelWorkspaceOperationKind.ListStickerKeywords => this.ListStickerKeywordsAsync(session, ct),
            ChannelWorkspaceOperationKind.ListGiphyCategories => this.ListGiphyCategoriesAsync(session, req, ct),
            ChannelWorkspaceOperationKind.ListGiphyDictionaries => this.ListGiphyDictionariesAsync(session, req, ct),
            ChannelWorkspaceOperationKind.ListGiphyTrending => this.ListGiphyTrendingAsync(session, req, ct),
            ChannelWorkspaceOperationKind.SearchGiphyGifs => this.SearchGiphyGifsAsync(session, req, ct),
            ChannelWorkspaceOperationKind.ListTenorStickers => this.ListTenorStickersAsync(session, ct),
            _ => Task.FromResult(new ChannelOperationCommandResult(ConnectorCommandStatuses.Failed, Reason: ConnectorCommandReasons.UnsupportedCommand)),
        };
#pragma warning restore IDE0072

    private async Task<ChannelOperationCommandResult> SendOriginalPhotoAsync(ConnectorCommandRecord command, ZaloSession session, ChannelWorkspaceCommandRequest req, CancellationToken ct)
    {
        (byte[]? bytes, string fileName, string? error) = await _support.LoadAttachmentBytesAsync(command.OrganizationId, req.AttachmentObjectId, ct).ConfigureAwait(false);
        if (bytes is null)
        {
            return new ChannelOperationCommandResult(ConnectorCommandStatuses.Failed, Reason: error);
        }

        ZaloMediaAlbumLayout? layout = string.IsNullOrEmpty(req.TargetId)
            ? null
            : new ZaloMediaAlbumLayout(req.TargetId, (int)req.NumberValue, req.SecondNumberValue > 0 ? (int)req.SecondNumberValue : 1);
        ZaloSendResult sent = await _api.SendOriginalPhotoAsync(
            session,
            req.ProviderThreadId,
            ZaloOperationCommandSupport.ThreadTypeOf(req.IsGroup),
            bytes,
            fileName,
            string.IsNullOrEmpty(req.TextValue) ? null : req.TextValue,
            layout,
            ct).ConfigureAwait(false);
        return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed, TextResult: sent.MsgId ?? string.Empty);
    }

    private async Task<ChannelOperationCommandResult> SendVideoAsync(ZaloSession session, ChannelWorkspaceCommandRequest req, CancellationToken ct)
    {
        ZaloSendVideoOptions options = new(req.TargetId, req.SecondaryValue, req.TextValue, req.NumberValue, 0, 0, 0, req.SecondNumberValue);
        ZaloSendResult sent = await _api.SendVideoAsync(session, req.ProviderThreadId, ZaloOperationCommandSupport.ThreadTypeOf(req.IsGroup), options, ct).ConfigureAwait(false);
        return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed, TextResult: sent.MsgId ?? string.Empty);
    }

    private async Task<ChannelOperationCommandResult> ParseLinkAsync(ZaloSession session, ChannelWorkspaceCommandRequest req, CancellationToken ct)
    {
        ZaloLinkMetadata meta = await _api.ParseLinkAsync(session, req.TargetId, ct).ConfigureAwait(false);
        return new ChannelOperationCommandResult(
            ConnectorCommandStatuses.Completed,
            TextResult: meta.Title ?? string.Empty,
            Items: [new ChannelOperationItemPayload(meta.Url ?? req.TargetId, Title: meta.Title ?? string.Empty, Subtitle: meta.Description ?? string.Empty, Detail: meta.ThumbnailUrl ?? string.Empty)]);
    }

    private async Task<ChannelOperationCommandResult> SendLinkAsync(ZaloSession session, ChannelWorkspaceCommandRequest req, CancellationToken ct)
    {
        ZaloLinkMetadata meta = await _api.ParseLinkAsync(session, req.TargetId, ct).ConfigureAwait(false);
        ZaloSendResult sent = await _api.SendLinkAsync(session, req.ProviderThreadId, ZaloOperationCommandSupport.ThreadTypeOf(req.IsGroup), req.TargetId, req.TextValue, meta, ct).ConfigureAwait(false);
        return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed, TextResult: sent.MsgId ?? string.Empty);
    }

    private async Task<ChannelOperationCommandResult> SendContactCardAsync(ZaloSession session, ChannelWorkspaceCommandRequest req, CancellationToken ct)
    {
        ZaloOutboundMessage built = ZaloMessageBuilder.Create().WithContactCard(req.TargetId, req.SecondaryValue, req.TextValue).Build();
        await _api.SendContactCardAsync(session, req.ProviderThreadId, ZaloOperationCommandSupport.ThreadTypeOf(req.IsGroup), built.ContactCard!, ct).ConfigureAwait(false);
        return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed);
    }

    private async Task<ChannelOperationCommandResult> SendBankCardAsync(ZaloSession session, ChannelWorkspaceCommandRequest req, CancellationToken ct)
    {
        ZaloOutboundMessage built = ZaloMessageBuilder.Create().WithBankCard(req.TargetId, req.SecondaryValue, req.TextValue).Build();
        await _api.SendBankCardAsync(session, req.ProviderThreadId, ZaloOperationCommandSupport.ThreadTypeOf(req.IsGroup), built.BankCard!, ct).ConfigureAwait(false);
        return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed);
    }

    private async Task<ChannelOperationCommandResult> ForwardMessageAsync(ZaloSession session, ChannelWorkspaceCommandRequest req, CancellationToken ct)
    {
        string targetThread = string.IsNullOrEmpty(req.TargetId) ? req.ProviderThreadId : req.TargetId;
        int? stickerId = req.NumberValue > 0 ? (int)req.NumberValue : null;
        int? cateId = req.SecondNumberValue > 0 ? (int)req.SecondNumberValue : null;
        ZaloSendResult sent = await _api.ForwardMessageAsync(session, targetThread, ZaloOperationCommandSupport.ThreadTypeOf(req.FlagValue), req.TextValue, stickerId, cateId, 0, ct).ConfigureAwait(false);
        return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed, TextResult: sent.MsgId ?? string.Empty);
    }

    private async Task<ChannelOperationCommandResult> SendStickerAsync(ZaloSession session, ChannelWorkspaceCommandRequest req, CancellationToken ct)
    {
        int stickerId = (int)req.NumberValue;
        int cateId = (int)req.SecondNumberValue;
        int stickerType = int.TryParse(req.SecondaryValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) ? parsed : 1;
        ZaloSendResult sent = await _api.SendStickerAsync(session, req.ProviderThreadId, stickerId, cateId, stickerType, ZaloOperationCommandSupport.ThreadTypeOf(req.IsGroup), ct).ConfigureAwait(false);
        return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed, TextResult: sent.MsgId ?? string.Empty);
    }

    private async Task<ChannelOperationCommandResult> ListStickerPacksAsync(ZaloSession session, CancellationToken ct)
    {
        IReadOnlyList<ZaloStickerPack> packs = await _api.GetStickerStorePacksAsync(session, ct).ConfigureAwait(false);
        return new ChannelOperationCommandResult(
            ConnectorCommandStatuses.Completed,
            NumberResult: packs.Count,
            Items: [.. packs.Select(static p => new ChannelOperationItemPayload(p.Id.ToString(CultureInfo.InvariantCulture), Title: p.Name ?? string.Empty, Detail: p.IconUrl ?? string.Empty, Count: p.TotalImages))]);
    }

    private async Task<ChannelOperationCommandResult> ListStickerItemsAsync(ZaloSession session, ChannelWorkspaceCommandRequest req, CancellationToken ct)
    {
        IReadOnlyList<ZaloStickerItem> items = await _api.GetStickerPackItemsAsync(session, (int)req.NumberValue, req.TextValue, ct).ConfigureAwait(false);
        return MapStickers(items);
    }

    private async Task<ChannelOperationCommandResult> SearchStickersAsync(ZaloSession session, ChannelWorkspaceCommandRequest req, CancellationToken ct)
    {
        IReadOnlyList<ZaloStickerItem> items = await _api.SearchStickersAsync(session, req.TextValue, ct).ConfigureAwait(false);
        return MapStickers(items);
    }

    private async Task<ChannelOperationCommandResult> ListStickerKeywordsAsync(ZaloSession session, CancellationToken ct)
    {
        IReadOnlyList<string> keywords = await _api.GetStickerSuggestKeywordsAsync(session, ct).ConfigureAwait(false);
        return new ChannelOperationCommandResult(
            ConnectorCommandStatuses.Completed,
            NumberResult: keywords.Count,
            Items: [.. keywords.Select(static k => new ChannelOperationItemPayload(k, Title: k))]);
    }

    private async Task<ChannelOperationCommandResult> ListGiphyCategoriesAsync(ZaloSession session, ChannelWorkspaceCommandRequest req, CancellationToken ct)
    {
        int limit = req.SecondNumberValue > 0 ? (int)req.SecondNumberValue : 20;
        IReadOnlyList<ZaloGiphyCategory> cats = await _api.GetGiphyCategoriesAsync(session, (int)req.NumberValue, limit, ct).ConfigureAwait(false);
        return new ChannelOperationCommandResult(
            ConnectorCommandStatuses.Completed,
            NumberResult: cats.Count,
            Items: [.. cats.Select(static c => new ChannelOperationItemPayload(c.Id.ToString(CultureInfo.InvariantCulture), Title: c.Name ?? string.Empty, Subtitle: c.EnName ?? string.Empty, Detail: c.IconUrl ?? string.Empty, Count: c.Type))]);
    }

    private async Task<ChannelOperationCommandResult> ListGiphyDictionariesAsync(ZaloSession session, ChannelWorkspaceCommandRequest req, CancellationToken ct)
    {
        int limit = req.SecondNumberValue > 0 ? (int)req.SecondNumberValue : 20;
        IReadOnlyList<ZaloGiphyDictionaryEntry> entries = await _api.GetGiphyDictionariesAsync(session, (int)req.NumberValue, limit, ct).ConfigureAwait(false);
        return new ChannelOperationCommandResult(
            ConnectorCommandStatuses.Completed,
            NumberResult: entries.Count,
            Items: [.. entries.Select(static e => new ChannelOperationItemPayload(e.Id ?? string.Empty, Title: e.Id ?? string.Empty, Subtitle: string.Join(", ", e.ViKeywords ?? []), Detail: string.Join(", ", e.EnKeywords ?? [])))]);
    }

    private async Task<ChannelOperationCommandResult> ListGiphyTrendingAsync(ZaloSession session, ChannelWorkspaceCommandRequest req, CancellationToken ct)
    {
        int limit = req.SecondNumberValue > 0 ? (int)req.SecondNumberValue : 20;
        IReadOnlyList<ZaloGiphyGif> gifs = await _api.GetGiphyTrendingAsync(session, (int)req.NumberValue, limit, ct).ConfigureAwait(false);
        return MapGifs(gifs);
    }

    private async Task<ChannelOperationCommandResult> SearchGiphyGifsAsync(ZaloSession session, ChannelWorkspaceCommandRequest req, CancellationToken ct)
    {
        int limit = req.SecondNumberValue > 0 ? (int)req.SecondNumberValue : 20;
        IReadOnlyList<ZaloGiphyGif> gifs = await _api.SearchGiphyGifsAsync(session, req.TextValue, (int)req.NumberValue, limit, ct).ConfigureAwait(false);
        return MapGifs(gifs);
    }

    private async Task<ChannelOperationCommandResult> ListTenorStickersAsync(ZaloSession session, CancellationToken ct)
    {
        IReadOnlyList<ZaloTenorSticker> stickers = await _api.GetTenorStickerMappingAsync(session, ct).ConfigureAwait(false);
        return new ChannelOperationCommandResult(
            ConnectorCommandStatuses.Completed,
            NumberResult: stickers.Count,
            Items: [.. stickers.Select(static s => new ChannelOperationItemPayload(s.StickerId.ToString(CultureInfo.InvariantCulture), SecondaryId: s.CateId.ToString(CultureInfo.InvariantCulture), Title: s.Id ?? string.Empty, Count: s.StickerId))]);
    }

    private static ChannelOperationCommandResult MapStickers(IReadOnlyList<ZaloStickerItem> items)
        => new(
            ConnectorCommandStatuses.Completed,
            NumberResult: items.Count,
            Items: [.. items.Select(static s => new ChannelOperationItemPayload(
                s.StickerId.ToString(CultureInfo.InvariantCulture),
                SecondaryId: s.CateId.ToString(CultureInfo.InvariantCulture),
                Title: string.IsNullOrEmpty(s.Label) ? s.StickerId.ToString(CultureInfo.InvariantCulture) : s.Label,
                Count: s.StickerType))]);

    private static ChannelOperationCommandResult MapGifs(IReadOnlyList<ZaloGiphyGif> gifs)
        => new(
            ConnectorCommandStatuses.Completed,
            NumberResult: gifs.Count,
            Items: [.. gifs.Select(static g => new ChannelOperationItemPayload(
                g.Id ?? string.Empty,
                Title: g.Id ?? string.Empty,
                Detail: g.Preview?.Url ?? g.Normal?.Url ?? g.Original?.Url ?? string.Empty))]);
}
