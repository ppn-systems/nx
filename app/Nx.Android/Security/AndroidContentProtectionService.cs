// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Android.App;
using Android.Views;
using Nx.UI.Core.Platform;
using Nx.UI.Core.Platform.Abstractions;

namespace Nx.Android.Security;

/// <summary>
/// Android capture protection through <c>WindowManagerFlags.Secure</c> (<c>FLAG_SECURE</c>): the OS blocks screenshots and screen
/// recording of the window. Note the same flag also blanks the Recents thumbnail and non-secure displays (casting, some screen mirrors).
/// </summary>
public sealed class AndroidContentProtectionService : IContentProtectionService
{
    private readonly Activity _activity;

    /// <summary>Creates the service over the hosting activity.</summary>
    public AndroidContentProtectionService(Activity activity)
    {
        System.ArgumentNullException.ThrowIfNull(activity);
        _activity = activity;
    }

    /// <inheritdoc />
    public ContentProtectionLevel Level => ContentProtectionLevel.Enforced;

    /// <inheritdoc />
    public void SetProtected(bool isProtected, string coverText)
        => _activity.RunOnUiThread(() =>
        {
            if (isProtected)
            {
                _activity.Window?.SetFlags(WindowManagerFlags.Secure, WindowManagerFlags.Secure);
            }
            else
            {
                _activity.Window?.ClearFlags(WindowManagerFlags.Secure);
            }
        });
}
