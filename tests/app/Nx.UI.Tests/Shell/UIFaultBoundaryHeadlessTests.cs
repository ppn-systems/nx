// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Time.Testing;
using Nalix.Abstractions.Exceptions;
using Nx.Shell.Faults;
using Nx.Shell.Platform;
using Nx.UI.Core.Localization;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Shell;
using Xunit;

namespace Nx.UI.Tests.Shell;

/// <summary>The unhandled-exception boundary, driven by real async relay commands on the real dispatcher.</summary>
[Collection("Headless")]
public sealed class UIFaultBoundaryHeadlessTests : IDisposable
{
    private const string Secret = "SENTINEL Nguyen Van A 0900000000";

    private readonly string _directory = Path.Combine(Path.GetTempPath(), "nx-faults-" + Guid.NewGuid().ToString("N"));
    private readonly FakeTimeProvider _time = new();

    private string TracePath => Path.Combine(_directory, "faults.log");

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Fact]
    public Task CommandTimeout_AppGoesOnAndShowsOneNotice()
        => this.RunAsync((shell, _) =>
        {
            Fail(new TimeoutException(Secret));

            Assert.True(shell.Toast.IsVisible);
            Assert.Equal(shell.L.Get("ToastConnectionFailureTitle"), shell.Toast.Title);
            Assert.Equal(shell.L.Get("ToastConnectionFailureSubtitle"), shell.Toast.Subtitle);
            Assert.False(File.Exists(this.TracePath));
        });

    [Fact]
    public Task BurstOfFailures_ShowsOneNoticeUntilTheBurstEnds()
        => this.RunAsync((shell, shown) =>
        {
            Fail(new TimeoutException());
            Fail(new NetworkException());
            Fail(new SocketException());
            _time.Advance(UIFaultBoundary.BurstWindow - TimeSpan.FromSeconds(1));
            Fail(new HttpRequestException());
            Assert.Equal(1, shown());

            _time.Advance(UIFaultBoundary.BurstWindow);
            Fail(new TimeoutException());
            Assert.Equal(2, shown());
        });

    [Fact]
    public Task Cancellation_IsSilent()
        => this.RunAsync((shell, shown) =>
        {
            Fail(new OperationCanceledException());

            Assert.Equal(0, shown());
            Assert.False(shell.Toast.IsVisible);
            Assert.False(File.Exists(this.TracePath));
        });

    [Fact]
    public Task Defect_AppGoesOnShowsNoticeAndTracesTypeAndStackWithoutMessage()
        => this.RunAsync((shell, _) =>
        {
            Fail(new InvalidOperationException(Secret, new FormatException(Secret)));

            Assert.Equal(shell.L.Get("ToastUnexpectedFailureTitle"), shell.Toast.Title);
            string trace = File.ReadAllText(this.TracePath);
            Assert.Contains(typeof(InvalidOperationException).FullName!, trace, StringComparison.Ordinal);
            Assert.Contains(typeof(FormatException).FullName!, trace, StringComparison.Ordinal);
            Assert.Contains(nameof(ThrowLaterAsync), trace, StringComparison.Ordinal);
            Assert.DoesNotContain("SENTINEL", trace, StringComparison.Ordinal);
            Assert.DoesNotContain("0900000000", trace, StringComparison.Ordinal);
        });

    [Fact]
    public Task DiscardedTask_IsTracedAndShowsNothing()
        => this.RunAsync((_, shown) =>
        {
            for (int attempt = 0; attempt < 50 && !this.TraceContains(nameof(DiscardedDefectException)); attempt++)
            {
                DiscardFailingTask();
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
            }

            Dispatcher.UIThread.RunJobs();
            Assert.True(this.TraceContains(nameof(DiscardedDefectException)));
            Assert.False(this.TraceContains("SENTINEL"));
            Assert.Equal(0, shown());
        });

    [Theory]
    [InlineData(typeof(OutOfMemoryException))]
    [InlineData(typeof(AccessViolationException))]
    public void FatalException_IsNeverHandled(Type type)
    {
        Exception fatal = (Exception)Activator.CreateInstance(type)!;

        Assert.Equal(FaultKind.Fatal, FaultClassifier.Classify(fatal));
        Assert.Equal(FaultKind.Fatal, FaultClassifier.Classify(new AggregateException(new TimeoutException(), fatal)));
        Assert.Equal(FaultKind.Fatal, FaultClassifier.Classify(new InvalidOperationException("x", fatal)));
    }

    [Fact]
    public void Trace_StaysBounded()
    {
        FaultTraceFile trace = new(this.TracePath, _time);
        Exception large = new AggregateException(Enumerable.Range(0, 2000).Select(_ => new InvalidOperationException()));

        for (int i = 0; i < 50; i++)
        {
            trace.Record("test", large);
        }

        Assert.InRange(new FileInfo(this.TracePath).Length, 1, FaultTraceFile.MaxFileBytes);
        Assert.InRange(new FileInfo(trace.PreviousPath).Length, 1, FaultTraceFile.MaxFileBytes);
        Assert.Equal(2, Directory.GetFiles(_directory).Length);
    }

    private bool TraceContains(string text)
        => File.Exists(this.TracePath) && File.ReadAllText(this.TracePath).Contains(text, StringComparison.Ordinal);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void DiscardFailingTask()
    {
        Task task = Task.FromException(new DiscardedDefectException(Secret));
        _ = task.IsFaulted;
    }

    private static void Fail(Exception exception)
    {
        AsyncRelayCommand command = new(() => ThrowLaterAsync(exception));
        command.Execute(null);
        Task running = command.ExecutionTask!;
        while (!running.IsCompleted)
        {
            _ = Thread.Yield();
            Dispatcher.UIThread.RunJobs();
        }

        Dispatcher.UIThread.RunJobs();
    }

    private static async Task ThrowLaterAsync(Exception exception)
    {
        await Task.Yield();
        throw exception;
    }

    private Task RunAsync(Action<AppShellViewModel, Func<int>> body)
        => SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                AppShellViewModel shell = ShowcaseShellFactory.Create(new UIDispatcher(), _time, localization: new LocalizationService());
                List<bool> notices = [];
                using (UIFaultBoundary boundary = new(
                    Dispatcher.UIThread,
                    new FaultTraceFile(this.TracePath, _time),
                    () =>
                    {
                        notices.Add(true);
                        shell.NotifyConnectionFailure();
                    },
                    () =>
                    {
                        notices.Add(false);
                        shell.NotifyUnexpectedFailure();
                    },
                    _time))
                {
                    body(shell, () => notices.Count);
                }

                await shell.DisposeAsync().ConfigureAwait(true);
                return true;
            },
            CancellationToken.None);

    private sealed class DiscardedDefectException(string message) : Exception(message);
}
