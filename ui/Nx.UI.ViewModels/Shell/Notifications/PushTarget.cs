// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.UI.ViewModels.Shell.Notifications;

/// <summary>
/// What a tapped phone notification points at: ids only. A later target is one new case here,
/// read by <see cref="Parse"/>, and one new branch where <see cref="AppShellViewModel"/> opens a target; the platform
/// heads hand over every value they received and need no change.
/// </summary>
/// <param name="OrganizationId">The organization the notification is about.</param>
public abstract record PushTarget(Guid OrganizationId)
{
    /// <summary>
    /// Reads the data of a push. Any app can hand a head such values, so this is fail-closed: an unknown version or kind,
    /// or a missing, malformed or empty id, gives <see langword="null"/>.
    /// </summary>
    /// <param name="value">Returns the value of a key of the data, or <see langword="null"/>.</param>
    public static PushTarget? Parse(Func<string, string?> value)
    {
        ArgumentNullException.ThrowIfNull(value);

        if (!string.Equals(value("v"), "1", StringComparison.Ordinal) || !TryReadId(value("organization"), out Guid organizationId))
        {
            return null;
        }

        return value("kind") switch
        {
            "chat" when TryReadId(value("room"), out Guid roomId) => new RoomPushTarget(organizationId, roomId),
            "conversation" when TryReadId(value("conversation"), out Guid conversationId) => new ConversationPushTarget(organizationId, conversationId),
            "customer" when TryReadId(value("contact"), out Guid contactId) => new CustomerPushTarget(organizationId, contactId),
            "announcement" => new AnnouncementPushTarget(organizationId),
            _ => null,
        };
    }

    private static bool TryReadId(string? text, out Guid id) => Guid.TryParseExact(text, "D", out id) && id != Guid.Empty;
}

/// <summary>A room of an organization.</summary>
/// <param name="OrganizationId">The organization.</param>
/// <param name="RoomId">The room.</param>
public sealed record RoomPushTarget(Guid OrganizationId, Guid RoomId) : PushTarget(OrganizationId);

/// <summary>The announcements of an organization.</summary>
/// <param name="OrganizationId">The organization.</param>
public sealed record AnnouncementPushTarget(Guid OrganizationId) : PushTarget(OrganizationId);

/// <summary>A customer conversation of an organization; in the client it is a room with the conversation's id.</summary>
/// <param name="OrganizationId">The organization.</param>
/// <param name="ConversationId">The conversation.</param>
public sealed record ConversationPushTarget(Guid OrganizationId, Guid ConversationId) : PushTarget(OrganizationId);

/// <summary>A customer of an organization who has no conversation; it opens as their record in the CRM.</summary>
/// <param name="OrganizationId">The organization.</param>
/// <param name="ContactId">The contact.</param>
public sealed record CustomerPushTarget(Guid OrganizationId, Guid ContactId) : PushTarget(OrganizationId);
