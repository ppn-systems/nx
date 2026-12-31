// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Domain.Identifiers;

namespace Nx.Domain.Omnichannel.Conversations;

/// <summary>A claimed marker push row as the connector sees it. The provider ids it carries never reach a log or a string form.</summary>
public sealed record ConversationMarkerPush
{
    /// <summary>Gets the owning organization.</summary>
    public required OrganizationId OrganizationId { get; init; }

    /// <summary>Gets the conversation identifier.</summary>
    public required Guid ConversationId { get; init; }

    /// <summary>Gets the channel account that owns the conversation.</summary>
    public required Guid ChannelAccountId { get; init; }

    /// <summary>Gets the marker kind.</summary>
    public required ConversationMarkerKind Kind { get; init; }

    /// <summary>Gets the provider uid of the account when the intent was recorded.</summary>
    public required string OwnerProviderUid { get; init; }

    /// <summary>Gets the provider thread id (bare, without a thread-type prefix).</summary>
    public required string ProviderThreadId { get; init; }

    /// <summary>Gets whether the conversation is direct or a group.</summary>
    public required ChannelConversationKind ConversationKind { get; init; }

    /// <summary>Gets whether the marker is to be switched on.</summary>
    public required bool DesiredEnabled { get; init; }

    /// <summary>Gets the desired mute end (UTC); only for a mute that is switched on.</summary>
    public DateTimeOffset? DesiredUntil { get; init; }

    /// <summary>Gets the version of the intent; a newer intent replaces the row and bumps it.</summary>
    public required long IntentVersion { get; init; }

    /// <summary>Gets the failed attempts so far.</summary>
    public required int Attempts { get; init; }

    /// <summary>Gets the UTC time the first intent of the row was recorded.</summary>
    public required DateTimeOffset CreatedAt { get; init; }

    /// <summary>Returns ids and the kind only; never the provider thread id or uid.</summary>
    /// <returns>A short description.</returns>
    public override string ToString() => $"ConversationMarkerPush {{ ConversationId = {this.ConversationId}, Kind = {this.Kind}, IntentVersion = {this.IntentVersion} }}";
}
