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
using Zalo.Net.Contracts;

namespace Nx.Connector.Zalo.Commands.Account;

/// <summary>Executes <see cref="ConnectorCommandKind.RunAccountOperation"/> for all <see cref="ChannelAccountOperationKind"/> values.</summary>
internal sealed class ZaloAccountControlCommandHandler
{
    private readonly IZaloAccountControlApi _api;
    private readonly ZaloOperationCommandSupport _support;

    public ZaloAccountControlCommandHandler(IZaloAccountControlApi api, ZaloOperationCommandSupport support)
    {
        ArgumentNullException.ThrowIfNull(api);
        ArgumentNullException.ThrowIfNull(support);
        _api = api;
        _support = support;
    }

    public async Task RunAsync(ConnectorCommandRecord command, CancellationToken ct)
    {
        ChannelAccountCommandRequest? req = ZaloCommandPayload.TryRead(command.PayloadJson, ConnectorCommandJsonContext.Default.ChannelAccountCommandRequest);
        if (req is null || !Enum.IsDefined((ChannelAccountOperationKind)req.Operation))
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

        ChannelAccountOperationKind kind = (ChannelAccountOperationKind)req.Operation;
        _ = await _support.ExecuteAsync(command, token => this.ExecuteKindAsync(command, session, kind, req, token), ct).ConfigureAwait(false);
    }

