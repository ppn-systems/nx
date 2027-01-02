// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Omnichannel.Commands;
using Nx.Connector.Zalo.Api;
using Nx.Contracts.Omnichannel.Operations;
using Zalo.Net.Contracts;

namespace Nx.Connector.Zalo.Commands.Directory;

/// <summary>Executes friend directory, lookup, alias, blocking, ID resolution, and VoIP signaling operations.</summary>
internal sealed class ZaloDirectoryAndVoipCommandHandler
{
    private readonly IZaloDirectoryAndVoipApi _api;

    public ZaloDirectoryAndVoipCommandHandler(IZaloDirectoryAndVoipApi api)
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
        switch ((int)kind)
        {
            case (int)ChannelWorkspaceOperationKind.ListAllFriends:
                {
                    int page = req.NumberValue > 0 ? (int)req.NumberValue : 1;
                    int count = req.SecondNumberValue > 0 ? (int)req.SecondNumberValue : 50;
                    IReadOnlyList<ZaloFriendInfo> friends = await _api.GetAllFriendsAsync(session, page, count, ct).ConfigureAwait(false);
                    return new ChannelOperationCommandResult(
                        ConnectorCommandStatuses.Completed,
                        NumberResult: friends.Count,
                        Items: [.. friends.Select(static f => new ChannelOperationItemPayload(f.UserId ?? string.Empty, Title: f.DisplayName ?? string.Empty, Subtitle: ZaloOperationCommandSupport.MaskPhone(f.PhoneNumber), Badge: f.Alias ?? string.Empty))]);
                }
            case (int)ChannelWorkspaceOperationKind.ListCloseFriends:
                return MapProfiles(await _api.GetCloseFriendsAsync(session, ct).ConfigureAwait(false));
            case (int)ChannelWorkspaceOperationKind.ListSentFriendRequests:
                return MapFriendRequests(await _api.GetSentFriendRequestsAsync(session, ct).ConfigureAwait(false));
            case (int)ChannelWorkspaceOperationKind.ListFriendRecommendations:
                return MapFriendRequests(await _api.GetFriendRecommendationsAsync(session, ct).ConfigureAwait(false));
            case (int)ChannelWorkspaceOperationKind.GetFriendRequestStatus:
                {
                    ZaloFriendshipStatus status = await _api.GetFriendRequestStatusAsync(session, req.TargetId, ct).ConfigureAwait(false);
                    return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed, TextResult: status.ToString());
                }
            case (int)ChannelWorkspaceOperationKind.GetFriendProfilesV2:
                return MapProfiles(await _api.GetFriendProfilesV2Async(session, req.Items ?? [req.TargetId], ct).ConfigureAwait(false));
            case (int)ChannelWorkspaceOperationKind.GetMiniProfiles:
                return MapProfiles(await _api.GetMiniProfilesAsync(session, req.Items ?? [req.TargetId], ct).ConfigureAwait(false));
            case (int)ChannelWorkspaceOperationKind.GetRelatedFriendGroups:
                {
                    IReadOnlyDictionary<string, IReadOnlyList<string>> map = await _api.GetRelatedFriendGroupsAsync(session, req.Items ?? [req.TargetId], ct).ConfigureAwait(false);
                    return new ChannelOperationCommandResult(
                        ConnectorCommandStatuses.Completed,
                        NumberResult: map.Count,
                        Items: [.. map.Select(static kv => new ChannelOperationItemPayload(kv.Key, Title: kv.Key, Detail: string.Join(", ", kv.Value ?? []), Count: kv.Value?.Count ?? 0))]);
                }
            case (int)ChannelWorkspaceOperationKind.FindUserByUsername:
                {
                    ZaloUserProfile? found = await _api.FindUserByUsernameAsync(session, req.TargetId, ct).ConfigureAwait(false);
                    return found is null
                        ? new ChannelOperationCommandResult(ConnectorCommandStatuses.Failed, Reason: ConnectorCommandReasons.NotFound)
                        : MapProfiles([found]);
                }
            case (int)ChannelWorkspaceOperationKind.GetUserQr:
                {
                    string url = await _api.GetUserQrAsync(session, req.TargetId, ct).ConfigureAwait(false);
                    return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed, TextResult: url ?? string.Empty);
                }
            case (int)ChannelWorkspaceOperationKind.GetUserQrUrls:
                {
                    IReadOnlyDictionary<string, string> urls = await _api.GetUserQrUrlsAsync(session, req.Items ?? [req.TargetId], ct).ConfigureAwait(false);
                    return new ChannelOperationCommandResult(
                        ConnectorCommandStatuses.Completed,
                        NumberResult: urls.Count,
                        Items: [.. urls.Select(static kv => new ChannelOperationItemPayload(kv.Key, Title: kv.Key, Detail: kv.Value ?? string.Empty))]);
                }
            case (int)ChannelWorkspaceOperationKind.GetUserLastOnline:
                {
                    ZaloOnlineStatus status = await _api.GetUserLastOnlineAsync(session, req.TargetId, ct).ConfigureAwait(false);
                    return new ChannelOperationCommandResult(
                        ConnectorCommandStatuses.Completed,
                        TextResult: status.StatusText ?? string.Empty,
                        NumberResult: status.LastOnlineTimestamp,
                        Items: [new ChannelOperationItemPayload(status.UserId ?? req.TargetId, Title: status.StatusText ?? string.Empty, TimestampUnixMs: status.LastOnlineTimestamp, Enabled: status.IsOnline)]);
                }
            case (int)ChannelWorkspaceOperationKind.ListFriendOnlines:
                {
                    IReadOnlyList<ZaloFriendOnlineEntry> onlines = await _api.GetFriendOnlinesAsync(session, ct).ConfigureAwait(false);
                    return new ChannelOperationCommandResult(
                        ConnectorCommandStatuses.Completed,
                        NumberResult: onlines.Count,
                        Items: [.. onlines.Select(static o => new ChannelOperationItemPayload(o.UserId ?? string.Empty, Title: o.UserId ?? string.Empty, Badge: o.Status ?? string.Empty, Enabled: true))]);
                }
            case (int)ChannelWorkspaceOperationKind.ListFriendAliases:
                {
                    int page = req.NumberValue > 0 ? (int)req.NumberValue : 1;
                    int count = req.SecondNumberValue > 0 ? (int)req.SecondNumberValue : 50;
                    IReadOnlyList<ZaloAliasEntry> aliases = await _api.GetAliasListAsync(session, page, count, ct).ConfigureAwait(false);
                    return new ChannelOperationCommandResult(
                        ConnectorCommandStatuses.Completed,
                        NumberResult: aliases.Count,
                        Items: [.. aliases.Select(static a => new ChannelOperationItemPayload(a.UserId ?? string.Empty, Title: a.Alias ?? string.Empty))]);
                }
            case (int)ChannelWorkspaceOperationKind.ChangeFriendAlias:
                await _api.ChangeFriendAliasAsync(session, req.TargetId, req.TextValue, ct).ConfigureAwait(false);
                return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed);
            case (int)ChannelWorkspaceOperationKind.RemoveFriendAlias:
                await _api.RemoveFriendAliasAsync(session, req.TargetId, ct).ConfigureAwait(false);
                return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed);
            case (int)ChannelWorkspaceOperationKind.RemoveFriend:
                await _api.RemoveFriendAsync(session, req.TargetId, ct).ConfigureAwait(false);
                return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed);
            case (int)ChannelWorkspaceOperationKind.BlockUser:
                await _api.BlockUserAsync(session, req.TargetId, ct).ConfigureAwait(false);
                return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed);
            case (int)ChannelWorkspaceOperationKind.UnblockUser:
                await _api.UnblockUserAsync(session, req.TargetId, ct).ConfigureAwait(false);
                return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed);
            case (int)ChannelWorkspaceOperationKind.BlockViewFeed:
                await _api.BlockViewFeedAsync(session, req.TargetId, req.FlagValue, ct).ConfigureAwait(false);
                return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed);
            case (int)ChannelWorkspaceOperationKind.ResolveZNoiseIds:
                {
                    ZaloNoiseIdMap map = await _api.ResolveZNoiseIdsAsync(session, req.Items ?? [req.TargetId], [], ct).ConfigureAwait(false);
                    return new ChannelOperationCommandResult(
                        ConnectorCommandStatuses.Completed,
                        NumberResult: map.GlobalToLocal?.Count ?? 0,
                        Items: [.. (map.GlobalToLocal ?? new Dictionary<string, string>()).Select(static kv => new ChannelOperationItemPayload(kv.Key, SecondaryId: kv.Value, Title: kv.Key, Subtitle: kv.Value))]);
                }
            case (int)ChannelWorkspaceOperationKind.EncryptGlobalIds:
                {
                    IReadOnlyDictionary<string, string> map = await _api.EncryptGlobalIdsAsync(session, req.Items ?? [req.TargetId], ct).ConfigureAwait(false);
                    return new ChannelOperationCommandResult(
                        ConnectorCommandStatuses.Completed,
                        NumberResult: map.Count,
                        Items: [.. map.Select(static kv => new ChannelOperationItemPayload(kv.Key, SecondaryId: kv.Value, Title: kv.Key, Subtitle: kv.Value))]);
                }
            case (int)ChannelWorkspaceOperationKind.DecryptGlobalIds:
                {
                    IReadOnlyDictionary<string, string> map = await _api.DecryptGlobalIdsAsync(session, req.Items ?? [req.TargetId], ct).ConfigureAwait(false);
                    return new ChannelOperationCommandResult(
                        ConnectorCommandStatuses.Completed,
                        NumberResult: map.Count,
                        Items: [.. map.Select(static kv => new ChannelOperationItemPayload(kv.Key, SecondaryId: kv.Value, Title: kv.Key, Subtitle: kv.Value))]);
                }
            case (int)ChannelWorkspaceOperationKind.RequestVoipCall:
                {
                    ZaloCallType callType = req.NumberValue > 0 ? (ZaloCallType)req.NumberValue : ZaloCallType.DirectAudio;
                    string res = await _api.RequestVoipCallAsync(session, req.TargetId, callType, req.SecondNumberValue, req.TextValue, ct).ConfigureAwait(false);
                    return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed, TextResult: res ?? string.Empty);
                }
            case (int)ChannelWorkspaceOperationKind.RingVoipCall:
                {
                    string res = await _api.RingVoipCallAsync(session, req.TargetId, req.SecondNumberValue, ct).ConfigureAwait(false);
                    return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed, TextResult: res ?? string.Empty);
                }
            case (int)ChannelWorkspaceOperationKind.CancelVoipCall:
                {
                    ZaloCallType callType = req.NumberValue > 0 ? (ZaloCallType)req.NumberValue : ZaloCallType.DirectAudio;
                    string res = await _api.CancelVoipCallAsync(session, req.TargetId, req.SecondNumberValue, callType, ct).ConfigureAwait(false);
                    return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed, TextResult: res ?? string.Empty);
                }
            case (int)ChannelWorkspaceOperationKind.EndVoipCall:
                {
                    string res = await _api.EndVoipCallAsync(session, req.TargetId, req.SecondNumberValue, ct).ConfigureAwait(false);
                    return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed, TextResult: res ?? string.Empty);
                }
            case (int)ChannelWorkspaceOperationKind.SendVoipSignal:
                {
                    ZaloVoipSignalCommand signal = (ZaloVoipSignalCommand)req.NumberValue;
                    string res = await _api.SendVoipSignalAsync(session, signal, req.TextValue, ct).ConfigureAwait(false);
                    return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed, TextResult: res ?? string.Empty);
                }
            default:
                return new ChannelOperationCommandResult(ConnectorCommandStatuses.Failed, Reason: ConnectorCommandReasons.UnsupportedCommand);
        }
    }

    private static ChannelOperationCommandResult MapProfiles(IReadOnlyList<ZaloUserProfile> profiles)
        => new(
            ConnectorCommandStatuses.Completed,
            NumberResult: profiles.Count,
            TextResult: profiles.Count > 0 ? profiles[0].DisplayName ?? string.Empty : string.Empty,
            Items: [.. profiles.Select(static p => new ChannelOperationItemPayload(p.Uid ?? string.Empty, Title: p.DisplayName ?? string.Empty, Detail: p.AvatarUrl ?? string.Empty))]);

    private static ChannelOperationCommandResult MapFriendRequests(IReadOnlyList<ZaloFriendRequestItem> requests)
        => new(
            ConnectorCommandStatuses.Completed,
            NumberResult: requests.Count,
            Items: [.. requests.Select(static r => new ChannelOperationItemPayload(r.UserId ?? string.Empty, Title: r.DisplayName ?? string.Empty, Subtitle: r.ZaloName ?? string.Empty, Detail: r.Message ?? string.Empty, TimestampUnixMs: r.Timestamp, Enabled: r.IsIncoming))]);
}
