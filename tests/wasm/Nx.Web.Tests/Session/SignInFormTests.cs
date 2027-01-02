// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Sessions;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Identity.Sessions;
using Nx.Web.Layout;
using Nx.Web.ViewModels.Configuration;
using Nx.Web.ViewModels.Screens;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests.Session;

/// <summary>The sign-in family: one text for a refused sign-in, where an error stands and where the focus goes.</summary>
public sealed class SignInFormTests : IAsyncLifetime, IAsyncDisposable
{
    private readonly ISocketSession _client = FakeSocketSessionFactory.NewSession();
    private readonly RecordingJs _js = new();
    private AdminSession? _admin;
    private ServiceProvider? _provider;

    public Task InitializeAsync() => Task.CompletedTask;

    async Task IAsyncLifetime.DisposeAsync() => await this.DisposeAsync().ConfigureAwait(false);

    public async ValueTask DisposeAsync()
    {
        await this._client.DisposeAsync().ConfigureAwait(false);
        if (this._provider is not null)
        {
            await this._provider.DisposeAsync().ConfigureAwait(false);
        }

        if (this._admin is not null)
        {
            await this._admin.DisposeAsync().ConfigureAwait(false);
        }
    }

    private async Task<AdminSession> StartAsync(OpStatus status, IdentityAuthFailure failure, bool mustChange = false)
    {
        _ = this._client.DeviceSessions.SignInWithPasswordAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new SignInWithPasswordOutcome(
                status, failure, "nxs_signin", Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), "Owner", ["*"], mustChange, string.Empty)));
        FakeSocketSessionFactory factory = new();
        factory.Enqueue(this._client);
        ServerOptions options = new() { WebSocketUrl = "wss://nx.example.com/ws/", PublicKeyHex = new string('a', 64), OrganizationSlug = "acme" };
        this._admin = new AdminSession(
            options, "admin.example.com", factory, new InMemoryVault(), new RecordingLock(), new FakeTimeProvider(), InMemoryServerKeyStore.ConfiguredTrust(options));
        await this._admin.StartAsync().ConfigureAwait(true);
        return this._admin;
    }

    private DomRenderer Page(AdminSession admin)
    {
        ServiceCollection services = PortalPageHarness.Services(admin, TimeProvider.System, new FixedNavigation(), this._js);
        _ = services.AddSingleton(new Nx.Web.Services.PortalBrand());
        this._provider = services.BuildServiceProvider();
        return new DomRenderer(this._provider, this._js);
    }

    private static async Task TypeAsync(DomRenderer page, string id, string text)
        => await page.RaiseAsync(await page.ByIdAsync(id).ConfigureAwait(true), "oninput", new ChangeEventArgs { Value = text }).ConfigureAwait(true);

    private static async Task SubmitAsync(DomRenderer page)
        => await page.RaiseAsync((await page.FindAsync(static n => n.Tag == "form").ConfigureAwait(true))!, "onsubmit", EventArgs.Empty).ConfigureAwait(true);

    [Fact]
    public async Task WrongOrganizationEmailOrPassword_IsOneText_ThatNamesNone()
    {
        AdminSession admin = await this.StartAsync(OpStatus.Unauthorized, IdentityAuthFailure.InvalidCredentials).ConfigureAwait(true);
        LoginScreen screen = new(admin) { Email = "an@example.test", Password = "wrong" };

        _ = await screen.SubmitAsync().ConfigureAwait(true);

        Assert.Equal("Login_Error_SignIn", screen.ErrorKey);
    }

    [Fact]
    public async Task RefusedSignIn_GivesTheFocusBackToThePassword_WhichCanBeShown()
    {
        AdminSession admin = await this.StartAsync(OpStatus.Unauthorized, IdentityAuthFailure.InvalidCredentials).ConfigureAwait(true);
        using DomRenderer page = this.Page(admin);
        await page.ShowAsync<LoginForm>().ConfigureAwait(true);
        DomNode first = await page.ByIdAsync("login-password").ConfigureAwait(true);
        Assert.Equal("password", first.Attribute("type"));

        // The button is named by what a press does now, and so is its name for a screen reader.
        Assert.Equal("Login_ShowPassword", (await page.ByIdAsync("login-reveal").ConfigureAwait(true)).Attribute("aria-label"));
        await page.ClickAsync(await page.ByIdAsync("login-reveal").ConfigureAwait(true)).ConfigureAwait(true);
        Assert.Equal("Login_HidePassword", (await page.ByIdAsync("login-reveal").ConfigureAwait(true)).Attribute("aria-label"));
        Assert.Equal("text", (await page.ByIdAsync("login-password").ConfigureAwait(true)).Attribute("type"));

        await TypeAsync(page, "login-email", "an@example.test").ConfigureAwait(true);
        await TypeAsync(page, "login-password", "wrong").ConfigureAwait(true);
        await SubmitAsync(page).ConfigureAwait(true);

        DomNode password = await page.ByIdAsync("login-password").ConfigureAwait(true);
        Assert.Equal("password", password.Attribute("type"));
        Assert.Equal(first.ReferenceId, Assert.Single(this._js.Focused));
    }

    [Fact]
    public async Task NewPasswordsThatDiffer_SaySoUnderTheRepeatedOne_WhichTakesTheFocus()
    {
        AdminSession admin = await this.StartAsync(OpStatus.Ok, IdentityAuthFailure.None, mustChange: true).ConfigureAwait(true);
        _ = await admin.SignInAsync("acme", "o@acme.vn", "temp", remember: false).ConfigureAwait(true);
        using DomRenderer page = this.Page(admin);
        await page.ShowAsync<ChangePasswordForm>().ConfigureAwait(true);

        await TypeAsync(page, "cp-current", "temp").ConfigureAwait(true);
        await TypeAsync(page, "cp-new", "one-password").ConfigureAwait(true);
        await TypeAsync(page, "cp-confirm", "another").ConfigureAwait(true);
        await SubmitAsync(page).ConfigureAwait(true);

        Assert.Equal("true", (await page.ByIdAsync("cp-confirm").ConfigureAwait(true)).Attribute("aria-invalid"));
        Assert.Null((await page.ByIdAsync("cp-new").ConfigureAwait(true)).Attribute("aria-invalid"));
        _ = await page.ByIdAsync("cp-confirm-error").ConfigureAwait(true);
        Assert.Contains("nxField.focusInvalid", this._js.Called);
    }
}
