// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nalix.Abstractions.Middleware;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Networking.Protocols;
using Nalix.Abstractions.Security;
using Nalix.Runtime.Extensions;
using Nx.Abstractions.Identity.Roles;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
using Nx.Contracts.Identity.Sessions.C2S;
using Nx.Handlers.Internal;
using Nx.Handlers.Protocol;
using Nx.Handlers.Security;
using Nx.Handlers.Session;

namespace Nx.Handlers.Middleware;

/// <summary>
/// Enforces authenticated principal presence and fine-grained <see cref="RequirePermissionAttribute"/> RBAC authorization
/// before application handlers execute.
/// </summary>
[MiddlewareOrder(100)]
[MiddlewareStage(MiddlewareStage.Inbound)]
internal sealed class OrganizationScopeMiddleware(
    ConnectionRegistry registry,
    ILogger logger,
    IMemberPermissionResolver? rbacResolver = null)
    : IPacketMiddleware<IPacket>
{
    private readonly ConnectionRegistry _registry = registry ?? throw new ArgumentNullException(nameof(registry));
    private readonly ILogger _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    private readonly IMemberPermissionResolver? _rbacService = rbacResolver;

    public async ValueTask InvokeAsync(IPacketContext<IPacket> context, Func<CancellationToken, ValueTask> next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        if (context.Connection.IsDisposed)
        {
            return;
        }

        ushort opCode = context.Packet.Header.OpCode;
        if (opCode <= WireOpCodeBands.FrameworkOpCodeMax || opCode == SharedOpCode.WireHello)
        {
            await next(context.CancellationToken).ConfigureAwait(false);
            return;
        }

        PermissionLevel requiredLevel = context.Attributes.Permission?.Level ?? PermissionLevel.NONE;
        RequirePermissionAttribute? requireAttr = context.Attributes.GetCustomAttribute<RequirePermissionAttribute>();

        if (requiredLevel < PermissionLevel.GUEST && requireAttr is null)
        {
            await next(context.CancellationToken).ConfigureAwait(false);
            return;
        }

        if (!_registry.TryGetPrincipal(context.Connection.ConnectionId, out AuthenticatedPrincipal? principal)
            || principal is null)
        {
            _logger.MissingPrincipal(context.Connection.ConnectionId, opCode);
            await RefuseAsync(context, ProtocolReason.UNAUTHENTICATED).ConfigureAwait(false);
            return;
        }

        if (_rbacService is not null)
        {
            Nx.Domain.Identity.Roles.EffectivePermissionSet? refreshed = await _rbacService
                .RefreshPermissionsIfExpiredAsync(
                    principal.OrganizationId,
                    principal.MemberId,
                    principal.Permissions,
                    context.CancellationToken)
                .ConfigureAwait(false);

            if (refreshed is not null)
            {
                if (!_registry.TryGetPrincipal(context.Connection.ConnectionId, out principal) || principal is null)
                {
                    await RefuseAsync(context, ProtocolReason.UNAUTHENTICATED).ConfigureAwait(false);
                    return;
                }

                if (context.Connection.Level < requiredLevel)
                {
                    _logger.PermissionDenied(principal.OrganizationId.Value, principal.MemberId.Value, opCode);
                    await RefuseAsync(context, ProtocolReason.UNAUTHORIZED).ConfigureAwait(false);
                    return;
                }
            }
        }

        bool allowed = principal.MustChangePassword
            ? IsAllowedWithTemporaryPassword(context.Packet, principal) && HoldsPermission(principal, opCode, requireAttr)
            : HoldsPermission(principal, opCode, requireAttr);
        if (!allowed)
        {
            _logger.PermissionDenied(principal.OrganizationId.Value, principal.MemberId.Value, opCode);
            await RefuseAsync(context, ProtocolReason.UNAUTHORIZED).ConfigureAwait(false);
            return;
        }

        await next(context.CancellationToken).ConfigureAwait(false);
    }

    // A list of what a member with a temporary password may send; whatever is not on it, a new packet too, is refused.
    private static bool IsAllowedWithTemporaryPassword(IPacket packet, AuthenticatedPrincipal principal)
        => packet switch
        {
            ChangeOwnPassword or SignOutSession => true,
            RevokeDeviceSession revoke => revoke.TargetDeviceSessionId == principal.DeviceSessionId.Value
                && (revoke.TargetMemberId == Guid.Empty || revoke.TargetMemberId == principal.MemberId.Value),
            _ => false,
        };

    // Whatever the roles of the member grant, a temporary password can be changed.
    private static bool HoldsPermission(AuthenticatedPrincipal principal, ushort opCode, RequirePermissionAttribute? required)
        => required is null
            || (principal.MustChangePassword && opCode == IdentityOpCode.ChangeOwnPassword)
            || principal.Permissions.HasPermission(required.Permission);

    // A FAIL directive with the request's sequence id, as Nalix PermissionMiddleware refuses a level: it ends a waiting
    // call whatever reply type it waits for, while a MutationResult is ignored by a typed request. No ADVICE to retry,
    // and no cooldown: every refused request is answered.
    private static Task RefuseAsync(IPacketContext<IPacket> context, ProtocolReason reason)
        => context.Sender.SendAsync(
            ControlType.FAIL,
            reason,
            ProtocolAdvice.NONE,
            new ControlDirectiveOptions(ControlFlags.NONE, context.Packet.Header.SequenceId, context.Packet.Header.OpCode));
}
