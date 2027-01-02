// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;

namespace Nx.Web.ViewModels.Screens.StaffRecords;

/// <summary>The form that gives a person who has no account a sign-in; in memory only.</summary>
public sealed class GiveSignInForm
{
    /// <summary>Gets or sets the name in the application.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets the e-mail the person signs in with.</summary>
    public string Email { get; set; } = string.Empty;

    /// <summary>Gets or sets the password; never trimmed, and emptied before it is sent.</summary>
    public string Password { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether the person must change the password.</summary>
    public bool MustChangePassword { get; set; } = true;

    /// <summary>Gets the chosen roles.</summary>
    public HashSet<string> RoleSlugs { get; } = new(StringComparer.Ordinal) { "member" };

    /// <summary>Gets a value indicating whether the question about a person who has left waits for an answer.</summary>
    public bool IsConfirmingLeft { get; internal set; }

    /// <summary>Gets the localization key of why the last send was refused, or null.</summary>
    public string? ErrorKey
    {
        get;
        internal set
        {
            field = value;
            this.FieldInError = FormField.None;
        }
    }

    /// <summary>Gets the field <see cref="ErrorKey"/> is about.</summary>
    public FormField FieldInError { get; internal set; }

    /// <summary>Gets the length the last refused password needed, or <c>0</c>.</summary>
    public int MinPasswordLength { get; internal set; }
}
