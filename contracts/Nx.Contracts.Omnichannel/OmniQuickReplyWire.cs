// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Omnichannel;

/// <summary>
/// A quick reply template.
/// </summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class OmniQuickReplyWire
{
    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static OmniQuickReplyWire Create() => new();

    /// <summary>Quick reply identifier.</summary>
    [SerializeOrder(0)]
    public Guid QuickReplyId { get; set; }

    /// <summary>Visibility scope.</summary>
    [SerializeOrder(1)]
    public OmniQuickReplyScope Scope { get; set; }

    /// <summary>Owner for personal replies, or <see cref="Guid.Empty"/>.</summary>
    [SerializeOrder(2)]
    public Guid OwnerMemberId { get; set; }

    /// <summary>Topic, or <see cref="Guid.Empty"/>.</summary>
    [SerializeOrder(3)]
    public Guid TopicId { get; set; }

    /// <summary>Slash shortcut without the slash.</summary>
    [SerializeOrder(4)]
    public string Shortcut { get; set; } = string.Empty;

    /// <summary>Display title.</summary>
    [SerializeOrder(5)]
    public string Title { get; set; } = string.Empty;

    /// <summary>Template body with optional variables.</summary>
    [SerializeOrder(6)]
    public string Body { get; set; } = string.Empty;

    /// <summary>Attachment storage objects.</summary>
    [SerializeOrder(7)]
    public Guid[] AttachmentObjectIds { get; set; } = [];

    /// <summary>Send without editing when chosen.</summary>
    [SerializeOrder(8)]
    public bool SendImmediately { get; set; }

    /// <summary>Display order.</summary>
    [SerializeOrder(9)]
    public int SortOrder { get; set; }

    /// <summary>Last update time in Unix milliseconds.</summary>
    [SerializeOrder(10)]
    public long UpdatedAtUnixMs { get; set; }
}
