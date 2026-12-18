// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using Nx.Contracts.Omnichannel;

namespace Nx.Domain.Omnichannel.Inbox;

/// <summary>A channel identity of a contact (provider name and first/last seen times).</summary>
/// <param name="ChannelAccountId">The channel account the identity belongs to.</param>
/// <param name="Channel">The channel kind of that account.</param>
/// <param name="ProviderDisplayName">The display name reported by the provider.</param>
/// <param name="FirstSeenAt">UTC time the identity was first seen.</param>
public sealed record ContactIdentity(Guid ChannelAccountId, ChannelKind Channel, string ProviderDisplayName, DateTimeOffset FirstSeenAt);

/// <summary>
/// A contact as shown to agents. The phone is personal data: it is returned to readers but must never be logged,
/// pushed or put in NOTIFY.
/// </summary>
public sealed record ContactProfile
{
    /// <summary>Gets the contact id (the surviving contact when a stale id followed a merge).</summary>
    public required Guid Id { get; init; }

    /// <summary>Gets the effective display name (agent override, else provider name).</summary>
    public required string DisplayName { get; init; }

    /// <summary>Gets the name reported by the provider.</summary>
    public string ProviderDisplayName { get; init; } = string.Empty;

    /// <summary>Gets the phone, or empty.</summary>
    public string Phone { get; init; } = string.Empty;

    /// <summary>Gets how the phone was set, as a <see cref="ContactPhoneSource"/> value.</summary>
    public short PhoneSource { get; init; }

    /// <summary>Gets the avatar storage object, when present.</summary>
    public Guid? AvatarObjectId { get; init; }

    /// <summary>Gets the channel identities.</summary>
    public IReadOnlyList<ContactIdentity> Identities { get; init; } = [];

    /// <summary>Gets the ids of the contact's conversations.</summary>
    public IReadOnlyList<Guid> ConversationIds { get; init; } = [];

    /// <summary>Gets the UTC time of the last update.</summary>
    public DateTimeOffset UpdatedAt { get; init; }
}
