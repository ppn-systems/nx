// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using Nx.Web.Services;
using Nx.Web.ViewModels.Abstractions;
using Nx.Web.ViewModels.Configuration;
using Nx.Web.ViewModels.Screens;
using Nx.Web.ViewModels.Screens.Crm;
using Nx.Web.ViewModels.Screens.FileLibrary;
using Nx.Web.ViewModels.Screens.Omnichannel;
using Nx.Web.ViewModels.Screens.People;
using Nx.Web.ViewModels.Screens.StaffRecords;
using Nx.Web.ViewModels.Session;

namespace Nx.Web;

internal static class Program
{
    private const string MissingKeyWarning = "Server:PublicKeyHex is not configured; the server key will be confirmed by the user (TOFU). Pin the key in configuration for production.";

    private static async Task Main(string[] args)
    {
        WebAssemblyHostBuilder builder = WebAssemblyHostBuilder.CreateDefault(args);
        builder.RootComponents.Add<App>("#app");

        WebAssemblyHostConfiguration configuration = builder.Configuration;
        ServerOptions server = new()
        {
            WebSocketUrl = configuration["Server:WebSocketUrl"] ?? string.Empty,
            PublicKeyHex = configuration["Server:PublicKeyHex"] ?? string.Empty,
            OrganizationSlug = configuration["Server:OrganizationSlug"] ?? string.Empty,
            IsUnavailable = string.Equals(configuration["Server:Unavailable"], "true", StringComparison.Ordinal),
        };

        BuildInfo build = new();
        PortalBrand portalBrand = new();
        _ = builder.Services.AddSingleton(server);
        _ = builder.Services.AddSingleton(new StorageOptions
        {
            Origin = configuration["Storage:Origin"] ?? string.Empty,
            IsUnavailable = server.IsUnavailable,
        });
        _ = builder.Services.AddScoped<IFileTransfer>(static sp => new BrowserFileTransfer(sp.GetRequiredService<IJSRuntime>(), sp.GetRequiredService<StorageOptions>()));
        _ = builder.Services.AddSingleton(build);
        _ = builder.Services.AddSingleton(portalBrand);
        _ = builder.Services.AddSingleton(TimeProvider.System);
        _ = builder.Services.AddLocalization(static options => options.ResourcesPath = "Resources");
        _ = builder.Services.AddSingleton<IStringLocalizer<Strings>>(static sp => new BrandedStringLocalizer(
            sp.GetRequiredService<IStringLocalizerFactory>().Create(typeof(Strings)),
            sp.GetRequiredService<PortalBrand>()));
        _ = builder.Services.AddSingleton<IServerChoiceStore>(static sp => new BrowserServerChoiceStore(sp.GetRequiredService<IJSRuntime>()));
        _ = builder.Services.AddSingleton(static sp => new ServerSelection(
            sp.GetRequiredService<ServerOptions>(),
            sp.GetRequiredService<IServerChoiceStore>(),
            new Uri(sp.GetRequiredService<NavigationManager>().BaseUri).Host));
        _ = builder.Services.AddSingleton<ISessionVault>(static sp => new BrowserSessionVault(sp.GetRequiredService<IJSRuntime>(), sp.GetRequiredService<ServerSelection>()));
        _ = builder.Services.AddSingleton<ICrossTabLock>(static sp => new BrowserCrossTabLock(sp.GetRequiredService<IJSRuntime>()));
        _ = builder.Services.AddSingleton<IServerKeyStore>(static sp => new BrowserServerKeyStore(sp.GetRequiredService<IJSRuntime>()));
        _ = builder.Services.AddSingleton<IServerKeyProbe>(static sp => new BrowserServerKeyProbe(sp.GetRequiredService<BuildInfo>()));
        _ = builder.Services.AddSingleton(static sp => new ServerTrust(
            sp.GetRequiredService<ServerOptions>(),
            sp.GetRequiredService<ServerSelection>(),
            sp.GetRequiredService<IServerKeyStore>(),
            sp.GetRequiredService<IServerKeyProbe>(),
            sp.GetRequiredService<TimeProvider>()));
        _ = builder.Services.AddSingleton<ISocketSessionFactory>(static sp => new SocketSessionFactory(sp.GetRequiredService<ServerSelection>(), sp.GetRequiredService<ServerTrust>(), sp.GetRequiredService<BuildInfo>()));
        _ = builder.Services.AddSingleton(static sp => new AdminSession(
            sp.GetRequiredService<ServerOptions>(),
            new Uri(sp.GetRequiredService<NavigationManager>().BaseUri).Host,
            sp.GetRequiredService<ISocketSessionFactory>(),
            sp.GetRequiredService<ISessionVault>(),
            sp.GetRequiredService<ICrossTabLock>(),
            sp.GetRequiredService<TimeProvider>(),
            sp.GetRequiredService<ServerTrust>()));
        _ = builder.Services.AddSingleton(static sp =>
        {
            AdminSession session = sp.GetRequiredService<AdminSession>();
            return new ChannelAccountsScreen(() => session.ChannelAccounts, session.Can, sp.GetRequiredService<TimeProvider>(), () => session.ChannelOperations);
        });
        _ = builder.Services.AddSingleton(static sp => PageFolds.For(sp.GetRequiredService<AdminSession>()));
        _ = builder.Services.AddSingleton(static sp => StaffReminderWatch.For(sp.GetRequiredService<AdminSession>(), sp.GetRequiredService<TimeProvider>()));
        _ = builder.Services.AddSingleton<CrmViewState>();
        _ = builder.Services.AddSingleton<IPortraitScript>(static sp => new BrowserPortraits(sp.GetRequiredService<IJSRuntime>(), sp.GetRequiredService<StorageOptions>()));
        _ = builder.Services.AddSingleton(static sp =>
        {
            AdminSession session = sp.GetRequiredService<AdminSession>();
            ServerSelection selection = sp.GetRequiredService<ServerSelection>();
            PortraitLoader portraits = new(
                sp.GetRequiredService<IPortraitScript>(),
                () => session.Members,
                () => session.Storage,
                sp.GetRequiredService<StorageOptions>(),
                sp.GetRequiredService<TimeProvider>(),
                () => new PortraitContext(session.State == AdminState.SignedIn, session.IsOffline, session.MemberId, selection.HostKey));
            session.Changed += portraits.Follow;
            return portraits;
        });
        _ = builder.Services.AddSingleton<ILibraryScript>(static sp => new BrowserLibrary(sp.GetRequiredService<IJSRuntime>(), sp.GetRequiredService<StorageOptions>()));
        _ = builder.Services.AddSingleton(static sp =>
        {
            AdminSession session = sp.GetRequiredService<AdminSession>();
            ServerSelection selection = sp.GetRequiredService<ServerSelection>();
            LibraryTileLoader tiles = new(
                sp.GetRequiredService<ILibraryScript>(),
                () => session.Library,
                sp.GetRequiredService<StorageOptions>(),
                sp.GetRequiredService<TimeProvider>(),
                () => new PortraitContext(session.State == AdminState.SignedIn, session.IsOffline, session.MemberId, selection.HostKey));
            session.Changed += tiles.Follow;
            return tiles;
        });
        _ = builder.Services.AddSingleton(static sp => new UpdateBridge(sp.GetRequiredService<IJSRuntime>(), sp.GetRequiredService<AdminSession>()));
        _ = builder.Services.AddScoped(static sp => new ToastService(sp.GetRequiredService<TimeProvider>()));
        _ = builder.Services.AddScoped(static sp => new FileSaver(sp.GetRequiredService<IJSRuntime>()));

        WebAssemblyHost host = builder.Build();

        if (!server.HasConfiguredKey && string.IsNullOrWhiteSpace(server.PublicKeyHex))
        {
            host.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Nx.Web").LogWarning("{Message}", MissingKeyWarning);
        }

        IJSRuntime js = host.Services.GetRequiredService<IJSRuntime>();
        try
        {
            await StartAsync(host, js, build, portalBrand).ConfigureAwait(false);
        }
        catch
        {
            // Blazor has started and the start threw: the splash would say "starting" for good.
            await js.InvokeVoidAsync("nxBoot.fail").ConfigureAwait(false);
            throw;
        }
    }

