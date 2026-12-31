// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Domain.Omnichannel.Messaging;

/// <summary>Attachment metadata for an agent-authored message.</summary>
/// <param name="ObjectId">Committed storage object identifier.</param>
/// <param name="FileName">Original file name.</param>
/// <param name="ContentType">MIME content type.</param>
/// <param name="SizeBytes">Size in bytes.</param>
public sealed record ChannelAttachment(Guid ObjectId, string FileName, string ContentType, long SizeBytes);
