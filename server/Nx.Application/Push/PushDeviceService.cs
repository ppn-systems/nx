// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence.Push;
using Nx.Abstractions.Push;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Push;
using Nx.Domain.Push;

namespace Nx.Application.Push;

/// <summary>
/// Validates and stores push device registrations for the authenticated caller. Tokens are personal data and are
/// never logged.
/// </summary>
public sealed class PushDeviceService : IPushDeviceService
{
    /// <summary>Maximum active devices per member before the oldest are invalidated.</summary>
    public const int MaxActiveDevicesPerMember = 20;

    private const int MaxTokenLength = 4096;
    private const int MaxAppIdLength = 200;

    private readonly IPushDeviceRegistry _registry;

    /// <summary>Initializes a new <see cref="PushDeviceService"/>.</summary>
    public PushDeviceService(IPushDeviceRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        _registry = registry;
    }

    /// <inheritdoc />
    public async Task<RegisterPushDeviceOutcome> RegisterAsync(
        RequestContext context,
        RegisterPushDeviceCommand command,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (!IsValid(command))
        {
            return new RegisterPushDeviceOutcome(OpStatus.Invalid, Guid.Empty);
        }

        PushDeviceRecord saved = await _registry.UpsertDeviceAsync(
            new PushDeviceRecord
            {
                OrganizationId = context.OrganizationId,
                Id = Guid.CreateVersion7(),
                MemberId = context.MemberId,
                DeviceSessionId = context.DeviceSessionId.Value,
                Provider = command.Provider,
                Platform = command.Platform,
                Token = command.Token,
                AppId = command.AppId ?? string.Empty,
                Locale = NormalizeLocale(command.Locale),
            },
            ct).ConfigureAwait(false);

        _ = await _registry
            .TrimActiveDevicesAsync(context.OrganizationId, context.MemberId, MaxActiveDevicesPerMember, ct)
            .ConfigureAwait(false);

        return new RegisterPushDeviceOutcome(OpStatus.Ok, saved.Id);
    }

    /// <inheritdoc />
    public async Task<OpStatus> UnregisterAsync(RequestContext context, Guid deviceId, CancellationToken ct = default)
    {
        if (deviceId != Guid.Empty)
        {
            _ = await _registry
                .InvalidateOwnedDeviceAsync(context.OrganizationId, context.MemberId, deviceId, ct)
                .ConfigureAwait(false);
        }

        return OpStatus.Ok;
    }

    private static bool IsValid(RegisterPushDeviceCommand command)
    {
        string token = command.Token;
        if (string.IsNullOrEmpty(token) || token.Length > MaxTokenLength || (command.AppId?.Length ?? 0) > MaxAppIdLength)
        {
            return false;
        }

        foreach (char c in token)
        {
            if (char.IsWhiteSpace(c))
            {
                return false;
            }
        }

        bool combo = (command.Provider, command.Platform) switch
        {
            (PushProvider.Fcm, PushPlatform.Android or PushPlatform.Ios) => true,
            (PushProvider.Apns, PushPlatform.Ios or PushPlatform.MacOs) => true,
            (PushProvider.Wns, PushPlatform.Windows) => true,
            _ => false,
        };

        return combo && (command.Provider != PushProvider.Wns || WnsChannelUri.IsValid(token));
    }

    private static string NormalizeLocale(string? locale)
        => string.Equals(locale, "en-US", StringComparison.Ordinal) ? "en-US" : "vi-VN";
}
