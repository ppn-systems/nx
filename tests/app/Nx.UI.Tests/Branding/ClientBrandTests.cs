// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Nx.Releases.Branding;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Storage;
using Nx.UI.Core.Workspace;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Shell;
using Xunit;

namespace Nx.UI.Tests.Branding;

public sealed class ClientBrandTests
{
    [Fact]
    public void DefaultClientBrand_PreservesNxIdentity()
    {
        Assert.Equal("nx", ClientBrand.Slug);
        Assert.True(ClientBrand.IsDefault);
        Assert.Equal("Nx", ClientBrand.DisplayName);
        Assert.Equal("Nx Workspace", ClientBrand.WorkspaceTitle);
        Assert.Equal("com.ppnsys.nx", ClientBrand.ApplicationId);
        Assert.Equal("PPNSystems", ClientBrand.StorageCompany);
        Assert.Equal("Nx", ClientBrand.StorageProduct);
        Assert.Equal("PPNSystems.Nx.cmd", ClientBrand.StartupWindowsFile);
        Assert.Equal("vn.ppnsystems.nx", ClientBrand.StartupMacLabel);
        Assert.Equal("vn.ppnsystems.nx.desktop", ClientBrand.StartupLinuxFile);
        Assert.Equal(string.Empty, ClientBrand.DefaultServerHost);
        Assert.Equal(string.Empty, ClientBrand.DefaultOrganizationSlug);
        Assert.EndsWith(Path.Combine("PPNSystems", "Nx"), ClientStoragePaths.AppDataRootDirectory, StringComparison.Ordinal);
    }

    [Fact]
    public void ApplyBrandName_ReplacesStandaloneNxOnlyWhenCustomBrandIsActive()
    {
        Assert.Equal("Mở Nx", LocalizationService.ApplyBrandName("Mở Nx", "Nx"));
        Assert.Equal("Mở STO", LocalizationService.ApplyBrandName("Mở Nx", "STO"));
        Assert.Equal("STO — có tin chưa đọc", LocalizationService.ApplyBrandName("Nx — có tin chưa đọc", "STO"));
        Assert.Equal("Nxx", LocalizationService.ApplyBrandName("Nxx", "STO"));
    }

    [Fact]
    public async Task ChooseServerViewModel_And_SettingsLoad_HonorBrandDefaultsAndRememberedOverrides()
    {
        FakeUserPreferencesStore prefsStore = new();
        await prefsStore.SaveAsync(new UserPreferences
        {
            RememberLastSignIn = true,
            LastServerHost = "remembered.example.com",
            LastOrganizationSlug = "acme",
            LastEmail = "user@acme.test",
        }).ConfigureAwait(true);

        await using AppShellViewModel shell = FakeWorkspaceShell.Create(
            new FakeSynchronousUIDispatcher(),
            startInWorkspace: false,
            preferencesStore: prefsStore);

        Assert.Equal(ClientBrand.WorkspaceTitle, shell.ChooseServer.BrandWorkspaceTitle);
        Assert.Equal(ClientBrand.DefaultServerHost, shell.ChooseServer.ServerUrlInput);
        Assert.Equal(ClientBrand.DefaultOrganizationSlug, shell.ChooseServer.OrganizationSlugInput);

        await shell.Settings.LoadAsync().ConfigureAwait(true);

        Assert.Equal("remembered.example.com", shell.ChooseServer.ServerUrlInput);
        Assert.Equal("acme", shell.ChooseServer.OrganizationSlugInput);
        Assert.Equal("user@acme.test", shell.ChooseServer.EmailInput);
    }

    [Fact]
    public void EmbeddedBrandResources_ParsesValidPayloadAndRejectsMalformedJson()
    {
        byte[] json = Encoding.UTF8.GetBytes("""
            {
              "slug": "sto",
              "displayName": "STO",
              "workspaceTitle": "STO",
              "assemblyName": "STO",
              "executableFileName": "STO.exe",
              "installerExecutableFileName": "STO-Install.exe",
              "applicationId": "asia.sto.chat",
              "storageCompany": "STO",
              "storageProduct": "Chat",
              "startupWindowsFile": "STO.STO.cmd",
              "startupMacLabel": "asia.sto.chat",
              "startupLinuxFile": "asia.sto.chat.desktop",
              "themeColorHex": "#255d52",
              "tileColorHex": "#ffffff",
              "defaultServerHost": "api.sto.asia",
              "defaultOrganizationSlug": "",
              "releaseBaseUrl": "https://github.com/ppn-systems/nx/releases/latest/download",
              "releasePublicKeySpkiBase64": "",
              "buildVersion": "1.2.3"
            }
            """);

        EmbeddedBrandPayload? parsed = EmbeddedBrandResources.ParsePayload(json);

        Assert.NotNull(parsed);
        Assert.Equal("sto", parsed.Slug);
        Assert.Equal("STO", parsed.DisplayName);
        Assert.Equal("STO.exe", parsed.ExecutableFileName);
        Assert.Equal("STO-Install.exe", parsed.InstallerExecutableFileName);
        Assert.Equal("asia.sto.chat", parsed.ApplicationId);
        Assert.Equal("api.sto.asia", parsed.DefaultServerHost);
        Assert.Equal("1.2.3", parsed.BuildVersion);

        Assert.Null(EmbeddedBrandResources.ParsePayload([]));
        Assert.Null(EmbeddedBrandResources.ParsePayload(Encoding.UTF8.GetBytes("{not-json")));
    }
}
