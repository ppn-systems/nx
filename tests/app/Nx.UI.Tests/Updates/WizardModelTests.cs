// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Nx.Install.Abstractions;
using Nx.Install.Domain;
using Nx.Install.Presentation;
using Nx.UI.Core.Updates;
using Xunit;

namespace Nx.UI.Tests.Updates;

/// <summary>The window driven by keys, with the installer behind it played by the test.</summary>
public sealed class WizardModelTests : IWizardActions
{
    private readonly Channel<Action> _posted = Channel.CreateUnbounded<Action>();
    private readonly List<InstallCommand> _runs = [];
    private readonly List<bool> _loads = [];
    private readonly List<bool> _deleteData = [];
    private TaskCompletionSource _work = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private IProgress<InstallProgress>? _progress;
    private CancellationToken _token;
    private Exception? _catalogFails;
    private string? _installed;
    private int _launched;
    private int _terms;
    private int _closed;
    private int _menu = -1;
    private bool? _storedLanguage;
    private readonly List<bool> _keptLanguages = [];

    private readonly IReadOnlyList<ReleasePackage> _releases =
    [
        Release("2.0.0-rc.1", prerelease: true),
        Release("1.5.0"),
        Release("1.4.0"),
    ];

    [Theory]
    [InlineData(true, "Khi cài đặt, bạn đồng ý với ", "Điều khoản sử dụng.")]
    [InlineData(false, "By installing you agree to the ", "Terms of use.")]
    public async Task Options_SayThatInstallingAgreesToTheTerms(bool vietnamese, string before, string link)
    {
        WizardModel model = await this.OpenAsync(vietnamese).ConfigureAwait(true);
        model.KeyDown(SetupKey.Enter);

        WizardControl terms = Control(model, WizardModel.Terms);

        Assert.Equal((ControlKind.Link, before, link), (terms.Kind, terms.Prefix, terms.Text));
    }

    [Fact]
    public async Task Subtitles_NameTheVersionOrNothing_AndTheChosenLanguageIsKept()
    {
        WizardModel model = await this.OpenAsync(vietnamese: false).ConfigureAwait(true);
        model.KeyDown(SetupKey.Enter);
        model.KeyDown(SetupKey.Enter);

        Assert.Equal("Version 1.5.0", model.Subtitle);
        await this.StartedAsync(model).ConfigureAwait(true);
        Assert.Empty(_keptLanguages);
        _work.SetResult();
        await this.UntilAsync(() => model.Step == SetupStep.Finish).ConfigureAwait(true);

        Assert.Empty(model.Subtitle);
        Assert.Equal([false], _keptLanguages);
    }

    [Theory]
    [InlineData(true, false, "Gỡ ", "Phiên bản 1.4.0")]
    [InlineData(false, true, "Uninstall ", "Version 1.4.0")]
    [InlineData(null, true, "Gỡ ", "Phiên bản 1.4.0")]
    [InlineData(null, false, "Uninstall ", "Version 1.4.0")]
    public async Task Uninstall_SpeaksTheKeptLanguage_ElseTheOneOfWindows(bool? kept, bool windows, string title, string subtitle)
    {
        _storedLanguage = kept;
        _installed = "v1.4.0";

        WizardModel model = await this.OpenAsync(new InstallCommand(InstallOperation.Uninstall), windows).ConfigureAwait(true);

        Assert.StartsWith(title, model.Title, StringComparison.Ordinal);
        Assert.Equal(subtitle, model.Subtitle);
    }

    [Fact]
    public async Task NewSetup_FollowsWindows_WhateverWasKept()
    {
        _storedLanguage = false;

        WizardModel model = await this.OpenAsync(vietnamese: true).ConfigureAwait(true);

        Assert.True(Control(model, WizardModel.Vietnamese).Checked);
    }

