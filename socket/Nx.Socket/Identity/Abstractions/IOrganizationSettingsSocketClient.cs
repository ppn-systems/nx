// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Socket.Identity.Organizations;

namespace Nx.Socket.Identity.Abstractions;

/// <summary>Organization settings administration over the encrypted session.</summary>
public interface IOrganizationSettingsSocketClient
{
    /// <summary>Reads whether typing indicators and read receipts are enabled; the flag is <see langword="false"/> on any non-<see cref="OpStatus.Ok"/> status.</summary>
    Task<(OpStatus Status, bool ChatReceiptsEnabled)> GetOrganizationChatSettingsAsync(CancellationToken ct = default);

    /// <summary>Switches typing indicators and read receipts on or off for the whole organization.</summary>
    Task<OpStatus> SetChatReceiptsEnabledAsync(bool enabled, CancellationToken ct = default);

    /// <summary>Reads the sign-in rules and the version a save must name; meaningful only on <see cref="OpStatus.Ok"/>.</summary>
    Task<(OpStatus Status, SignInRulesSnapshot Rules, int Version)> GetSignInRulesAsync(CancellationToken ct = default);

    /// <summary>Replaces the sign-in rules read at <paramref name="expectedVersion"/>.</summary>
    Task<OpStatus> SetSignInRulesAsync(SignInRulesSnapshot rules, int expectedVersion, CancellationToken ct = default);

    /// <summary>Renames the organization. Requires <c>organization.settings.manage</c>.</summary>
    Task<OpStatus> SetOrganizationNameAsync(string name, CancellationToken ct = default);

    /// <summary>
    /// Sets the organization's logo to an uploaded object, or removes it with <see cref="Guid.Empty"/>. Requires
    /// <c>organization.settings.manage</c>.
    /// </summary>
    Task<OpStatus> SetOrganizationLogoAsync(Guid objectId, CancellationToken ct = default);

    /// <summary>Subscribes to the server push that carries the organization's new name and logo.</summary>
    IDisposable SubscribeOrganizationProfileChanged(Action<string, Guid> callback);
}
