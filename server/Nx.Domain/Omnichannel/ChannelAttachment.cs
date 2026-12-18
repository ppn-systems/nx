// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;

namespace Nx.Domain.Omnichannel;

/// <summary>Attachment metadata for an agent-authored message.</summary>
/// <param name="ObjectId">Committed storage object identifier.</param>
/// <param name="FileName">Original file name.</param>
/// <param name="ContentType">MIME content type.</param>
/// <param name="SizeBytes">Size in bytes.</param>
public sealed record ChannelAttachment(Guid ObjectId, string FileName, string ContentType, long SizeBytes);
