// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Text.Json.Serialization;

namespace Nx.Abstractions.Omnichannel.Commands;

/// <summary>
/// JSON written by a connector into <c>omni_connector_command.result</c>.
/// A field that is not set is not written, so terminal results carry no <c>qrImageBase64</c> key.
/// </summary>
/// <param name="Status">Machine-readable status (<see cref="ConnectorCommandStatuses"/>).</param>
/// <param name="QrImageBase64">Base64 QR image; only present while the command is waiting for a scan.</param>
/// <param name="ExpiresAtUnixMs">QR expiry in Unix milliseconds; 0 when not applicable.</param>
/// <param name="ChannelAccountId">Channel account created or re-connected by the command.</param>
/// <param name="DisplayName">Provider display name once known.</param>
/// <param name="Reason">Machine-readable reason (<see cref="ConnectorCommandReasons"/>).</param>
public sealed record ConnectorCommandResultPayload(
    string Status,
    string? QrImageBase64,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] long ExpiresAtUnixMs,
    Guid? ChannelAccountId,
    string? DisplayName,
    string? Reason)
{
    /// <summary>A result that says a status and, where there is one, the account.</summary>
    public static ConnectorCommandResultPayload Of(string status, Guid? accountId = null) => new(status, null, 0, accountId, null, null);

    /// <summary>A failed result with its reason.</summary>
    public static ConnectorCommandResultPayload Failed(string? reason, Guid? accountId = null)
        => new(ConnectorCommandStatuses.Failed, null, 0, accountId, null, reason);
}
