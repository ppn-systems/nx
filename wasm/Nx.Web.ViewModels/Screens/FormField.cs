// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Web.ViewModels.Screens;

/// <summary>The field of a form that a refusal is about, so its text can stand under that field.</summary>
public enum FormField
{
    /// <summary>The refusal is about the form as a whole.</summary>
    None,

    /// <summary>The name.</summary>
    Name,

    /// <summary>The title.</summary>
    Title,

    /// <summary>The shortcut of a quick reply.</summary>
    Shortcut,

    /// <summary>The body text.</summary>
    Body,

    /// <summary>The code of a role.</summary>
    Slug,

    /// <summary>The email address.</summary>
    Email,

    /// <summary>The password, or the new one.</summary>
    Password,

    /// <summary>The password typed a second time.</summary>
    Repeat,

    /// <summary>The start time.</summary>
    Start,

    /// <summary>The end time.</summary>
    End,

    /// <summary>The host of a proxy.</summary>
    Host,

    /// <summary>The port of a proxy.</summary>
    Port,

    /// <summary>The credentials of a proxy.</summary>
    Credentials,

    /// <summary>What a customer needs.</summary>
    Need,

    /// <summary>An amount of money.</summary>
    Amount,

    /// <summary>Why a deal was lost.</summary>
    Reason,

    /// <summary>When a task is due.</summary>
    Due,

    /// <summary>The note of a task.</summary>
    Note,

    /// <summary>The birthday.</summary>
    Birthday,

    /// <summary>The phone number.</summary>
    Phone,

    /// <summary>The most unanswered conversations an agent may hold.</summary>
    MaxUnreplied,

    /// <summary>The weight of an agent.</summary>
    Weight,
}
