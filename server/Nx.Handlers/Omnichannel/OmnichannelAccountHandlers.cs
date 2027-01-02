// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Omnichannel.Accounts;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Accounts.C2S;
using Nx.Contracts.Omnichannel.Accounts.S2C;
using Nx.Contracts.Omnichannel.Linking.C2S;
using Nx.Contracts.Omnichannel.Linking.S2C;
using Nx.Domain.Identity.Roles;
using Nx.Handlers.Internal;
using Nx.Handlers.Mapping;
using Nx.Handlers.Security;
using Nx.Handlers.Session;

namespace Nx.Handlers.Omnichannel;

/// <summary>
/// Handles omnichannel channel account packets (<c>0x4000–0x400F</c>).
/// Every request is authorized by <see cref="RequirePermissionAttribute"/> and re-checked by the service.
/// </summary>
[PacketHandler("Nx.Omnichannel")]
public sealed class OmnichannelAccountHandlers
{
    private readonly IChannelAccountService _accounts;
    private readonly IChannelAccountManagerService _accountManager;
    private readonly IAccessTokenAccountService _tokenAccounts;
    private readonly ConnectionRegistry _registry;

    internal OmnichannelAccountHandlers(
        IChannelAccountService accounts,
        IChannelAccountManagerService accountManager,
        IAccessTokenAccountService tokenAccounts,
        ConnectionRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(accountManager);
        ArgumentNullException.ThrowIfNull(tokenAccounts);
        ArgumentNullException.ThrowIfNull(registry);
        _accounts = accounts;
        _accountManager = accountManager;
        _tokenAccounts = tokenAccounts;
        _registry = registry;
    }

    /// <summary>Opcode <c>0x4000</c>. Starts a QR login for the caller.</summary>
    [PacketOpcode(OmnichannelOpCode.StartQrLogin)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(5, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelChannelAccountManage)]
    public ValueTask HandleStartQrLoginAsync(IPacketContext<StartQrLogin> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        ChannelKind kind = context.Packet.Kind;
        Guid channelAccountId = context.Packet.ChannelAccountId;
        Guid proxyId = context.Packet.ProxyId;
        return PacketReplies.ExecuteAuthenticatedReplyAsync(
            context,
            _registry,
            (_accounts, kind, channelAccountId, proxyId),
            static (rc, state, ct) => state._accounts.StartQrLoginAsync(rc, state.kind, state.channelAccountId, state.proxyId, ct),
            static (StartQrLoginReply reply, StartQrLoginResult state) =>
            {
                reply.Status = state.Status;
                reply.LoginId = state.LoginId;
            },
            static (reply, _) => reply.Status = OpStatus.Unauthorized);
    }

    /// <summary>Opcode <c>0x4002</c>. Cancels a pending QR login owned by the caller.</summary>
    [PacketOpcode(OmnichannelOpCode.CancelQrLogin)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(10, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelChannelAccountManage)]
    public ValueTask HandleCancelQrLoginAsync(IPacketContext<CancelQrLogin> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Guid loginId = context.Packet.LoginId;
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_accounts, loginId),
            static (rc, state, ct) => state._accounts.CancelQrLoginAsync(rc, state.loginId, ct));
    }

    /// <summary>Opcode <c>0x4004</c>. Lists the organization's channel accounts; the state reason is cleared unless the caller can manage them.</summary>
    [PacketOpcode(OmnichannelOpCode.ListChannelAccounts)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelConversationRead)]
    public ValueTask HandleListChannelAccountsAsync(IPacketContext<ListChannelAccounts> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return PacketReplies.ExecuteAuthenticatedReplyAsync(
            context,
            _registry,
            _accounts,
            static (rc, state, ct) => state.ListChannelAccountsAsync(rc, ct),
            static (ListChannelAccountsReply reply, ListChannelAccountsResult state) =>
            {
                reply.Status = state.Status;
                reply.Accounts = state.Status == OpStatus.Ok
                    ? ChannelAccountWireMapper.ToWire(state.Accounts)
                    : [];
                reply.CallerCanManage = state.Status == OpStatus.Ok && state.CallerCanManage;
                reply.PollFeatures = state.Status == OpStatus.Ok ? state.PollFeatures : ChannelPollFeatures.None;
                reply.FriendAnswersEnabled = state.Status == OpStatus.Ok && state.FriendAnswersEnabled;
            },
            static (reply, _) => reply.Status = OpStatus.Unauthorized);
    }

    /// <summary>Opcode <c>0x4006</c>. Disconnects a channel account.</summary>
    [PacketOpcode(OmnichannelOpCode.DisconnectChannelAccount)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(10, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelChannelAccountManage)]
    public ValueTask HandleDisconnectChannelAccountAsync(IPacketContext<DisconnectChannelAccount> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Guid accountId = context.Packet.ChannelAccountId;
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_accounts, accountId),
            static (rc, state, ct) => state._accounts.DisconnectChannelAccountAsync(rc, state.accountId, ct));
    }

    /// <summary>Opcode <c>0x4008</c>. Requests a reconnect of a channel account.</summary>
    [PacketOpcode(OmnichannelOpCode.ReconnectChannelAccount)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(10, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelChannelAccountManage)]
    public ValueTask HandleReconnectChannelAccountAsync(IPacketContext<ReconnectChannelAccount> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Guid accountId = context.Packet.ChannelAccountId;
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_accounts, accountId),
            static (rc, state, ct) => state._accounts.ReconnectChannelAccountAsync(rc, state.accountId, ct));
    }

    /// <summary>Opcode <c>0x400A</c>. Appoints, replaces or clears the manager of a channel account.</summary>
    [PacketOpcode(OmnichannelOpCode.SetChannelAccountManager)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(10, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelChannelAccountManage)]
    public ValueTask HandleSetChannelAccountManagerAsync(IPacketContext<SetChannelAccountManager> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Guid accountId = context.Packet.ChannelAccountId;
        Guid managerId = context.Packet.ManagerMemberId;
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_accountManager, accountId, managerId),
            static (rc, state, ct) => state._accountManager.SetChannelAccountManagerAsync(rc, state.accountId, state.managerId, ct));
    }

    /// <summary>Opcode <c>0x400C</c>. Connects a channel account linked by access token with its write-only token.</summary>
    [PacketOpcode(OmnichannelOpCode.ConnectAccessTokenAccount)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(5, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelChannelAccountManage)]
    public ValueTask HandleConnectAccessTokenAccountAsync(IPacketContext<ConnectAccessTokenAccount> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        ChannelKind kind = context.Packet.Kind;
        Guid accountId = context.Packet.ChannelAccountId;
        string externalAccountId = context.Packet.ExternalAccountId;
        string displayName = context.Packet.DisplayName;
        string token = context.Packet.AccessToken;
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_tokenAccounts, kind, accountId, externalAccountId, displayName, token),
            static (rc, state, ct) => state._tokenAccounts.ConnectAccessTokenAccountAsync(rc, state.kind, state.accountId, state.externalAccountId, state.displayName, state.token, ct));
    }
}
