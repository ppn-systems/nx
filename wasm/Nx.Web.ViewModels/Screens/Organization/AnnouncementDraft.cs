// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Identity.Announcements;
using Nx.Socket.Identity.Organizations;

namespace Nx.Web.ViewModels.Screens.Organization;

/// <summary>How long an announcement is shown.</summary>
public enum AnnouncementEnd
{
    /// <summary>One day from its start.</summary>
    OneDay,

    /// <summary>Three days from its start.</summary>
    ThreeDays,

    /// <summary>A week from its start.</summary>
    OneWeek,

    /// <summary>Until a date the member picks.</summary>
    OwnDate,
}

/// <summary>What is typed into the announcement editor. It is kept in memory only.</summary>
public sealed class AnnouncementDraft
{
    /// <summary>Gets the announcement being corrected, or null for a new one.</summary>
    public ManagedAnnouncementSnapshot? Original { get; set; }

    /// <summary>Gets or sets the title.</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>Gets or sets the text.</summary>
    public string Body { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether members must confirm that they have read it.</summary>
    public bool IsImportant { get; set; }

    /// <summary>Gets or sets a value indicating whether it starts as soon as it is sent.</summary>
    public bool StartsNow { get; set; } = true;

    /// <summary>Gets or sets the local start time as a <c>datetime-local</c> input writes it.</summary>
    public string StartText { get; set; } = string.Empty;

    private string _endText = string.Empty;

    /// <summary>Gets or sets how long it is shown.</summary>
    public AnnouncementEnd End { get; set; } = AnnouncementEnd.OneWeek;

    /// <summary>
    /// Gets or sets the local end time as a <c>datetime-local</c> input writes it. Writing one chooses an own date.
    /// </summary>
    public string EndText
    {
        get => _endText;
        set
        {
            _endText = value;
            this.End = AnnouncementEnd.OwnDate;
        }
    }

    /// <summary>Gets the level the draft stands for.</summary>
    public AnnouncementLevel Level => this.IsImportant ? AnnouncementLevel.Important : AnnouncementLevel.Normal;
}
