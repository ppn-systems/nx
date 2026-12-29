// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Install.Abstractions;
using Nx.Install.Application;
using Nx.Install.Domain;
using Nx.UI.Core.Updates;

namespace Nx.Install.Presentation;

/// <summary>The steps of the window.</summary>
internal enum SetupStep
{
    Language = 0,
    Options = 1,
    Installing = 2,
    Finish = 3,
    Confirm = 4,
    Removing = 5,
    Removed = 6,
}

/// <summary>A key the window passes on.</summary>
internal enum SetupKey
{
    Tab = 0,
    Space = 1,
    Enter = 2,
    Escape = 3,
    Up = 4,
    Down = 5,
}

/// <summary>
/// The window without its pixels: which step it shows, which controls, what a click or a key does. Every method is called
/// on the window's thread; work in the background comes back through the dispatcher.
/// </summary>
internal sealed class WizardModel
{
    internal const int Width = 640;
    internal const int Height = 460;

    internal const int Vietnamese = 1;
    internal const int English = 2;
    internal const int Releases = 3;
    internal const int Reload = 4;
    internal const int Desktop = 5;
    internal const int StartMenu = 6;
    internal const int Terms = 7;
    internal const int Open = 8;
    internal const int DeleteData = 9;
    internal const int Primary = 10;
    internal const int Secondary = 11;
    internal const int Cancel = 12;
    private const int Label = 0;

    private const int Margin = 32;
    private const int Content = Width - (Margin * 2);
    private const int ButtonTop = 408;

    private readonly BrandInstallProfile _brand;
    private readonly InstallCommand _command;
    private readonly IWizardActions _actions;
    private readonly Action<Action> _dispatch;
    private readonly string _installDirectory;

    private IReadOnlyList<ReleasePackage> _releases = [];
    private InstallFailedException? _catalogFailure;
    private InstallFailedException? _failure;
    private InstallProgress _progress;
    private CancellationTokenSource? _running;
    private SetupStrings _strings;
    private bool _vietnamese;
    private bool _loading;
    private bool _refused;
    private bool _asking;
    private bool _succeeded;
    private bool _desktop = true;
    private bool _startMenu = true;
    private bool _open = true;
    private bool _deleteData;
    private int _selected;
    private string _installedVersion = string.Empty;
    private string _runningVersion = string.Empty;

    internal WizardModel(
        BrandInstallProfile brand,
        InstallCommand command,
        IWizardActions actions,
        Action<Action> dispatch,
        bool vietnamese,
        string installDirectory)
    {
        _brand = brand;
        _command = command;
        _actions = actions;
        _dispatch = dispatch;
        _installDirectory = installDirectory;
        _vietnamese = vietnamese;
        _strings = new SetupStrings(vietnamese, brand.DisplayName);
    }

    internal event Action? Changed;

    internal event Action? CloseRequested;

    internal SetupStep Step { get; private set; }

    internal int FocusedId { get; private set; }

    internal int ExitCode { get; private set; }

    internal bool IsBusy => _running is not null;

    private bool IsUpdate => _command.Operation == InstallOperation.ApplyStaged;

    private bool IsUninstall => _command.Operation == InstallOperation.Uninstall;

    // From the removal of an earlier MSI and the placing of the files on, nothing can be cancelled.
    private bool PastCancelling => _progress.Stage is InstallStage.RemovingEarlier or InstallStage.Placing
        or InstallStage.Starting or InstallStage.Registering;

    internal string Title => this.Step switch
    {
        SetupStep.Language => _strings.LanguageTitle,
        SetupStep.Options => _strings.OptionsTitle,
        SetupStep.Installing => this.IsUpdate ? _strings.UpdatingTitle : _strings.InstallingTitle,
        SetupStep.Finish => _strings.FinishTitle,
        SetupStep.Removed => _strings.RemovedTitle,
        SetupStep.Confirm or SetupStep.Removing or _ => _strings.UninstallTitle,
    };

    internal string Subtitle => this.Step switch
    {
        SetupStep.Language => _strings.LanguageSubtitle,
        SetupStep.Options => _strings.OptionsSubtitle,
        SetupStep.Installing => _strings.VersionLine(_runningVersion),
        SetupStep.Confirm or SetupStep.Removing => _strings.VersionLine(_installedVersion),
        SetupStep.Finish or SetupStep.Removed or _ => string.Empty,
    };

