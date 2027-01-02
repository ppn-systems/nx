// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Zalo.Net;
using Zalo.Net.Contracts;

namespace Nx.Connector.Zalo.Api;

/// <summary>Account-level Zalo.Net 1.1.5 operations behind a fakeable seam.</summary>
internal interface IZaloAccountControlApi
{
    Task<ZaloAccountInfo> FetchAccountInfoAsync(ZaloSession session, CancellationToken ct);

    Task UpdateProfileAsync(ZaloSession session, ZaloProfileUpdateOptions options, CancellationToken ct);

    Task UpdateProfileBioAsync(ZaloSession session, string bio, CancellationToken ct);

    Task<IReadOnlyList<string>> GetAvatarListAsync(ZaloSession session, int page, int count, CancellationToken ct);

    Task ChangeAccountAvatarAsync(ZaloSession session, byte[] imageBytes, string fileName, int width, int height, CancellationToken ct);

    Task ReuseAvatarAsync(ZaloSession session, string avatarId, CancellationToken ct);

    Task DeleteAvatarAsync(ZaloSession session, IReadOnlyList<string> avatarIds, CancellationToken ct);

    Task<ZaloLinkedDevicesSnapshot> GetListDeviceAsync(ZaloSession session, CancellationToken ct);

    Task<long> KeepAliveAsync(ZaloSession session, CancellationToken ct);

    Task<bool> LogoutAsync(ZaloSession session, CancellationToken ct);

    Task<IReadOnlyDictionary<string, int>> GetSettingsAsync(ZaloSession session, CancellationToken ct);

    Task UpdateSettingsAsync(ZaloSession session, string key, int value, CancellationToken ct);

    Task UpdateActiveStatusAsync(ZaloSession session, bool active, CancellationToken ct);

    Task<IReadOnlyList<ZaloLabelItem>> GetLabelsAsync(ZaloSession session, CancellationToken ct);

    Task<IReadOnlyList<ZaloLabelItem>> UpdateLabelsAsync(ZaloSession session, IReadOnlyList<ZaloLabelItem> labels, int version, CancellationToken ct);

    Task<IReadOnlyList<ZaloQuickMessage>> GetQuickMessagesAsync(ZaloSession session, CancellationToken ct);

    Task<ZaloQuickMessage> AddQuickMessageAsync(ZaloSession session, string keyword, string title, CancellationToken ct);

    Task<ZaloQuickMessage> UpdateQuickMessageAsync(ZaloSession session, int itemId, string keyword, string title, CancellationToken ct);

    Task RemoveQuickMessageAsync(ZaloSession session, int[] itemIds, CancellationToken ct);
}

internal sealed class ZaloAccountControlApi : IZaloAccountControlApi
{
    public async Task<ZaloAccountInfo> FetchAccountInfoAsync(ZaloSession session, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.FetchAccountInfoAsync(session, ct).ConfigureAwait(false);
    }

    public async Task UpdateProfileAsync(ZaloSession session, ZaloProfileUpdateOptions options, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        await client.UpdateProfileAsync(session, options, ct).ConfigureAwait(false);
    }

    public async Task UpdateProfileBioAsync(ZaloSession session, string bio, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        await client.UpdateProfileBioAsync(session, bio, ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<string>> GetAvatarListAsync(ZaloSession session, int page, int count, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.GetAvatarListAsync(session, page, count, ct).ConfigureAwait(false);
    }

    public async Task ChangeAccountAvatarAsync(ZaloSession session, byte[] imageBytes, string fileName, int width, int height, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        await client.ChangeAccountAvatarAsync(session, imageBytes, fileName, width, height, ct).ConfigureAwait(false);
    }

    public async Task ReuseAvatarAsync(ZaloSession session, string avatarId, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        await client.ReuseAvatarAsync(session, avatarId, ct).ConfigureAwait(false);
    }

    public async Task DeleteAvatarAsync(ZaloSession session, IReadOnlyList<string> avatarIds, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        await client.DeleteAvatarAsync(session, avatarIds, ct).ConfigureAwait(false);
    }

    public async Task<ZaloLinkedDevicesSnapshot> GetListDeviceAsync(ZaloSession session, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.GetListDeviceAsync(session, ct).ConfigureAwait(false);
    }

    public async Task<long> KeepAliveAsync(ZaloSession session, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.KeepAliveAsync(session, ct).ConfigureAwait(false);
    }

    public async Task<bool> LogoutAsync(ZaloSession session, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.LogoutAsync(session, ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyDictionary<string, int>> GetSettingsAsync(ZaloSession session, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.GetSettingsAsync(session, ct).ConfigureAwait(false);
    }

    public async Task UpdateSettingsAsync(ZaloSession session, string key, int value, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        await client.UpdateSettingsAsync(session, key, value, ct).ConfigureAwait(false);
    }

    public async Task UpdateActiveStatusAsync(ZaloSession session, bool active, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        await client.UpdateActiveStatusAsync(session, active, ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ZaloLabelItem>> GetLabelsAsync(ZaloSession session, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.GetLabelsAsync(session, ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ZaloLabelItem>> UpdateLabelsAsync(ZaloSession session, IReadOnlyList<ZaloLabelItem> labels, int version, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.UpdateLabelsAsync(session, labels, version, ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ZaloQuickMessage>> GetQuickMessagesAsync(ZaloSession session, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.GetQuickMessagesAsync(session, ct).ConfigureAwait(false);
    }

    public async Task<ZaloQuickMessage> AddQuickMessageAsync(ZaloSession session, string keyword, string title, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.AddQuickMessageAsync(session, keyword, title, ct).ConfigureAwait(false);
    }

    public async Task<ZaloQuickMessage> UpdateQuickMessageAsync(ZaloSession session, int itemId, string keyword, string title, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.UpdateQuickMessageAsync(session, itemId, keyword, title, ct).ConfigureAwait(false);
    }

    public async Task RemoveQuickMessageAsync(ZaloSession session, int[] itemIds, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        await client.RemoveQuickMessageAsync(session, itemIds, ct).ConfigureAwait(false);
    }
}
