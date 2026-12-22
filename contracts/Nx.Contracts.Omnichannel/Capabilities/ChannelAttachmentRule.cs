// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Omnichannel.Capabilities;

/// <summary>What one channel accepts for one outbound attachment content type.</summary>
/// <param name="ContentType">The canonical content type the rule matches.</param>
/// <param name="MaxBytes">Largest attachment, in bytes, the channel accepts.</param>
/// <param name="AllowsCaption">Whether a caption may travel in the same message as the attachment.</param>
public sealed record ChannelAttachmentRule(string ContentType, long MaxBytes, bool AllowsCaption);