    internal IReadOnlyList<WizardControl> Controls => this.Step switch
    {
        SetupStep.Language => this.LanguageStep(),
        SetupStep.Options => this.OptionsStep(),
        SetupStep.Installing or SetupStep.Removing => this.RunningStep(),
        SetupStep.Finish => this.FinishStep(),
        SetupStep.Confirm => this.ConfirmStep(),
        SetupStep.Removed or _ => [Text(_strings.RemovedText, 120), Button(Primary, _strings.Close, 0, primary: true)],
    };

    /// <summary>Opens the first step of the command and starts what it needs.</summary>
    internal void Start()
    {
        _installedVersion = _actions.InstalledVersion() ?? string.Empty;

        // An update and an uninstallation speak the language chosen at installation; a new setup follows Windows.
        if ((this.IsUpdate || this.IsUninstall) && _actions.StoredLanguageIsVietnamese() is { } stored)
        {
            _vietnamese = stored;
            _strings = new SetupStrings(stored, _brand.DisplayName);
        }

        if (this.IsUpdate)
        {
            this.Run(_command);
        }
        else if (this.IsUninstall)
        {
            this.GoTo(SetupStep.Confirm, Secondary);
        }
        else
        {
            this.GoTo(SetupStep.Language, Primary);
            this.LoadReleases(reload: false);
        }
    }

    internal void Activate(int id)
    {
        if (this.Controls.FirstOrDefault(c => c.Id == id) is not { Focusable: true } control)
        {
            return;
        }

        this.FocusedId = id;
        switch (id)
        {
            case Vietnamese or English:
                _vietnamese = id == Vietnamese;
                _strings = new SetupStrings(_vietnamese, _brand.DisplayName);
                break;
            case Releases:
                int chosen = _actions.ChooseFromMenu([.. _releases.Select(this.ReleaseLabel)], _selected, control.Bounds);
                _selected = chosen >= 0 ? chosen : _selected;
                break;
            case Reload:
                this.LoadReleases(reload: true);
                break;
            case Desktop:
                _desktop = !_desktop;
                break;
            case StartMenu:
                _startMenu = !_startMenu;
                break;
            case Terms:
                _actions.ShowTerms();
                break;
            case Open:
                _open = !_open;
                break;
            case DeleteData:
                _deleteData = !_deleteData;
                break;
            case Primary:
                this.ActivatePrimary();
                break;
            case Secondary:
                this.ActivateSecondary();
                break;
            case Cancel:
                this.RequestClose();
                return;
            default:
                break;
        }

        this.Notify();
    }

    internal void KeyDown(SetupKey key, bool shift = false)
    {
        switch (key)
        {
            case SetupKey.Tab:
                this.MoveFocus(shift ? -1 : 1);
                break;
            case SetupKey.Space:
                this.Activate(this.FocusedId);
                break;
            case SetupKey.Enter:
                bool onControl = this.Controls.Any(c => c.Id == this.FocusedId && c.Focusable && c.Kind is ControlKind.Button or ControlKind.Link or ControlKind.Combo);
                this.Activate(onControl ? this.FocusedId : Primary);
                break;
            case SetupKey.Escape:
                if (_asking)
                {
                    this.Activate(Secondary);
                }
                else
                {
                    this.RequestClose();
                }

                break;
            case SetupKey.Up or SetupKey.Down:
                this.Arrow(key == SetupKey.Down ? 1 : -1);
                break;
            default:
                break;
        }
    }

    /// <summary>Closing the window, by its cross, Escape or the cancel button.</summary>
    internal void RequestClose()
    {
        if (this.IsBusy)
        {
            // Removing cannot be undone halfway; installing is cancelled only after asking.
            if (this.Step == SetupStep.Installing && !_running!.IsCancellationRequested && !this.PastCancelling)
            {
                _asking = true;
                this.FocusedId = Secondary;
                this.Notify();
            }

            return;
        }

        // An update that did not happen leaves the member with the app they had.
        if (this.IsUpdate && !_succeeded)
        {
            _actions.Launch();
        }

        this.CloseRequested?.Invoke();
    }

