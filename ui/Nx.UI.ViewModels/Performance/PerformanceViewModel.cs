// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Platform.Abstractions;
using Nx.UI.ViewModels.Workspace;

namespace Nx.UI.ViewModels.Performance;

/// <summary>
/// The page of the settings that measures how smooth the app runs: it starts and ends a measurement and holds its
/// numbers in memory. Nothing is stored or sent (D17).
/// </summary>
public sealed partial class PerformanceViewModel : ObservableObject
{
    /// <summary>A measurement ends by itself after this.</summary>
    public static readonly TimeSpan Longest = TimeSpan.FromMinutes(5);

    private readonly LocalizationService _loc;
    private readonly TimeProvider _time;
    private readonly IUIDispatcher _dispatcher;
    private readonly IClipboardService _clipboard;
    private readonly Func<WorkspaceViewModel?> _shown;
    private readonly Action _closeSettings;
    private readonly Func<bool> _isSettingsOpen;
    private readonly PerformanceDevice _device;

    // Made at the first start, so that a member who never measures holds no histogram.
    private PerformanceRecorder? _recorder;
    private IDisposable? _probe;
    private ITimer? _timer;
    private long _startedAt;
    private TimeSpan _duration;

    /// <summary>Creates the page.</summary>
    public PerformanceViewModel(
        LocalizationService localization,
        TimeProvider time,
        IUIDispatcher dispatcher,
        IClipboardService clipboard,
        Func<WorkspaceViewModel?> shown,
        Action closeSettings,
        Func<bool> isSettingsOpen,
        PerformanceDevice device)
    {
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(dispatcher);
        ArgumentNullException.ThrowIfNull(clipboard);
        ArgumentNullException.ThrowIfNull(shown);
        ArgumentNullException.ThrowIfNull(closeSettings);
        ArgumentNullException.ThrowIfNull(isSettingsOpen);
        ArgumentNullException.ThrowIfNull(device);
        _loc = localization;
        _time = time;
        _dispatcher = dispatcher;
        _clipboard = clipboard;
        _shown = shown;
        _closeSettings = closeSettings;
        _isSettingsOpen = isSettingsOpen;
        _device = device;
    }

    /// <summary>Localized resource accessor.</summary>
    public LocalizationService L => _loc;

    /// <summary>What hears the frames and the scrolling of a measurement until it is disposed; set by the view.</summary>
    public Func<PerformanceMeasurement, IDisposable>? Probe { get; set; }

    /// <summary>The running measurement, or <see langword="null"/>.</summary>
    public PerformanceMeasurement? Measurement { get; private set; }

    /// <summary>True while a measurement runs.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    [NotifyCanExecuteChangedFor(nameof(StopCommand))]
    public partial bool IsMeasuring { get; private set; }

    /// <summary>The numbers as they were when the page was opened or the measurement ended; empty when there are none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasReport))]
    [NotifyCanExecuteChangedFor(nameof(CopyCommand))]
    public partial string Report { get; private set; } = string.Empty;

    /// <summary>True after the numbers were copied.</summary>
    [ObservableProperty]
    public partial bool IsCopied { get; private set; }

    /// <summary>True when there are numbers to show and to copy.</summary>
    public bool HasReport => this.Report.Length > 0;

    /// <summary>Takes the numbers as they are now, for the page that comes into view.</summary>
    public void Refresh()
    {
        this.IsCopied = false;
        if (_recorder is { } recorder)
        {
            TimeSpan duration = this.IsMeasuring ? _time.GetElapsedTime(_startedAt) : _duration;
            this.Report = PerformanceReport.Write(recorder, duration, _device);
        }
    }

    /// <summary>Ends the running measurement; its numbers stay.</summary>
    [RelayCommand(CanExecute = nameof(IsMeasuring))]
    public void Stop()
    {
        if (this.Measurement is not { } measurement)
        {
            return;
        }

        _duration = _time.GetElapsedTime(_startedAt);
        this.LetGo(measurement);
        this.Refresh();
    }

    /// <summary>Ends a running measurement and forgets every number: the account they were taken on is gone.</summary>
    public void Drop()
    {
        if (this.Measurement is { } measurement)
        {
            this.LetGo(measurement);
        }

        _recorder = null;
        this.Report = string.Empty;
        this.IsCopied = false;
    }

    private bool CanStart() => !this.IsMeasuring;

    [RelayCommand(CanExecute = nameof(CanStart))]
    private void Start()
    {
        if (_shown() is not { } workspace || this.Probe is not { } probe)
        {
            return;
        }

        this.Drop();
        _closeSettings();
        _recorder = new PerformanceRecorder();
        PerformanceMeasurement measurement = new(_recorder, _time, workspace, _isSettingsOpen);
        this.Measurement = measurement;
        this.IsMeasuring = true;
        _startedAt = _time.GetTimestamp();
        _probe = probe(measurement);
        _timer = _time.CreateTimer(
            _ => _dispatcher.Post(() =>
            {
                // A tick on its way when this one ended says nothing of a later one.
                if (ReferenceEquals(this.Measurement, measurement))
                {
                    this.Stop();
                }
            }),
            state: null,
            Longest,
            Timeout.InfiniteTimeSpan);
    }

    [RelayCommand(CanExecute = nameof(HasReport))]
    private async Task CopyAsync()
    {
        await _clipboard.SetTextAsync(this.Report).ConfigureAwait(true);
        this.IsCopied = true;
    }

    private void LetGo(PerformanceMeasurement measurement)
    {
        _timer?.Dispose();
        _timer = null;
        _probe?.Dispose();
        _probe = null;
        measurement.Dispose();
        this.Measurement = null;
        this.IsMeasuring = false;
    }
}
