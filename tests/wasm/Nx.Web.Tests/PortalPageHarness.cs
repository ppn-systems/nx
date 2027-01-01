// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using Nx.Web.Pages.People;
using Nx.Web.ViewModels.Abstractions;
using Nx.Web.ViewModels.Configuration;
using Nx.Web.ViewModels.Screens;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests;

/// <summary>What a test that shows a portal page needs before the page: a signed-in session and the portal's own services.</summary>
internal static class PortalPageHarness
{
    /// <summary>A session restored from a stored token, on the connection the factory has queued. The caller disposes it.</summary>
    public static async Task<AdminSession> SignInAsync(ISocketSessionFactory factory, Guid member, TimeProvider time, InMemoryVault? vault = null)
    {
        vault ??= new InMemoryVault();
        vault.Local = new VaultEntry("nxs_stored", "acme", member.ToString(), "Owner");
        ServerOptions options = new() { WebSocketUrl = "wss://nx.example.com/ws/", PublicKeyHex = new string('a', 64), OrganizationSlug = "acme" };
        AdminSession admin = new(options, "admin.example.com", factory, vault, new RecordingLock(), time, InMemoryServerKeyStore.ConfiguredTrust(options));
        await admin.StartAsync().ConfigureAwait(true);
        Assert.Equal(AdminState.SignedIn, admin.State);
        return admin;
    }

    /// <summary>The services every page asks for; a test adds its own to these.</summary>
    public static ServiceCollection Services(AdminSession admin, TimeProvider time, NavigationManager navigation, IJSRuntime js, string resources = "")
    {
        Assembly portal = typeof(Members).Assembly;
        ServiceCollection services = new();
        _ = services.AddLogging();
        _ = services.AddLocalization(options => options.ResourcesPath = resources);
        _ = services.AddSingleton(admin);
        _ = services.AddSingleton(time);
        _ = services.AddSingleton(js);
        _ = services.AddSingleton(navigation);
        _ = services.AddSingleton(new PageFolds());
        // The page's browser services are internal to the portal; the container can still build them.
        _ = services.AddSingleton(portal.GetType("Nx.Web.Services.UpdateBridge", throwOnError: true)!);
        _ = services.AddSingleton(portal.GetType("Nx.Web.Services.ToastService", throwOnError: true)!);
        return services;
    }

    public static Task UntilAsync(Func<bool> condition) => UntilAsync(() => Task.FromResult(condition()));

    public static async Task UntilAsync(Func<Task<bool>> condition)
    {
        Stopwatch watch = Stopwatch.StartNew();
        while (!await condition().ConfigureAwait(true))
        {
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), "timed out");
            await Task.Delay(1).ConfigureAwait(true);
        }
    }
}

/// <summary>A portal address that stays where it is, whatever a page asks of it.</summary>
internal sealed class FixedNavigation : NavigationManager
{
    public FixedNavigation(string page = "") => this.Initialize("https://admin.example.com/", "https://admin.example.com/" + page);

    // Asks the registered handlers, as a followed link does; false when one of them keeps the page.
    public Task<bool> LeaveAsync() => this.NotifyLocationChangingAsync("https://admin.example.com/rooms", null, false).AsTask();

    protected override void NavigateToCore(string uri, NavigationOptions options)
    {
    }

    protected override void SetNavigationLockState(bool value)
    {
    }
}

/// <summary>The browser a page calls: it keeps what the page reported as busy and what it focused.</summary>
internal sealed class RecordingJs : IJSRuntime
{
    public List<(string Key, bool Busy)> Reports { get; } = [];

    public List<string> Focused { get; } = [];

    public List<string> Called { get; } = [];

    public bool Busy(string key) => this.Reports.FindLast(r => r.Key == key) is { Key: not null } report
        ? report.Busy
        : throw new KeyNotFoundException(key);

    public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args)
    {
        this.Called.Add(identifier);
        if (identifier == "nxUpdate.setBusy")
        {
            this.Reports.Add(((string)args![0]!, (bool)args[1]!));
        }

        if (identifier.EndsWith(".focus", StringComparison.Ordinal))
        {
            this.Focused.Add(((ElementReference)args![0]!).Id);
        }

        return ValueTask.FromResult<TValue>(default!);
    }

    public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args)
        => this.InvokeAsync<TValue>(identifier, args);
}
