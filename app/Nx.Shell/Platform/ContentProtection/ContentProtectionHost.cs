// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using Nx.UI.Core.Platform;
using Nx.UI.Core.Platform.Abstractions;

namespace Nx.Shell.Platform.ContentProtection;

/// <summary>
/// Process-wide hook where a platform head (Android, iOS) installs its <see cref="IContentProtectionService"/> before the shell
/// starts. Remembers the desired state so a service installed late (or re-created with an activity) is brought up to date.
/// </summary>
public static class ContentProtectionHost
{
    private static readonly Lock s_gate = new();
    private static IContentProtectionService s_service = new UnsupportedContentProtectionService();
    private static bool s_isProtected;
    private static string s_coverText = string.Empty;

    /// <summary>Installed service; defaults to a no-op <see cref="ContentProtectionLevel.Unsupported"/> service. Assigning re-applies the stored desired state.</summary>
    public static IContentProtectionService Service
    {
        get
        {
            lock (s_gate)
            {
                return s_service;
            }
        }

        set
        {
            ArgumentNullException.ThrowIfNull(value);
            bool isProtected;
            string coverText;
            lock (s_gate)
            {
                s_service = value;
                isProtected = s_isProtected;
                coverText = s_coverText;
            }

            value.SetProtected(isProtected, coverText);
        }
    }

    /// <summary>True once a head or the desktop shell installed a real (non no-op) service.</summary>
    public static bool IsInstalled => Service is not UnsupportedContentProtectionService;

    /// <summary>Stores the desired protection state and forwards it to the installed service.</summary>
    public static void Apply(bool isProtected, string coverText)
    {
        ArgumentNullException.ThrowIfNull(coverText);
        IContentProtectionService service;
        lock (s_gate)
        {
            s_isProtected = isProtected;
            s_coverText = coverText;
            service = s_service;
        }

        service.SetProtected(isProtected, coverText);
    }

    /// <summary>Re-forwards the stored desired state, e.g. once the native window handle exists after first show.</summary>
    public static void Reapply()
    {
        bool isProtected;
        string coverText;
        IContentProtectionService service;
        lock (s_gate)
        {
            isProtected = s_isProtected;
            coverText = s_coverText;
            service = s_service;
        }

        service.SetProtected(isProtected, coverText);
    }

    private sealed class UnsupportedContentProtectionService : IContentProtectionService
    {
        public ContentProtectionLevel Level => ContentProtectionLevel.Unsupported;

        public void SetProtected(bool isProtected, string coverText)
        {
        }
    }
}
