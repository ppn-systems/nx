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
using Nx.Android.Updates;
using Nx.Shell;
using Nx.Shell.Platform;
using Nx.Shell.Platform.Files;
using Nx.Shell.Platform.Protection;
using Nx.Shell.Push;
using Nx.Shell.Updates;
using Nx.UI.Core.Branding;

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
    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder)
    {
        // Runs in every process start, before the shell, which restores the sessions: a push or a token rotation starts
        // a process without an activity. The source also finishes a sign-out made offline.
        PushRegistrationHost.AppId = this.PackageName ?? ClientBrand.ApplicationId;
        PushRegistrationHost.TokenSource = new AndroidFcmTokenSource(this);
        MessagingService.EnsureChannel(this);

        // The Keystore protector must be set before the shell builds the session vault and the database key store.
        SecretProtectorHost.Protector = new AndroidKeystoreSecretProtector();
        // Received files are opened and saved the Android way; also set before the shell starts.
        PhoneFileHandoffHost.Handoff = new AndroidFileHandoff(this, static () => MainActivity.Resumed);
        // The session list names the phone by maker and model, never by a name its owner typed.
        PhoneDeviceNameHost.Name = PhoneDeviceName.ForAndroid(Build.Manufacturer, Build.Model);
        AppUpdateHost.Service = new AndroidAppUpdateService(this);
        return base.CustomizeAppBuilder(builder).WithInterFont();
    }
}