    private async Task<ChannelOperationCommandResult> ExecuteKindAsync(
        ConnectorCommandRecord command,
        ZaloSession session,
        ChannelAccountOperationKind kind,
        ChannelAccountCommandRequest req,
        CancellationToken ct)
    {
        switch (kind)
        {
            case ChannelAccountOperationKind.FetchAccountInfo:
                {
                    ZaloAccountInfo info = await _api.FetchAccountInfoAsync(session, ct).ConfigureAwait(false);
                    return new ChannelOperationCommandResult(
                        ConnectorCommandStatuses.Completed,
                        TextResult: info.DisplayName ?? string.Empty,
                        Items:
                        [
                            new ChannelOperationItemPayload(
                            info.Uid ?? string.Empty,
                            SecondaryId: info.GlobalId ?? string.Empty,
                            Title: info.DisplayName ?? string.Empty,
                            Subtitle: ZaloOperationCommandSupport.MaskPhone(info.PhoneNumber),
                            Detail: info.Status ?? string.Empty,
                            Badge: info.ZaloName ?? string.Empty,
                            Count: info.Gender,
                            TimestampUnixMs: info.Dob,
                            Enabled: info.IsBusiness),
                        ]);
                }
            case ChannelAccountOperationKind.UpdateProfile:
                {
                    ZaloProfileUpdateOptions options = new(
                        req.TextValue,
                        req.SecondaryValue,
                        (int)req.NumberValue,
                        req.TargetId,
                        null,
                        null,
                        null,
                        null);
                    await _api.UpdateProfileAsync(session, options, ct).ConfigureAwait(false);
                    return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed);
                }
            case ChannelAccountOperationKind.UpdateProfileBio:
                await _api.UpdateProfileBioAsync(session, req.TextValue, ct).ConfigureAwait(false);
                return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed);
            case ChannelAccountOperationKind.ListAvatars:
                {
                    int page = req.NumberValue > 0 ? (int)req.NumberValue : 1;
                    IReadOnlyList<string> ids = await _api.GetAvatarListAsync(session, page, 20, ct).ConfigureAwait(false);
                    return new ChannelOperationCommandResult(
                        ConnectorCommandStatuses.Completed,
                        NumberResult: ids.Count,
                        Items: [.. ids.Select(static id => new ChannelOperationItemPayload(id, Title: id))]);
                }
            case ChannelAccountOperationKind.ChangeAccountAvatar:
                {
                    (byte[]? bytes, string fileName, string? loadError) = await _support.LoadAttachmentBytesAsync(command.OrganizationId, req.AttachmentObjectId, ct).ConfigureAwait(false);
                    if (bytes is null)
                    {
                        return new ChannelOperationCommandResult(ConnectorCommandStatuses.Failed, Reason: loadError);
                    }

                    int size = req.NumberValue > 0 ? (int)req.NumberValue : 512;
                    await _api.ChangeAccountAvatarAsync(session, bytes, fileName, size, size, ct).ConfigureAwait(false);
                    return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed);
                }
            case ChannelAccountOperationKind.ReuseAvatar:
                await _api.ReuseAvatarAsync(session, req.TargetId, ct).ConfigureAwait(false);
                return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed);
            case ChannelAccountOperationKind.DeleteAvatars:
                {
                    string[] ids = req.Items is { Length: > 0 } ? req.Items : [req.TargetId];
                    await _api.DeleteAvatarAsync(session, ids, ct).ConfigureAwait(false);
                    return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed, NumberResult: ids.Length);
                }
            case ChannelAccountOperationKind.ListLinkedDevices:
                {
                    ZaloLinkedDevicesSnapshot devices = await _api.GetListDeviceAsync(session, ct).ConfigureAwait(false);
                    return new ChannelOperationCommandResult(
                        ConnectorCommandStatuses.Completed,
                        NumberResult: devices.CompanionCount,
                        TextResult: devices.MasterId ?? string.Empty,
                        Items:
                        [
                            new ChannelOperationItemPayload(
                            devices.MasterId ?? string.Empty,
                            Title: devices.MasterId ?? string.Empty,
                            Count: devices.CompanionCount,
                            TimestampUnixMs: devices.LastUpdateTs),
                        ]);
                }
            case ChannelAccountOperationKind.KeepAlive:
                {
                    long ts = await _api.KeepAliveAsync(session, ct).ConfigureAwait(false);
                    return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed, NumberResult: ts);
                }
            case ChannelAccountOperationKind.RemoteLogout:
                {
                    bool ok = await _api.LogoutAsync(session, ct).ConfigureAwait(false);
                    return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed, NumberResult: ok ? 1 : 0);
                }
            case ChannelAccountOperationKind.GetSettings:
                {
                    IReadOnlyDictionary<string, int> settings = await _api.GetSettingsAsync(session, ct).ConfigureAwait(false);
                    return new ChannelOperationCommandResult(
                        ConnectorCommandStatuses.Completed,
                        NumberResult: settings.Count,
                        Items: [.. settings.Select(static kv => new ChannelOperationItemPayload(kv.Key, Title: kv.Key, Count: kv.Value))]);
                }
            case ChannelAccountOperationKind.UpdateSetting:
                await _api.UpdateSettingsAsync(session, req.TargetId, (int)req.NumberValue, ct).ConfigureAwait(false);
                return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed);
            case ChannelAccountOperationKind.UpdateActiveStatus:
                await _api.UpdateActiveStatusAsync(session, req.FlagValue, ct).ConfigureAwait(false);
                return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed, NumberResult: req.FlagValue ? 1 : 0);
            case ChannelAccountOperationKind.ListProviderLabels:
                {
                    IReadOnlyList<ZaloLabelItem> labels = await _api.GetLabelsAsync(session, ct).ConfigureAwait(false);
                    return MapLabels(labels);
                }
            case ChannelAccountOperationKind.UpdateProviderLabels:
                {
                    int id = int.TryParse(req.TargetId, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) ? parsed : 0;
                    IReadOnlyList<ZaloLabelItem> existing = await _api.GetLabelsAsync(session, ct).ConfigureAwait(false);
                    List<ZaloLabelItem> next = [.. existing];
                    ZaloLabelItem item = new(id, req.TextValue, req.TextValue, req.SecondaryValue, string.Empty, req.Items ?? [], 0);
                    int idx = next.FindIndex(l => l.Id == id);
                    if (idx >= 0)
                    {
                        next[idx] = item;
                    }
                    else
                    {
                        next.Add(item);
                    }

                    IReadOnlyList<ZaloLabelItem> updated = await _api.UpdateLabelsAsync(session, next, (int)req.NumberValue, ct).ConfigureAwait(false);
                    return MapLabels(updated);
                }
            case ChannelAccountOperationKind.ListProviderQuickMessages:
                {
                    IReadOnlyList<ZaloQuickMessage> items = await _api.GetQuickMessagesAsync(session, ct).ConfigureAwait(false);
                    return new ChannelOperationCommandResult(
                        ConnectorCommandStatuses.Completed,
                        NumberResult: items.Count,
                        Items: [.. items.Select(static q => new ChannelOperationItemPayload(
                        q.Id.ToString(CultureInfo.InvariantCulture),
                        Title: q.Keyword ?? string.Empty,
                        Subtitle: q.Title ?? string.Empty,
                        Count: q.Type,
                        TimestampUnixMs: q.LastModified))]);
                }
            case ChannelAccountOperationKind.AddProviderQuickMessage:
                {
                    ZaloQuickMessage added = await _api.AddQuickMessageAsync(session, req.SecondaryValue, req.TextValue, ct).ConfigureAwait(false);
                    return new ChannelOperationCommandResult(
                        ConnectorCommandStatuses.Completed,
                        NumberResult: added.Id,
                        Items: [new ChannelOperationItemPayload(added.Id.ToString(CultureInfo.InvariantCulture), Title: added.Keyword ?? string.Empty, Subtitle: added.Title ?? string.Empty)]);
                }
            case ChannelAccountOperationKind.UpdateProviderQuickMessage:
                {
                    int id = int.TryParse(req.TargetId, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) ? parsed : 0;
                    ZaloQuickMessage updated = await _api.UpdateQuickMessageAsync(session, id, req.SecondaryValue, req.TextValue, ct).ConfigureAwait(false);
                    return new ChannelOperationCommandResult(
                        ConnectorCommandStatuses.Completed,
                        NumberResult: updated.Id,
                        Items: [new ChannelOperationItemPayload(updated.Id.ToString(CultureInfo.InvariantCulture), Title: updated.Keyword ?? string.Empty, Subtitle: updated.Title ?? string.Empty)]);
                }
            case ChannelAccountOperationKind.RemoveProviderQuickMessages:
                {
                    int[] ids = [.. (req.Items ?? [req.TargetId])
                    .Select(static s => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : 0)
                    .Where(static v => v > 0)];
                    await _api.RemoveQuickMessageAsync(session, ids, ct).ConfigureAwait(false);
                    return new ChannelOperationCommandResult(ConnectorCommandStatuses.Completed, NumberResult: ids.Length);
                }
            default:
                return new ChannelOperationCommandResult(ConnectorCommandStatuses.Failed, Reason: ConnectorCommandReasons.UnsupportedCommand);
        }
    }

    private static ChannelOperationCommandResult MapLabels(IReadOnlyList<ZaloLabelItem> labels)
        => new(
            ConnectorCommandStatuses.Completed,
            NumberResult: labels.Count,
            Items: [.. labels.Select(static l => new ChannelOperationItemPayload(
                l.Id.ToString(CultureInfo.InvariantCulture),
                Title: l.Text ?? string.Empty,
                Subtitle: l.Color ?? string.Empty,
                Badge: l.Emoji ?? string.Empty,
                Count: l.Conversations?.Count ?? 0,
                TimestampUnixMs: l.CreateTime))]);
}
