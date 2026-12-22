// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using CoreGraphics;
using Foundation;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;
using UIKit;

namespace Nx.iOS.Security;

/// <summary>
/// iOS best-effort capture protection. iOS has NO public API to block screenshots, and a screenshot cannot even be pre-empted.
/// While a protected room is open and the screen is being recorded, mirrored or AirPlayed (<c>UIScreen.Captured</c>), an opaque
/// cover with <c>coverText</c> hides the key window. Reported as <see cref="ContentProtectionLevel.Partial"/>.
/// </summary>
public sealed class IosContentProtectionService : IContentProtectionService
{
    private const nint CoverTag = 0x4E58;

    private readonly object _gate = new();
    private bool _desired;
    private string _coverText = string.Empty;
    private bool _observing;

    /// <summary>Process-wide instance installed by <see cref="AppDelegate"/>.</summary>
    public static IosContentProtectionService Instance { get; } = new();

    /// <inheritdoc />
    public ContentProtectionLevel Level => ContentProtectionLevel.Partial;

    /// <inheritdoc />
    public void SetProtected(bool isProtected, string coverText)
    {
        lock (_gate)
        {
            _desired = isProtected;
            _coverText = coverText ?? string.Empty;
        }

        NSRunLoop.Main.BeginInvokeOnMainThread(this.Refresh);
    }

    private void Refresh()
    {
        this.EnsureObserving();
        bool desired;
        string text;
        lock (_gate)
        {
            desired = _desired;
            text = _coverText;
        }

        UIWindow? window = FindKeyWindow();
        if (window is null)
        {
            return;
        }

        UIView? existing = window.ViewWithTag(CoverTag);
        if (desired && window.Screen.Captured)
        {
            if (existing is not null)
            {
                return;
            }

            UIView cover = new(window.Bounds)
            {
                Tag = CoverTag,
                BackgroundColor = UIColor.Black,
                AutoresizingMask = UIViewAutoresizing.FlexibleWidth | UIViewAutoresizing.FlexibleHeight,
            };
            UILabel label = new(cover.Bounds)
            {
                Text = text,
                TextColor = UIColor.White,
                TextAlignment = UITextAlignment.Center,
                Lines = 0,
                AutoresizingMask = UIViewAutoresizing.FlexibleWidth | UIViewAutoresizing.FlexibleHeight,
            };
            cover.AddSubview(label);
            window.AddSubview(cover);
            return;
        }

        existing?.RemoveFromSuperview();
    }

    private void EnsureObserving()
    {
        if (_observing)
        {
            return;
        }

        _observing = true;
        _ = NSNotificationCenter.DefaultCenter.AddObserver(
            UIScreen.CapturedDidChangeNotification,
            _ => NSRunLoop.Main.BeginInvokeOnMainThread(this.Refresh));
    }

    private static UIWindow? FindKeyWindow()
    {
        foreach (UIScene scene in UIApplication.SharedApplication.ConnectedScenes)
        {
            if (scene is not UIWindowScene windowScene)
            {
                continue;
            }

            foreach (UIWindow window in windowScene.Windows)
            {
                if (window.IsKeyWindow)
                {
                    return window;
                }
            }
        }

        return null;
    }
}