    private void ActivatePrimary()
    {
        switch (this.Step)
        {
            case SetupStep.Language:
                this.GoTo(SetupStep.Options, _releases.Count > 0 ? Primary : Cancel);
                break;
            case SetupStep.Options:
                this.Run(this.ChosenCommand());
                break;
            case SetupStep.Installing when _asking:
                _asking = false;
                _running?.Cancel();
                break;
            case SetupStep.Installing:
                this.Run(this.IsUpdate ? _command : this.ChosenCommand());
                break;
            case SetupStep.Removing:
                this.Run(_command);
                break;
            case SetupStep.Finish:
                if (_open)
                {
                    _actions.Launch();
                }

                this.CloseRequested?.Invoke();
                break;
            case SetupStep.Confirm:
                this.Run(_command);
                break;
            case SetupStep.Removed:
            default:
                this.CloseRequested?.Invoke();
                break;
        }
    }

    private void ActivateSecondary()
    {
        if (_asking)
        {
            _asking = false;
            this.FocusedId = Cancel;
        }
        else if (this.Step == SetupStep.Options)
        {
            this.GoTo(SetupStep.Language, Primary);
        }
        else if (this.Step == SetupStep.Installing && !this.IsUpdate)
        {
            this.GoTo(SetupStep.Options, Primary);
        }
        else
        {
            this.RequestClose();
        }
    }

    private InstallCommand ChosenCommand() => _command with
    {
        Operation = InstallOperation.Install,
        TargetVersion = _releases[_selected].Version,
        DesktopShortcut = _desktop,
        StartMenuShortcut = _startMenu,
    };

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Every failure is shown in the window.")]
    private async void Run(InstallCommand command)
    {
        using CancellationTokenSource running = new();
        _running = running;
        _failure = null;
        _refused = false;
        _asking = false;
        _runningVersion = command.TargetVersion ?? string.Empty;
        _progress = new InstallProgress(this.IsUninstall ? InstallStage.Removing : InstallStage.Checking, 0);
        this.GoTo(this.IsUninstall ? SetupStep.Removing : SetupStep.Installing, this.IsUninstall ? 0 : Cancel);

        InstallFailedException? failure = null;
        bool cancelled = false;
        try
        {
            await Task.Run(() => _actions.RunAsync(command, _deleteData, new DispatchedProgress(this), running.Token), CancellationToken.None)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            cancelled = true;
        }
        catch (Exception ex)
        {
            failure = WorkerChannel.Describe(ex);
        }

        _dispatch(() => this.Ran(command, failure, cancelled));
    }

    private void Ran(InstallCommand command, InstallFailedException? failure, bool cancelled)
    {
        _running = null;
        _asking = false;
        _succeeded = failure is null && !cancelled;
        this.ExitCode = cancelled ? WorkerChannel.Cancelled : failure is null ? WorkerChannel.Succeeded : WorkerChannel.Failed;

        if (cancelled)
        {
            if (this.IsUpdate)
            {
                this.RequestClose();
                return;
            }

            this.GoTo(SetupStep.Options, Primary);
        }
        else if (failure is { Failure: InstallFailure.ElevationRefused } && !this.IsUninstall && !this.IsUpdate)
        {
            _refused = true;
            this.GoTo(SetupStep.Options, Primary);
        }
        else if (failure is not null)
        {
            _failure = failure;
            this.FocusedId = Primary;
            this.Notify();
        }
        else if (this.IsUninstall)
        {
            this.GoTo(SetupStep.Removed, Primary);
        }
        else if (this.IsUpdate)
        {
            // The worker already had the new version started to see that it runs.
            this.CloseRequested?.Invoke();
        }
        else
        {
            _installedVersion = command.TargetVersion ?? string.Empty;
            _actions.StoreLanguage(_vietnamese);
            this.GoTo(SetupStep.Finish, Primary);
        }
    }