    [Theory]
    [InlineData(InstallStage.RemovingEarlier)]
    [InlineData(InstallStage.Placing)]
    public async Task Installing_PastThePointOfCancelling_TakesNoCancel(InstallStage stage)
    {
        WizardModel model = await this.OpenAsync().ConfigureAwait(true);
        model.KeyDown(SetupKey.Enter);
        model.KeyDown(SetupKey.Enter);
        await this.StartedAsync(model).ConfigureAwait(true);
        model.Activate(WizardModel.Cancel);
        Assert.Contains(model.Controls, static c => c is { Id: WizardModel.Primary, Danger: true });

        _progress!.Report(new InstallProgress(stage, 0.9));
        await this.UntilAsync(() => model.Controls.Any(static c => c is { Id: WizardModel.Cancel, Enabled: false })).ConfigureAwait(true);

        // The question is gone, and neither Escape nor the cross brings it back.
        model.KeyDown(SetupKey.Escape);
        model.RequestClose();
        Assert.DoesNotContain(model.Controls, static c => c.Id == WizardModel.Primary);
        Assert.False(_token.IsCancellationRequested);
    }

    [Fact]
    public async Task Keyboard_WalksFromLanguageToFinishAndOpensTheApp()
    {
        WizardModel model = await this.OpenAsync().ConfigureAwait(true);
        Assert.Equal(SetupStep.Language, model.Step);
        Assert.True(Control(model, WizardModel.Vietnamese).Checked);

        model.KeyDown(SetupKey.Enter);
        Assert.Equal(SetupStep.Options, model.Step);
        Assert.Equal(WizardModel.Primary, model.FocusedId);
        Assert.StartsWith("1.5.0", Control(model, WizardModel.Releases).Text, StringComparison.Ordinal);
        Assert.Contains(model.Controls, static c => c.Text.Contains("folder-of-the-app", StringComparison.Ordinal));

        model.KeyDown(SetupKey.Enter);
        Assert.Equal(SetupStep.Installing, model.Step);
        await this.StartedAsync(model).ConfigureAwait(true);
        _work.SetResult();
        await this.UntilAsync(() => model.Step == SetupStep.Finish).ConfigureAwait(true);

        InstallCommand run = Assert.Single(_runs);
        Assert.Equal(new InstallCommand(InstallOperation.Install) { TargetVersion = "1.5.0" }, run);
        Assert.True(Control(model, WizardModel.Open).Checked);
        model.KeyDown(SetupKey.Enter);
        Assert.Equal((1, 1), (_launched, _closed));
    }

    [Fact]
    public async Task Finish_WithTheBoxCleared_OpensNothing()
    {
        WizardModel model = await this.OpenAsync().ConfigureAwait(true);
        model.Activate(WizardModel.Primary);
        model.Activate(WizardModel.Primary);
        _work.SetResult();
        await this.UntilAsync(() => model.Step == SetupStep.Finish).ConfigureAwait(true);

        model.Activate(WizardModel.Open);
        model.Activate(WizardModel.Primary);

        Assert.Equal((0, 1), (_launched, _closed));
    }

    [Fact]
    public async Task Options_ChangeTheVersionTheShortcutsAndTheLanguage()
    {
        WizardModel model = await this.OpenAsync(vietnamese: false).ConfigureAwait(true);
        Assert.True(Control(model, WizardModel.English).Checked);
        model.Activate(WizardModel.Vietnamese);
        Assert.Equal("Tiếp tục", Control(model, WizardModel.Primary).Text);
        model.KeyDown(SetupKey.Down);
        Assert.Equal("Next", Control(model, WizardModel.Primary).Text);

        model.Activate(WizardModel.Primary);
        _menu = 2;
        model.Activate(WizardModel.Releases);
        Assert.StartsWith("1.4.0", Control(model, WizardModel.Releases).Text, StringComparison.Ordinal);
        model.KeyDown(SetupKey.Up);
        Assert.StartsWith("1.5.0", Control(model, WizardModel.Releases).Text, StringComparison.Ordinal);
        model.KeyDown(SetupKey.Down);
        model.Activate(WizardModel.Desktop);
        model.Activate(WizardModel.StartMenu);
        model.Activate(WizardModel.Terms);
        model.Activate(WizardModel.Primary);
        await this.StartedAsync(model).ConfigureAwait(true);

        Assert.Equal(1, _terms);
        Assert.Equal(
            new InstallCommand(InstallOperation.Install) { TargetVersion = "1.4.0", DesktopShortcut = false, StartMenuShortcut = false },
            Assert.Single(_runs));
    }

