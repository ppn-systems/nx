// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Zalo.Net;
using Zalo.Net.Contracts;

namespace Nx.Connector.Zalo.Api;

/// <summary>Friend directory, lookup, aliases, blocking, ID utilities, and VoIP signaling operations behind a fakeable seam.</summary>
internal interface IZaloDirectoryAndVoipApi
{
    Task<IReadOnlyList<ZaloFriendInfo>> GetAllFriendsAsync(ZaloSession session, int page, int count, CancellationToken ct);

    Task<IReadOnlyList<ZaloUserProfile>> GetCloseFriendsAsync(ZaloSession session, CancellationToken ct);

    Task<IReadOnlyList<ZaloFriendRequestItem>> GetSentFriendRequestsAsync(ZaloSession session, CancellationToken ct);

    Task<IReadOnlyList<ZaloFriendRequestItem>> GetFriendRecommendationsAsync(ZaloSession session, CancellationToken ct);

    Task<ZaloFriendshipStatus> GetFriendRequestStatusAsync(ZaloSession session, string userId, CancellationToken ct);

    Task<IReadOnlyList<ZaloUserProfile>> GetFriendProfilesV2Async(ZaloSession session, IReadOnlyList<string> userIds, CancellationToken ct);

    Task<IReadOnlyList<ZaloUserProfile>> GetMiniProfilesAsync(ZaloSession session, string[] userIds, CancellationToken ct);

    Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> GetRelatedFriendGroupsAsync(ZaloSession session, IReadOnlyList<string> friendIds, CancellationToken ct);

    Task<ZaloUserProfile?> FindUserByUsernameAsync(ZaloSession session, string username, CancellationToken ct);

    Task<string> GetUserQrAsync(ZaloSession session, string userId, CancellationToken ct);

    Task<IReadOnlyDictionary<string, string>> GetUserQrUrlsAsync(ZaloSession session, IReadOnlyList<string> userIds, CancellationToken ct);

    Task<ZaloOnlineStatus> GetUserLastOnlineAsync(ZaloSession session, string userId, CancellationToken ct);

    Task<IReadOnlyList<ZaloFriendOnlineEntry>> GetFriendOnlinesAsync(ZaloSession session, CancellationToken ct);

    Task<IReadOnlyList<ZaloAliasEntry>> GetAliasListAsync(ZaloSession session, int page, int count, CancellationToken ct);

    Task ChangeFriendAliasAsync(ZaloSession session, string userId, string alias, CancellationToken ct);

    Task RemoveFriendAliasAsync(ZaloSession session, string friendId, CancellationToken ct);

    Task RemoveFriendAsync(ZaloSession session, string userId, CancellationToken ct);

    Task BlockUserAsync(ZaloSession session, string userId, CancellationToken ct);

    Task UnblockUserAsync(ZaloSession session, string userId, CancellationToken ct);

    Task BlockViewFeedAsync(ZaloSession session, string userId, bool isBlocked, CancellationToken ct);

    Task<ZaloNoiseIdMap> ResolveZNoiseIdsAsync(ZaloSession session, IReadOnlyList<string> znoiseIds, IReadOnlyList<string> globalIds, CancellationToken ct);

    Task<IReadOnlyDictionary<string, string>> EncryptGlobalIdsAsync(ZaloSession session, IReadOnlyList<string> uids, CancellationToken ct);

    Task<IReadOnlyDictionary<string, string>> DecryptGlobalIdsAsync(ZaloSession session, IReadOnlyList<string> globalIds, CancellationToken ct);

    Task<string> RequestVoipCallAsync(ZaloSession session, string targetUid, ZaloCallType callType, long callId, string codecJson, CancellationToken ct);

    Task<string> RingVoipCallAsync(ZaloSession session, string targetUid, long callId, CancellationToken ct);

    Task<string> CancelVoipCallAsync(ZaloSession session, string targetUid, long callId, ZaloCallType callType, CancellationToken ct);

    Task<string> EndVoipCallAsync(ZaloSession session, string targetUid, long callId, CancellationToken ct);

    Task<string> SendVoipSignalAsync(ZaloSession session, ZaloVoipSignalCommand command, string payloadJson, CancellationToken ct);
}

internal sealed class ZaloDirectoryAndVoipApi : IZaloDirectoryAndVoipApi
{
    public Task<IReadOnlyList<ZaloFriendInfo>> GetAllFriendsAsync(ZaloSession session, int page, int count, CancellationToken ct)
        => ZaloWebClient.GetAllFriendsAsync(session, page, count, ct);

