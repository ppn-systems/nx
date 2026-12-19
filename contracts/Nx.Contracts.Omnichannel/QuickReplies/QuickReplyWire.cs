// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nalix.Abstractions.Serialization;
using Nx.Contracts.Common;

namespace Nx.Contracts.Omnichannel;

/// <summary>
/// A quick reply template.
/// </summary>
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class QuickReplyWire
{
    /// <summary>Wire-level bound for <see cref="Shortcut"/>; must equal <c>QuickReplyTemplateRenderer.ShortcutMaxLength</c> plus <c>WireBounds.TextSlack</c> (the service trims before checking).</summary>
    public const int MaxShortcut = 32 + WireBounds.TextSlack;

    /// <summary>Wire-level bound for <see cref="Title"/>; must equal <c>QuickReplyService.TitleMaxLength</c> plus <c>WireBounds.TextSlack</c> (the service trims before checking).</summary>
    public const int MaxTitle = 80 + WireBounds.TextSlack;

    /// <summary>Wire-level bound for <see cref="Body"/>; must equal <c>QuickReplyTemplateRenderer.BodyMaxLength</c>.</summary>
    public const int MaxBody = 4000;

    /// <summary>Wire-level bound for <see cref="AttachmentObjectIds"/>; must equal <c>QuickReplyTemplateRenderer.MaxAttachments</c>.</summary>
    public const int MaxAttachmentObjectIds = 5;

    /// <summary>Factory method required by Nalix <c>LiteSerializer.Fill</c>.</summary>
    public static QuickReplyWire Create() => new();

    /// <summary>Quick reply identifier.</summary>
    [SerializeOrder(0)]
    public Guid QuickReplyId { get; set; }

    /// <summary>Visibility scope.</summary>
    [SerializeOrder(1)]
    public QuickReplyScope Scope { get; set; }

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

    /// <summary>Returns <see langword="true"/> when every bounded member is within its wire bound.</summary>
    /// <returns>Whether this instance is within bounds.</returns>
    public bool IsWithinBounds()
    {
        if (!WireBounds.Within(this.Shortcut, MaxShortcut))
        {
            return false;
        }

        if (!WireBounds.Within(this.Title, MaxTitle))
        {
            return false;
        }

        if (!WireBounds.Within(this.Body, MaxBody))
        {
            return false;
        }

        if (!WireBounds.Within(this.AttachmentObjectIds, MaxAttachmentObjectIds))
        {
            return false;
        }

        return true;
    }
}