    [Fact]
    public async Task Versions_AreMarkedAndOnlyAnOlderOneIsWarnedAbout()
    {
        _installed = "1.4.0";
        WizardModel model = await this.OpenAsync().ConfigureAwait(true);
        model.Activate(WizardModel.Primary);
        const string Warning = "Bản cũ có thể không kết nối được máy chủ.";
        Assert.DoesNotContain(model.Controls, static c => c.Text == Warning);

        model.Activate(WizardModel.Releases);
        model.KeyDown(SetupKey.Up);
        Assert.Contains("Thử nghiệm", Control(model, WizardModel.Releases).Text, StringComparison.Ordinal);
        Assert.DoesNotContain(model.Controls, static c => c.Text == Warning);

        _menu = 2;
        model.Activate(WizardModel.Releases);
        Assert.Contains("Đang dùng", Control(model, WizardModel.Releases).Text, StringComparison.Ordinal);
        Assert.Contains(model.Controls, static c => c.Text == Warning);
    }

    [Fact]
    public async Task Reload_AsksTheServerAgainAndAListThatCannotBeReadStopsInstalling()
    {
        _catalogFails = new HttpRequestException("down");
        WizardModel model = await this.OpenAsync().ConfigureAwait(true);
        model.Activate(WizardModel.Primary);
        Assert.False(Control(model, WizardModel.Primary).Enabled);
        Assert.Contains(model.Controls, static c => c.Kind == ControlKind.Warning);

        _catalogFails = null;
        model.Activate(WizardModel.Reload);
        await this.UntilAsync(() => Control(model, WizardModel.Primary).Enabled).ConfigureAwait(true);

        Assert.Equal([false, true], _loads);
        Assert.DoesNotContain(model.Controls, static c => c.Kind == ControlKind.Warning);
    }

    [Fact]
    public async Task Progress_ShowsTheStageThePercentageAndTheTransfer()
    {
        WizardModel model = await this.RunningAsync().ConfigureAwait(true);

        _progress!.Report(new InstallProgress(InstallStage.Downloading, 0.42, 1024 * 1024, 4 * 1024 * 1024, 2 * 1024 * 1024));
        await this.UntilAsync(() => model.Controls.Any(static c => c.Text == "42%")).ConfigureAwait(true);

        Assert.Contains(model.Controls, static c => c.Text == "Đang tải xuống...");
        Assert.Contains(model.Controls, static c => c.Text == "1.0 / 4.0 MB · 2.0 MB/s");
        Assert.Equal(0.42, model.Controls.Single(static c => c.Kind == ControlKind.Progress).Value);
    }

    [Fact]
    public async Task Cancel_AsksFirst()
    {
        WizardModel model = await this.RunningAsync().ConfigureAwait(true);

        model.KeyDown(SetupKey.Escape);
        Assert.Contains(model.Controls, static c => c.Text == "Hủy cài đặt?");
        Assert.Equal(WizardModel.Secondary, model.FocusedId);
        model.KeyDown(SetupKey.Escape);
        Assert.DoesNotContain(model.Controls, static c => c.Text == "Hủy cài đặt?");
        Assert.False(_token.IsCancellationRequested);

        model.Activate(WizardModel.Cancel);
        model.Activate(WizardModel.Primary);
        Assert.True(_token.IsCancellationRequested);
        _work.SetCanceled(_token);
        await this.UntilAsync(() => model.Step == SetupStep.Options).ConfigureAwait(true);
        Assert.Equal(0, _closed);
    }

    [Fact]
    public async Task RefusedPrompt_GoesBackToTheOptionsWithOneSentence()
    {
        WizardModel model = await this.RunningAsync().ConfigureAwait(true);

        _work.SetException(new InstallFailedException(InstallFailure.ElevationRefused));
        await this.UntilAsync(() => model.Step == SetupStep.Options).ConfigureAwait(true);

        Assert.Contains(model.Controls, static c => c.Text == "Bạn đã từ chối quyền quản trị.");
    }

