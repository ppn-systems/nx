// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Android.App;
using Android.OS;
using Android.Runtime;
using Avalonia;
using Avalonia.Android;
using Nx.Android.Files;
using Nx.Android.Push;
using Nx.Android.Security;
using Nx.Shell;
using Nx.Shell.Platform;
using Nx.Shell.Platform.Protection;

namespace Nx.Android;

/// <summary>
/// Android application class that boots the Avalonia <see cref="ShellApplication"/>.
/// </summary>
[Application]
public sealed class AndroidApplication : AvaloniaAndroidApplication<ShellApplication>
{
    /// <summary>Initializes a new <see cref="AndroidApplication"/>; invoked by the Android runtime.</summary>
    public AndroidApplication(IntPtr javaReference, JniHandleOwnership transfer)
        : base(javaReference, transfer)
    {
    }

    /// <inheritdoc />
    public override void OnCreate()
    {
        base.OnCreate();

        // Every process start, a push included: not only an activity finishes a sign-out made offline.
        AndroidFcmTokenSource.ResumePendingDiscard(this);
    }

    /// <inheritdoc />
    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder)
    {
        // The Keystore protector must be set before the shell builds the session vault and the database key store.
        SecretProtectorHost.Protector = new AndroidKeystoreSecretProtector();
        // Received files are opened and saved the Android way; also set before the shell starts.
        PhoneFileHandoffHost.Handoff = new AndroidFileHandoff(this, static () => MainActivity.Resumed);
        // The session list names the phone by maker and model, never by a name its owner typed.
        PhoneDeviceNameHost.Name = PhoneDeviceName.ForAndroid(Build.Manufacturer, Build.Model);
        return base.CustomizeAppBuilder(builder).WithInterFont();
    }
}
