// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Codec.Pooling;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Settings.C2S;
using Nx.Contracts.Identity.Settings.S2C;
using Nx.Socket.Connection;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Identity.Abstractions;

namespace Nx.Socket.Identity.Organizations;

/// <summary>Organization settings.</summary>
internal sealed class OrganizationSettingsSocketClient : IOrganizationSettingsSocketClient
{
    private readonly ISocketRequestChannel _channel;

    public OrganizationSettingsSocketClient(ISocketRequestChannel channel) => _channel = channel;

    /// <inheritdoc />
    public async Task<(OpStatus Status, bool ChatReceiptsEnabled)> GetOrganizationChatSettingsAsync(CancellationToken ct = default)
    {
        _channel.ThrowIfDisposed();

        using PacketScope<GetOrganizationChatSettings> lease = PacketFactory<GetOrganizationChatSettings>.Acquire();
        using GetOrganizationChatSettingsReply reply = await _channel
            .RequestAsync<GetOrganizationChatSettingsReply>(lease.Value, RequestTimeouts.Default, ct)
            .ConfigureAwait(false);

        return ToChatSettingsOutcome(reply);
    }

    /// <inheritdoc />
    public Task<OpStatus> SetChatReceiptsEnabledAsync(bool enabled, CancellationToken ct = default)
        => _channel.SendMutationAsync<SetChatReceiptsEnabled>(req => PopulateSetChatReceiptsEnabled(req, enabled), ct);

    /// <inheritdoc />
    public async Task<(OpStatus Status, SignInRulesSnapshot Rules, int Version)> GetSignInRulesAsync(CancellationToken ct = default)
    {
        _channel.ThrowIfDisposed();

        using PacketScope<GetOrganizationSignInRules> lease = PacketFactory<GetOrganizationSignInRules>.Acquire();
        try
        {
            using GetOrganizationSignInRulesReply reply = await _channel
                .RequestAsync<GetOrganizationSignInRulesReply>(lease.Value, RequestTimeouts.Default, ct)
                .ConfigureAwait(false);

            return (
                reply.Status,
                new SignInRulesSnapshot(reply.MinPasswordLength, reply.SessionIdleDays, reply.SessionMaxDays, reply.MaxDevices),
                reply.Version);
        }
        catch (Exception ex) when (RequestRejectionMapper.ToStatus(ex) is OpStatus.Unauthorized or OpStatus.Forbidden)
        {
            // The server refuses a request it does not allow with a FAIL directive, not with a reply.
            return (RequestRejectionMapper.ToStatus(ex), default, 0);
        }
    }

    /// <inheritdoc />
    public Task<OpStatus> SetSignInRulesAsync(SignInRulesSnapshot rules, int expectedVersion, CancellationToken ct = default)
        => _channel.SendMutationAsync<SetOrganizationSignInRules>(
            req =>
            {
                req.MinPasswordLength = rules.MinPasswordLength;
                req.SessionIdleDays = rules.SessionIdleDays;
                req.SessionMaxDays = rules.SessionMaxDays;
                req.MaxDevices = rules.MaxDevices;
                req.ExpectedVersion = expectedVersion;
            },
            ct);

    /// <inheritdoc />
    public Task<OpStatus> SetOrganizationNameAsync(string name, CancellationToken ct = default)
        => _channel.SendMutationAsync<SetOrganizationName>(req => PopulateSetOrganizationName(req, name), ct);

    /// <inheritdoc />
    public Task<OpStatus> SetOrganizationLogoAsync(Guid objectId, CancellationToken ct = default)
        => _channel.SendMutationAsync<SetOrganizationLogo>(req => PopulateSetOrganizationLogo(req, objectId), ct);

    /// <inheritdoc />
    public IDisposable SubscribeOrganizationProfileChanged(Action<string, Guid> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        return _channel.Subscribe<OrganizationProfileChangedEvent>(pkt => callback(pkt.Name ?? string.Empty, pkt.LogoObjectId));
    }

    // Trimmed like the service does, so stray whitespace cannot push a valid name over the exact wire bound.
    internal static void PopulateSetOrganizationName(SetOrganizationName req, string? name)
        => req.Name = name?.Trim() ?? string.Empty;

    internal static void PopulateSetOrganizationLogo(SetOrganizationLogo req, Guid objectId)
        => req.ObjectId = objectId;

    internal static void PopulateSetChatReceiptsEnabled(SetChatReceiptsEnabled req, bool enabled)
        => req.Enabled = enabled;

    internal static (OpStatus Status, bool ChatReceiptsEnabled) ToChatSettingsOutcome(GetOrganizationChatSettingsReply reply)
        => (reply.Status, reply.Status == OpStatus.Ok && reply.ChatReceiptsEnabled);
}
