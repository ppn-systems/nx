// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Avalonia.Threading;

namespace Nx.Shell.Faults;

/// <summary>
/// The one place that meets exceptions nobody caught, on desktop, Android and iOS alike. An exception of an async command
/// is thrown again on the UI thread, where it would end the process.
/// </summary>
/// <remarks>
/// A defect of a command or another dispatcher operation is recorded and the app goes on: the server owns the data, local
/// writes are transactional, and ending would lose what the member is typing. Anything that came through Avalonia's layout
/// or render pass is left unhandled, whatever its kind: Avalonia does not recover its pass after an exception, so a handled
/// one leaves a window that never draws again, while ending lets the member restart. A fatal exception is left unhandled
/// too. The trace file stays after sign-out: it belongs to the device and holds no personal data.
/// </remarks>
public sealed class UIFaultBoundary : IDisposable
{
    /// <summary>A failure within this time of the previous one of its kind belongs to the same burst and shows nothing.</summary>
    public static readonly TimeSpan BurstWindow = TimeSpan.FromSeconds(10);

    private readonly Dispatcher _dispatcher;
    private readonly FaultTraceFile _trace;
    private readonly Action _connectionNotice;
    private readonly Action _defectNotice;
    private readonly Action _notAllowedNotice;
    private readonly TimeProvider _time;
    private long? _lastConnection;
    private long? _lastDefect;
    private long? _lastNotAllowed;

    /// <summary>Starts watching <paramref name="dispatcher"/>, the app domain and unobserved tasks.</summary>
    public UIFaultBoundary(
        Dispatcher dispatcher,
        FaultTraceFile trace,
        Action connectionNotice,
        Action defectNotice,
        Action notAllowedNotice,
        TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(dispatcher);
        ArgumentNullException.ThrowIfNull(trace);
        ArgumentNullException.ThrowIfNull(connectionNotice);
        ArgumentNullException.ThrowIfNull(defectNotice);
        ArgumentNullException.ThrowIfNull(notAllowedNotice);

        _dispatcher = dispatcher;
        _trace = trace;
        _connectionNotice = connectionNotice;
        _defectNotice = defectNotice;
        _notAllowedNotice = notAllowedNotice;
        _time = time ?? TimeProvider.System;

        _dispatcher.UnhandledException += this.OnDispatcherException;
        TaskScheduler.UnobservedTaskException += this.OnUnobservedTaskException;
        AppDomain.CurrentDomain.UnhandledException += this.OnDomainException;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _dispatcher.UnhandledException -= this.OnDispatcherException;
        TaskScheduler.UnobservedTaskException -= this.OnUnobservedTaskException;
        AppDomain.CurrentDomain.UnhandledException -= this.OnDomainException;
    }

    /// <summary>Whether an exception of this kind and origin may be marked handled, so that the app goes on.</summary>
    public static bool CanGoOn(FaultKind kind, FaultOrigin origin)
        => kind != FaultKind.Fatal
            && origin != FaultOrigin.RenderPass
            && (origin == FaultOrigin.Operation || kind is FaultKind.Silent or FaultKind.Connection or FaultKind.NotAllowed);

    private void OnDispatcherException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        FaultKind kind = FaultClassifier.Classify(e.Exception);
        if (!CanGoOn(kind, FaultOrigins.Of(e.Exception)))
        {
            _trace.Record("ui", e.Exception);
            return;
        }

        e.Handled = true;
        if (kind == FaultKind.Connection)
        {
            this.Notify(ref _lastConnection, _connectionNotice);
        }
        else if (kind == FaultKind.NotAllowed)
        {
            this.Notify(ref _lastNotAllowed, _notAllowedNotice);
        }
        else if (kind == FaultKind.Defect)
        {
            _trace.Record("ui", e.Exception);
            this.Notify(ref _lastDefect, _defectNotice);
        }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "A notice that cannot be shown is recorded; throwing from the exception handler would end the app.")]
    private void Notify(ref long? last, Action notice)
    {
        long now = _time.GetTimestamp();
        bool sameBurst = last is { } previous && _time.GetElapsedTime(previous, now) < BurstWindow;
        last = now;
        if (sameBurst)
        {
            return;
        }

        try
        {
            notice();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _trace.Record("notice", ex);
        }
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        // A lost connection and a cancellation are expected; tracing them would push real defects out of the file.
        FaultKind kind = FaultClassifier.Classify(e.Exception);
        if (kind is FaultKind.Defect or FaultKind.Fatal)
        {
            _trace.Record("task", e.Exception);
        }

        if (kind != FaultKind.Fatal)
        {
            e.SetObserved();
        }
    }

    // Raised for a thread that is already ending the process: only the trace can be left behind.
    private void OnDomainException(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception exception)
        {
            _trace.Record("domain", exception);
        }
    }
}
