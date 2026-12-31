// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Contracts.Common;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Sessions;

namespace Nx.Abstractions.Identity.Organizations;

/// <summary>
/// Organization settings administration: chat privacy, name and logo. Every operation requires <c>organization.settings.manage</c> and acts
/// only on the organization of the request context.
/// </summary>
public interface IOrganizationSettingsService
{
    /// <summary>Reads whether typing indicators and read receipts are enabled for the caller's organization.</summary>
    Task<(OpStatus Status, bool ChatReceiptsEnabled)> GetChatSettingsAsync(RequestContext context, CancellationToken ct = default);

    /// <summary>Switches typing indicators and read receipts on or off for the caller's organization (audited when changed).</summary>
    Task<OpStatus> SetChatReceiptsEnabledAsync(RequestContext context, bool enabled, CancellationToken ct = default);

    /// <summary>Reads the sign-in rules and the version a later save must name.</summary>
    Task<(OpStatus Status, SignInRules Rules, int Version)> GetSignInRulesAsync(RequestContext context, CancellationToken ct = default);

    /// <summary>
    /// Stores new sign-in rules over the version the caller read. A shorter session rule applies to existing sessions.
    /// </summary>
    Task<OpStatus> SetSignInRulesAsync(RequestContext context, SignInRules rules, int expectedVersion, CancellationToken ct = default);

    /// <summary>
    /// Renames the caller's organization (audited when changed). The name is trimmed; an empty, too long or
    /// control-character name is <see cref="OpStatus.Invalid"/>.
    /// </summary>
    Task<OpStatus> RenameAsync(RequestContext context, string name, CancellationToken ct = default);

    /// <summary>Sets, replaces or (with <see langword="null"/>) removes the logo of the caller's organization (audited when changed).</summary>
    Task<OpStatus> SetLogoAsync(RequestContext context, StorageObjectId? logoObjectId, CancellationToken ct = default);
}