    private static async Task StartAsync(WebAssemblyHost host, IJSRuntime js, BuildInfo build, PortalBrand portalBrand)
    {
        build.Id = await js.InvokeAsync<string>("nxUpdate.build").ConfigureAwait(false);
        string brandDomain = await js.InvokeAsync<string>("nxBrand.domain").ConfigureAwait(false);
        if (!string.IsNullOrEmpty(brandDomain))
        {
            string brandName = await js.InvokeAsync<string>("nxBrand.name").ConfigureAwait(false);
            string brandTitleVi = await js.InvokeAsync<string>("nxBrand.title", "vi").ConfigureAwait(false);
            string brandTitleEn = await js.InvokeAsync<string>("nxBrand.title", "en").ConfigureAwait(false);
            string brandLogo = await js.InvokeAsync<string>("nxBrand.logo").ConfigureAwait(false);
            string brandDefaultServer = await js.InvokeAsync<string>("nxBrand.defaultServer").ConfigureAwait(false);
            string brandDefaultOrganization = await js.InvokeAsync<string>("nxBrand.defaultOrganization").ConfigureAwait(false);
            portalBrand.ApplyResolved(
                brandDomain,
                brandName,
                brandTitleVi,
                brandTitleEn,
                brandLogo,
                brandDefaultServer,
                brandDefaultOrganization);
        }

        string language = await js.InvokeAsync<string>("nxSession.getLanguage").ConfigureAwait(false);
        CultureInfo culture = CultureInfo.GetCultureInfo(string.Equals(language, "en", StringComparison.Ordinal) ? "en-US" : "vi-VN");
        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;

        // Construct the bridge eagerly so a wire-version mismatch always reaches update.js.
        _ = host.Services.GetRequiredService<UpdateBridge>();

        await host.RunAsync().ConfigureAwait(false);
    }
}