    public async Task<IReadOnlyList<ZaloUserProfile>> GetCloseFriendsAsync(ZaloSession session, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.GetCloseFriendsAsync(session, ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ZaloFriendRequestItem>> GetSentFriendRequestsAsync(ZaloSession session, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.GetSentFriendRequestsAsync(session, ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ZaloFriendRequestItem>> GetFriendRecommendationsAsync(ZaloSession session, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.GetFriendRecommendationsAsync(session, ct).ConfigureAwait(false);
    }

    public async Task<ZaloFriendshipStatus> GetFriendRequestStatusAsync(ZaloSession session, string userId, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.GetFriendRequestStatusAsync(session, userId, ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ZaloUserProfile>> GetFriendProfilesV2Async(ZaloSession session, IReadOnlyList<string> userIds, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.GetFriendProfilesV2Async(session, userIds, ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ZaloUserProfile>> GetMiniProfilesAsync(ZaloSession session, string[] userIds, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.GetMiniProfilesAsync(session, userIds, ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> GetRelatedFriendGroupsAsync(ZaloSession session, IReadOnlyList<string> friendIds, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.GetRelatedFriendGroupsAsync(session, friendIds, ct).ConfigureAwait(false);
    }

    public async Task<ZaloUserProfile?> FindUserByUsernameAsync(ZaloSession session, string username, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.FindUserByUsernameAsync(session, username, ct).ConfigureAwait(false);
    }

    public async Task<string> GetUserQrAsync(ZaloSession session, string userId, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.GetUserQrAsync(session, userId, ct).ConfigureAwait(false) ?? string.Empty;
    }

    public async Task<IReadOnlyDictionary<string, string>> GetUserQrUrlsAsync(ZaloSession session, IReadOnlyList<string> userIds, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.GetUserQrUrlsAsync(session, userIds, ct).ConfigureAwait(false);
    }

    public async Task<ZaloOnlineStatus> GetUserLastOnlineAsync(ZaloSession session, string userId, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.GetUserLastOnlineAsync(session, userId, ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ZaloFriendOnlineEntry>> GetFriendOnlinesAsync(ZaloSession session, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.GetFriendOnlinesAsync(session, ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ZaloAliasEntry>> GetAliasListAsync(ZaloSession session, int page, int count, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.GetAliasListAsync(session, page, count, ct).ConfigureAwait(false);
    }

    public Task ChangeFriendAliasAsync(ZaloSession session, string userId, string alias, CancellationToken ct)
        => ZaloWebClient.ChangeFriendAliasAsync(session, userId, alias, ct);

    public async Task RemoveFriendAliasAsync(ZaloSession session, string friendId, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        await client.RemoveFriendAliasAsync(session, friendId, ct).ConfigureAwait(false);
    }

    public async Task RemoveFriendAsync(ZaloSession session, string userId, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        await client.RemoveFriendAsync(session, userId, ct).ConfigureAwait(false);
    }

    public Task BlockUserAsync(ZaloSession session, string userId, CancellationToken ct)
        => ZaloWebClient.BlockUserAsync(session, userId, ct);

    public Task UnblockUserAsync(ZaloSession session, string userId, CancellationToken ct)
        => ZaloWebClient.UnblockUserAsync(session, userId, ct);

    public async Task BlockViewFeedAsync(ZaloSession session, string userId, bool isBlocked, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        await client.BlockViewFeedAsync(session, userId, isBlocked, ct).ConfigureAwait(false);
    }

    public async Task<ZaloNoiseIdMap> ResolveZNoiseIdsAsync(ZaloSession session, IReadOnlyList<string> znoiseIds, IReadOnlyList<string> globalIds, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.ResolveZNoiseIdsAsync(session, znoiseIds, globalIds, ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyDictionary<string, string>> EncryptGlobalIdsAsync(ZaloSession session, IReadOnlyList<string> uids, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.EncryptGlobalIdsAsync(session, uids, ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyDictionary<string, string>> DecryptGlobalIdsAsync(ZaloSession session, IReadOnlyList<string> globalIds, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.DecryptGlobalIdsAsync(session, globalIds, ct).ConfigureAwait(false);
    }

    public async Task<string> RequestVoipCallAsync(ZaloSession session, string targetUid, ZaloCallType callType, long callId, string codecJson, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.RequestVoipCallAsync(session, targetUid, callType, callId, codecJson, ct).ConfigureAwait(false);
    }

    public async Task<string> RingVoipCallAsync(ZaloSession session, string targetUid, long callId, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.RingVoipCallAsync(session, targetUid, callId, ct).ConfigureAwait(false);
    }

    public async Task<string> CancelVoipCallAsync(ZaloSession session, string targetUid, long callId, ZaloCallType callType, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.CancelVoipCallAsync(session, targetUid, callId, callType, ct).ConfigureAwait(false);
    }

    public async Task<string> EndVoipCallAsync(ZaloSession session, string targetUid, long callId, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.EndVoipCallAsync(session, targetUid, callId, ct).ConfigureAwait(false);
    }

    public async Task<string> SendVoipSignalAsync(ZaloSession session, ZaloVoipSignalCommand command, string payloadJson, CancellationToken ct)
    {
        using ZaloWebClient client = new(session.Proxy);
        return await client.SendVoipSignalAsync(session, command, payloadJson, ct).ConfigureAwait(false);
    }
}
