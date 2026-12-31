// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;

namespace Nx.Domain.Omnichannel.Messaging;

/// <summary>Storage location of the object attached to an outbound message, read by the connector to deliver it.</summary>
/// <param name="ObjectKey">Private bucket object key.</param>
/// <param name="FileName">Stored display file name (never logged).</param>
/// <param name="ContentType">Stored MIME type.</param>
/// <param name="SizeBytes">Stored size in bytes.</param>
public sealed record OutboundAttachment(string ObjectKey, string FileName, string ContentType, long SizeBytes);

/// <summary>One conversation that references a media object (as a message attachment or as its contact's avatar).</summary>
/// <param name="ChannelAccountId">Channel account of the conversation (visibility is configured per account).</param>
/// <param name="AssigneeMemberIds">Members currently assigned to the conversation.</param>
public sealed record MediaReference(Guid ChannelAccountId, IReadOnlyList<Guid> AssigneeMemberIds);

/// <summary>Avatar re-hosting state of the contact behind a provider user.</summary>
/// <param name="ContactId">Contact identifier.</param>
/// <param name="SourceHash">Hash of the provider avatar URL path last re-hosted, or <see langword="null"/> when none.</param>
public sealed record ContactAvatarState(Guid ContactId, string? SourceHash);