    [Fact]
    public async Task Failure_CanBeTriedAgainOrLeft()
    {
        WizardModel model = await this.RunningAsync().ConfigureAwait(true);
        _work.SetException(new HttpRequestException("down"));
        await this.UntilAsync(() => model.Controls.Any(static c => c.Kind == ControlKind.Warning)).ConfigureAwait(true);
        Assert.Equal((SetupStep.Installing, 1), (model.Step, model.ExitCode));

        _work = new(TaskCreationOptions.RunContinuationsAsynchronously);
        model.KeyDown(SetupKey.Enter);
        await this.UntilAsync(() => _runs.Count == 2).ConfigureAwait(true);
        _work.SetException(new HttpRequestException("down"));
        await this.UntilAsync(() => model.Controls.Any(static c => c.Kind == ControlKind.Warning)).ConfigureAwait(true);
        model.Activate(WizardModel.Secondary);

        Assert.Equal(SetupStep.Options, model.Step);
    }

    [Fact]
    public async Task Update_StartsAtOnceAndClosesWhenDone()
    {
        InstallCommand update = new(InstallOperation.ApplyStaged) { StagedZipPath = "a.zip", TargetVersion = "1.5.0" };
        WizardModel model = await this.OpenAsync(update).ConfigureAwait(true);
        Assert.Equal(SetupStep.Installing, model.Step);
        await this.StartedAsync(model).ConfigureAwait(true);
        Assert.Equal(update, Assert.Single(_runs));

        _work.SetResult();
        await this.UntilAsync(() => _closed == 1).ConfigureAwait(true);

        Assert.Equal((0, 0), (_launched, model.ExitCode));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Update_ThatDidNotHappen_OpensTheAppTheMemberHad(bool cancelled)
    {
        WizardModel model = await this.OpenAsync(new InstallCommand(InstallOperation.ApplyStaged)).ConfigureAwait(true);
        await this.StartedAsync(model).ConfigureAwait(true);

        if (cancelled)
        {
            model.Activate(WizardModel.Cancel);
            model.Activate(WizardModel.Primary);
            _work.SetCanceled(_token);
        }
        else
        {
            _work.SetException(new InstallFailedException(InstallFailure.DidNotStart));
            await this.UntilAsync(() => model.Controls.Any(static c => c.Kind == ControlKind.Warning)).ConfigureAwait(true);
            model.Activate(WizardModel.Secondary);
        }

        await this.UntilAsync(() => _closed == 1).ConfigureAwait(true);
        Assert.Equal(1, _launched);
    }

    [Fact]
    public async Task Uninstall_AsksWithCancelFocusedAndDataKept()
    {
        WizardModel model = await this.OpenAsync(new InstallCommand(InstallOperation.Uninstall)).ConfigureAwait(true);

        Assert.Equal(SetupStep.Confirm, model.Step);
        Assert.False(Control(model, WizardModel.DeleteData).Checked);
        Assert.Equal(WizardModel.Secondary, model.FocusedId);
        model.KeyDown(SetupKey.Enter);
        Assert.Equal(1, _closed);
        Assert.Empty(_runs);
        Assert.Empty(_loads);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Uninstall_DeletesDataOnlyWhenTickedAndCannotBeCancelledHalfway(bool tick)
    {
        WizardModel model = await this.OpenAsync(new InstallCommand(InstallOperation.Uninstall)).ConfigureAwait(true);
        if (tick)
        {
            model.Activate(WizardModel.DeleteData);
        }

        model.Activate(WizardModel.Primary);
        await this.StartedAsync(model).ConfigureAwait(true);
        model.KeyDown(SetupKey.Escape);
        model.RequestClose();
        Assert.Equal((SetupStep.Removing, 0), (model.Step, _closed));
        Assert.DoesNotContain(model.Controls, static c => c.Focusable);

        _work.SetResult();
        await this.UntilAsync(() => model.Step == SetupStep.Removed).ConfigureAwait(true);
        Assert.Equal([tick], _deleteData);
        model.KeyDown(SetupKey.Enter);
        Assert.Equal(1, _closed);
    }

    [Fact]
    public async Task Tab_GoesAroundTheControlsBothWays()
    {
        WizardModel model = await this.OpenAsync().ConfigureAwait(true);
        List<int> focusable = [.. model.Controls.Where(static c => c.Focusable).Select(static c => c.Id)];
        int start = focusable.IndexOf(model.FocusedId);

        model.KeyDown(SetupKey.Tab);
        Assert.Equal(focusable[(start + 1) % focusable.Count], model.FocusedId);
        model.KeyDown(SetupKey.Tab, shift: true);
        model.KeyDown(SetupKey.Tab, shift: true);
        Assert.Equal(focusable[(start + focusable.Count - 1) % focusable.Count], model.FocusedId);
    }

    Task<IReadOnlyList<ReleasePackage>> IWizardActions.LoadReleasesAsync(bool reload, CancellationToken cancellationToken)
    {
        _loads.Add(reload);
        return _catalogFails is null ? Task.FromResult(_releases) : Task.FromException<IReadOnlyList<ReleasePackage>>(_catalogFails);
    }

    string? IWizardActions.InstalledVersion() => _installed;

    Task IWizardActions.RunAsync(InstallCommand command, bool deleteData, IProgress<InstallProgress> progress, CancellationToken cancellationToken)
    {
        _progress = progress;
        _token = cancellationToken;
        _deleteData.Add(deleteData);
        _runs.Add(command);
        return _work.Task;
    }

    bool? IWizardActions.StoredLanguageIsVietnamese() => _storedLanguage;

    void IWizardActions.StoreLanguage(bool vietnamese) => _keptLanguages.Add(vietnamese);

    void IWizardActions.Launch() => _launched++;

    void IWizardActions.ShowTerms() => _terms++;

    int IWizardActions.ChooseFromMenu(IReadOnlyList<string> items, int selected, Box anchor) => _menu;

    private static ReleasePackage Release(string version, bool prerelease = false) =>
        new(version, "stable", prerelease, string.Empty, new ReleaseArtifactEntry { SizeBytes = 1024 });

    private static WizardControl Control(WizardModel model, int id) => model.Controls.Single(c => c.Id == id);

    private Task<WizardModel> OpenAsync(bool vietnamese) => this.OpenAsync(new InstallCommand(InstallOperation.Install), vietnamese);

    private async Task<WizardModel> OpenAsync(InstallCommand? command = null, bool vietnamese = true)
    {
        command ??= new InstallCommand(InstallOperation.Install);
        WizardModel model = new(
            BrandInstallProfile.FromCurrentBrand(),
            command,
            this,
            action => _ = _posted.Writer.TryWrite(action),
            vietnamese,
            "folder-of-the-app");
        model.CloseRequested += () => _closed++;
        model.Start();
        if (command.Operation == InstallOperation.Install)
        {
            // The list is loaded in the background and arrives through the dispatcher.
            await this.NextAsync().ConfigureAwait(false);
        }

        return model;
    }

    private async Task<WizardModel> RunningAsync()
    {
        WizardModel model = await this.OpenAsync().ConfigureAwait(false);
        model.Activate(WizardModel.Primary);
        model.Activate(WizardModel.Primary);
        await this.StartedAsync(model).ConfigureAwait(false);
        return model;
    }

    private async Task StartedAsync(WizardModel model)
    {
        for (int i = 0; _progress is null && i < 3000; i++)
        {
            await Task.Delay(10).ConfigureAwait(false);
        }

        Assert.True(model.IsBusy);
    }

    private async Task NextAsync()
    {
        using CancellationTokenSource limit = new(TimeSpan.FromSeconds(30));
        Action action = await _posted.Reader.ReadAsync(limit.Token).ConfigureAwait(false);
        action();
    }

    private async Task UntilAsync(Func<bool> done)
    {
        for (int i = 0; !done() && i < 3000; i++)
        {
            while (_posted.Reader.TryRead(out Action? action))
            {
                action();
            }

            if (!done())
            {
                await Task.Delay(10).ConfigureAwait(false);
            }
        }

        Assert.True(done());
    }
}