    private void Report(InstallProgress progress)
    {
        if (_running is not null)
        {
            _progress = progress;
            if (_asking && this.PastCancelling)
            {
                _asking = false;
                this.FocusedId = Cancel;
            }

            this.Notify();
        }
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "A release list that cannot be read is shown in the window.")]
    private async void LoadReleases(bool reload)
    {
        if (_loading)
        {
            return;
        }

        _loading = true;
        _catalogFailure = null;
        this.Notify();

        IReadOnlyList<ReleasePackage> releases = [];
        InstallFailedException? failure = null;
        try
        {
            releases = await Task.Run(() => _actions.LoadReleasesAsync(reload, CancellationToken.None)).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            failure = WorkerChannel.Describe(ex);
        }

        _dispatch(() =>
        {
            _loading = false;
            _releases = releases;
            _catalogFailure = failure;
            int asked = ReleaseChoice.IndexOf(releases, _command.TargetVersion);
            _selected = asked >= 0 ? asked : ReleaseChoice.IndexOfNewestStable(releases);
            if (this.Step == SetupStep.Options && releases.Count > 0)
            {
                this.FocusedId = Primary;
            }

            this.Notify();
        });
    }

    private void GoTo(SetupStep step, int focus)
    {
        this.Step = step;
        this.FocusedId = focus;
        this.Notify();
    }

    private void Notify() => this.Changed?.Invoke();

    private void MoveFocus(int direction)
    {
        List<int> order = [.. this.Controls.Where(static c => c.Focusable).Select(static c => c.Id)];
        if (order.Count == 0)
        {
            return;
        }

        int at = order.IndexOf(this.FocusedId);
        this.FocusedId = order[at < 0 ? 0 : (at + direction + order.Count) % order.Count];
        this.Notify();
    }

    private void Arrow(int direction)
    {
        if (this.FocusedId == Releases && _releases.Count > 0)
        {
            _selected = Math.Clamp(_selected + direction, 0, _releases.Count - 1);
            this.Notify();
        }
        else if (this.FocusedId is Vietnamese or English)
        {
            this.Activate(direction > 0 ? English : Vietnamese);
        }
    }

    private string ReleaseLabel(ReleasePackage release)
    {
        string version = release.Version.TrimStart('v', 'V');
        List<string> parts = [version];
        string size = SetupStrings.Size(release.Artifact.SizeBytes);
        if (size.Length > 0)
        {
            parts.Add(size);
        }

        if (release.IsPrerelease)
        {
            parts.Add(_strings.Prerelease);
        }

        if (string.Equals(version, _installedVersion.TrimStart('v', 'V'), StringComparison.OrdinalIgnoreCase))
        {
            parts.Add(_strings.InUse);
        }

        return string.Join("  ·  ", parts);
    }

    private bool IsOlderThanNewest()
    {
        ReleasePackage newest = _releases[ReleaseChoice.IndexOfNewestStable(_releases)];
        return ReleaseVersion.TryParse(_releases[_selected].Version, out ReleaseVersion chosen)
            && ReleaseVersion.TryParse(newest.Version, out ReleaseVersion latest)
            && latest > chosen;
    }

    private List<WizardControl> LanguageStep() =>
    [
        new(Vietnamese, ControlKind.Radio, "Tiếng Việt", new Box(Margin, 120, Content, 48)) { Checked = _vietnamese },
        new(English, ControlKind.Radio, "English", new Box(Margin, 180, Content, 48)) { Checked = !_vietnamese },
        Button(Cancel, _strings.Cancel, 1),
        Button(Primary, _strings.Next, 0, primary: true),
    ];

    private List<WizardControl> OptionsStep()
    {
        bool ready = !_loading && _releases.Count > 0;
        string release = _loading
            ? _strings.LoadingVersions
            : ready ? this.ReleaseLabel(_releases[_selected]) : string.Empty;
        List<WizardControl> controls =
        [
            new(Label, ControlKind.Note, _strings.Version, new Box(Margin, 92, Content, 20)),
            new(Releases, ControlKind.Combo, release, new Box(Margin, 114, Content - 116, 36)) { Enabled = ready },
            new(Reload, ControlKind.Button, _strings.Reload, new Box(Width - Margin - 104, 114, 104, 36)) { Enabled = !_loading },
        ];
        if (_catalogFailure is not null)
        {
            controls.Add(new(Label, ControlKind.Warning, _strings.Error(_catalogFailure), new Box(Margin, 156, Content, 40)));
        }
        else if (ready && this.IsOlderThanNewest())
        {
            controls.Add(new(Label, ControlKind.Warning, _strings.OlderVersion, new Box(Margin, 156, Content, 40)));
        }

        controls.Add(new(Label, ControlKind.Note, _strings.Folder(_installDirectory), new Box(Margin, 202, Content, 20)));
        controls.Add(new(Desktop, ControlKind.Check, _strings.DesktopShortcut, new Box(Margin, 232, Content, 32)) { Checked = _desktop });
        controls.Add(new(StartMenu, ControlKind.Check, _strings.StartMenuShortcut, new Box(Margin, 270, Content, 32)) { Checked = _startMenu });
        controls.Add(new(Terms, ControlKind.Link, _strings.Terms, new Box(Margin, 316, Content, 24)) { Prefix = _strings.Agreement });
        if (_refused)
        {
            controls.Add(new(Label, ControlKind.Warning, _strings.Refused, new Box(Margin, 350, Content, 24)));
        }

        controls.Add(Button(Secondary, _strings.Back, 2));
        controls.Add(Button(Primary, _strings.Install, 1, primary: true) with { Enabled = ready });
        controls.Add(Button(Cancel, _strings.Cancel, 0));
        return controls;
    }

    private List<WizardControl> RunningStep()
    {
        if (_failure is not null)
        {
            return
            [
                new(Label, ControlKind.Warning, _strings.Error(_failure), new Box(Margin, 120, Content, 120)),
                Button(Secondary, this.IsUpdate || this.IsUninstall ? _strings.Close : _strings.Back, 1),
                Button(Primary, _strings.Retry, 0, primary: true),
            ];
        }

        bool cancelling = _running is { IsCancellationRequested: true };
        List<WizardControl> controls =
        [
            Text(cancelling ? _strings.Cancelling : _strings.Stage(_progress), 130),
            new(Label, ControlKind.Progress, string.Empty, new Box(Margin, 170, Content, 10)) { Value = _progress.Fraction },
            new(Label, ControlKind.Note, ((int)Math.Round(_progress.Fraction * 100)).ToString(CultureInfo.InvariantCulture) + "%", new Box(Margin, 192, 60, 20)),
            new(Label, ControlKind.Note, _strings.Transfer(_progress), new Box(Margin + 64, 192, Content - 64, 20)),
        ];
        if (_asking)
        {
            controls.Add(Text(_strings.CancelQuestion, 260));
            controls.Add(Button(Secondary, _strings.KeepGoing, 1, primary: true));
            controls.Add(Button(Primary, _strings.CancelInstall, 0) with { Danger = true });
        }
        else if (this.Step == SetupStep.Installing)
        {
            controls.Add(Button(Cancel, _strings.Cancel, 0) with { Enabled = !cancelling && !this.PastCancelling });
        }

        return controls;
    }

    private List<WizardControl> FinishStep() =>
    [
        Text(_strings.FinishText(_installedVersion.TrimStart('v', 'V')), 120),
        new(Open, ControlKind.Check, _strings.Open, new Box(Margin, 170, Content, 32)) { Checked = _open },
        Button(Primary, _strings.Done, 0, primary: true),
    ];

    private List<WizardControl> ConfirmStep() =>
    [
        Text(_strings.UninstallQuestion, 110),
        new(Label, ControlKind.Note, _strings.DataStays, new Box(Margin, 150, Content, 24)),
        new(DeleteData, ControlKind.Check, _strings.DeleteData, new Box(Margin, 196, Content, 32)) { Checked = _deleteData, Danger = true },
        Button(Secondary, _strings.Cancel, 1),
        Button(Primary, _strings.Uninstall, 0) with { Danger = true },
    ];

    private static WizardControl Text(string text, int top) => new(Label, ControlKind.Text, text, new Box(Margin, top, Content, 28));

    // Buttons line up from the right; position 0 is the rightmost.
    private static WizardControl Button(int id, string text, int position, bool primary = false) =>
        new(id, ControlKind.Button, text, new Box(Width - Margin - 132 - (position * 144), ButtonTop, 132, 34)) { Primary = primary };

    private sealed class DispatchedProgress(WizardModel model) : IProgress<InstallProgress>
    {
        public void Report(InstallProgress value) => model._dispatch(() => model.Report(value));
    }
}
