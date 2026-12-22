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
/// A defect is recorded and the app goes on: the server owns the data, local writes are transactional, and ending would
/// lose what the member is typing. A fatal exception is recorded and left unhandled.
/// </remarks>
public sealed class UIFaultBoundary : IDisposable
{
    /// <summary>A failure within this time of the previous one of its kind belongs to the same burst and shows nothing.</summary>
    public static readonly TimeSpan BurstWindow = TimeSpan.FromSeconds(10);

    private readonly Dispatcher _dispatcher;
    private readonly FaultTraceFile _trace;
    private readonly Action _connectionNotice;
    private readonly Action _defectNotice;
    private readonly TimeProvider _time;
    private long? _lastConnection;
    private long? _lastDefect;

    /// <summary>Starts watching <paramref name="dispatcher"/>, the app domain and unobserved tasks.</summary>
    public UIFaultBoundary(
        Dispatcher dispatcher,
        FaultTraceFile trace,
        Action connectionNotice,
        Action defectNotice,
        TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(dispatcher);
        ArgumentNullException.ThrowIfNull(trace);
        ArgumentNullException.ThrowIfNull(connectionNotice);
        ArgumentNullException.ThrowIfNull(defectNotice);

        _dispatcher = dispatcher;
        _trace = trace;
        _connectionNotice = connectionNotice;
        _defectNotice = defectNotice;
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

    private void OnDispatcherException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        switch (FaultClassifier.Classify(e.Exception))
        {
            case FaultKind.Fatal:
                _trace.Record("ui", e.Exception);
                return;
            case FaultKind.Silent:
                e.Handled = true;
                return;
            case FaultKind.Connection:
                e.Handled = true;
                this.Notify(ref _lastConnection, _connectionNotice);
                return;
            case FaultKind.Defect:
            default:
                e.Handled = true;
                _trace.Record("ui", e.Exception);
                this.Notify(ref _lastDefect, _defectNotice);
                return;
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
        _trace.Record("task", e.Exception);
        if (FaultClassifier.Classify(e.Exception) != FaultKind.Fatal)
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
