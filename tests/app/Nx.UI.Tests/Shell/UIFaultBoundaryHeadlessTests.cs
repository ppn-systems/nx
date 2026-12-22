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
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Time.Testing;
using Nalix.SDK.Options;
using Nalix.Abstractions.Networking.Protocols;
using Nalix.Abstractions.Exceptions;
using Nx.Shell;
using Nx.Shell.Faults;
using Nx.Shell.Platform;
using Nx.Socket.Connection;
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
            this.AssertOwnFailureNotTraced();

            shell.Settings.IsOpen = true;
            shell.Toast.OpenCommand.Execute(null);
            Assert.True(shell.Settings.IsOpen);
            Assert.True(shell.Toast.IsVisible);
        });

    [Theory]
    [InlineData(Pass.Measure)]
    [InlineData(Pass.Arrange)]
    [InlineData(Pass.Render)]
    public Task ExceptionOfALayoutOrRenderPass_IsNotHandled(Pass pass)
        => this.RunAsync((shell, shown) =>
        {
            ThrowingControl control = new();
            Window window = HeadlessWindows.Track(new Window { Content = control, Width = 200, Height = 200 });
            window.Show();
            _ = window.CaptureRenderedFrame();
            List<bool> handledByBoundary = [];

            // Runs after the boundary: records its decision, then keeps the shared session alive.
            void Observe(object sender, DispatcherUnhandledExceptionEventArgs e)
            {
                handledByBoundary.Add(e.Handled);
                e.Handled = true;
            }

            Dispatcher.UIThread.UnhandledException += Observe;
            try
            {
                // A connection failure: the kind that is handled everywhere else.
                control.Failing = pass;
                control.InvalidateMeasure();
                control.InvalidateArrange();
                control.InvalidateVisual();
                Dispatcher.UIThread.RunJobs();
                _ = window.CaptureRenderedFrame();
            }
            finally
            {
                control.Failing = null;
                Dispatcher.UIThread.UnhandledException -= Observe;
                window.Close();
            }

            Assert.NotEmpty(handledByBoundary);
            Assert.All(handledByBoundary, Assert.False);
            Assert.Equal(0, shown());
            Assert.True(this.TraceContains(typeof(TimeoutException).FullName!));
        });

    [Theory]
    [InlineData(FaultKind.Connection, FaultOrigin.Unknown, true)]
    [InlineData(FaultKind.Silent, FaultOrigin.Unknown, true)]
    [InlineData(FaultKind.Defect, FaultOrigin.Unknown, false)]
    [InlineData(FaultKind.Defect, FaultOrigin.Operation, true)]
    [InlineData(FaultKind.Connection, FaultOrigin.RenderPass, false)]
    [InlineData(FaultKind.Silent, FaultOrigin.RenderPass, false)]
    [InlineData(FaultKind.Fatal, FaultOrigin.Operation, false)]
    [InlineData(FaultKind.NotAllowed, FaultOrigin.Unknown, true)]
    [InlineData(FaultKind.NotAllowed, FaultOrigin.Operation, true)]
    [InlineData(FaultKind.NotAllowed, FaultOrigin.RenderPass, false)]
    public void Decision_FollowsKindAndOrigin(FaultKind kind, FaultOrigin origin, bool goesOn)
        => Assert.Equal(goesOn, UIFaultBoundary.CanGoOn(kind, origin));

    [Fact]
    public void StackTraceWithoutNames_HasUnknownOrigin()
        => Assert.Equal(FaultOrigin.Unknown, FaultOrigins.Of(new InvalidOperationException()));

    [Fact]
    public void OnlyTransportWrappersCountAsConnectionFailures()
    {
        TimeoutException cause = new();

        Assert.Equal(FaultKind.Connection, FaultClassifier.Classify(new IOException("x", cause)));
        Assert.Equal(FaultKind.Connection, FaultClassifier.Classify(new TaskCanceledException("x", cause)));
        Assert.Equal(FaultKind.Defect, FaultClassifier.Classify(new InvalidOperationException("x", cause)));
    }

    [Fact]
    public async Task CallOnADisposedSession_IsSilent()
    {
        SocketSession session = new(new SocketSessionOptions { WebSocketUri = new Uri("wss://chat.example.test/ws/"), ServerPublicKeyHex = new string('a', 64) });
        await session.DisposeAsync().ConfigureAwait(true);

        ObjectDisposedException thrown = await Assert.ThrowsAsync<ObjectDisposedException>(
            () => session.ConnectAndNegotiateAsync()).ConfigureAwait(true);

        Assert.Equal(FaultKind.Silent, FaultClassifier.Classify(thrown));
        Assert.Equal(FaultKind.Defect, FaultClassifier.Classify(new ObjectDisposedException("Other")));
    }

    [Fact]
    public Task TheApplication_InstallsTheBoundary()
        => SharedHeadlessSession.Instance.Dispatch(
            () =>
            {
                ShellApplication application = new();
                application.Initialize();
                using UIFaultBoundary? boundary = application.FaultBoundary;

                // Unhandled, this would be thrown out of RunJobs.
                Fail(new TimeoutException());
            },
            CancellationToken.None);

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
            this.AssertOwnFailureNotTraced();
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

    [Theory]
    [InlineData(ProtocolReason.FORBIDDEN)]
    [InlineData(ProtocolReason.UNAUTHORIZED)]
    [InlineData(ProtocolReason.UNAUTHENTICATED)]
    public Task RefusedRequest_AppGoesOnAndSaysItIsNotAllowed(ProtocolReason reason)
        => this.RunAsync((shell, shown) =>
        {
            RequestRejectedException refused = new(reason, ProtocolAdvice.NONE, 0x0101, 1);

            Fail(refused);

            Assert.Equal(FaultKind.NotAllowed, FaultClassifier.Classify(refused));
            Assert.Equal(1, shown());
            Assert.Equal(shell.L.Get("OmnichannelErrorNoPermission"), shell.Toast.Title);
            Assert.Equal(shell.L.Get("ToastUnexpectedFailureSubtitle"), shell.Toast.Subtitle);
            this.AssertOwnFailureNotTraced();
        });

    [Fact]
    public void DefectBesideARefusal_StaysADefect()
        => Assert.Equal(
            FaultKind.Defect,
            FaultClassifier.Classify(new AggregateException(
                new RequestRejectedException(ProtocolReason.FORBIDDEN, ProtocolAdvice.NONE, 0x0101, 1),
                new InvalidOperationException())));

    [Fact]
    public Task DiscardedTask_IsTracedAndShowsNothing()
        => this.RunAsync((_, shown) =>
        {
            for (int attempt = 0; attempt < 50 && !this.TraceContains(nameof(DiscardedDefectException)); attempt++)
            {
                DiscardFailingTask(new TimeoutException());
                DiscardFailingTask(new DiscardedDefectException(Secret));
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
            }

            Dispatcher.UIThread.RunJobs();
            Assert.True(this.TraceContains(nameof(DiscardedDefectException)));
            Assert.False(this.TraceContains("SENTINEL"));
            Assert.False(this.TraceContains(typeof(TimeoutException).FullName!));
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

    // Not "no file": the boundary also records the faulted tasks of the whole process, such as one another test dropped.
    // Every exception raised by Fail has this frame.
    private void AssertOwnFailureNotTraced() => Assert.False(this.TraceContains(nameof(ThrowLaterAsync)));

    private bool TraceContains(string text)
        => File.Exists(this.TracePath) && File.ReadAllText(this.TracePath).Contains(text, StringComparison.Ordinal);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void DiscardFailingTask(Exception exception)
    {
        Task task = Task.FromException(exception);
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
                    () =>
                    {
                        notices.Add(false);
                        shell.NotifyNotAllowed();
                    },
                    _time))
                {
                    body(shell, () => notices.Count);
                }

                await shell.DisposeAsync().ConfigureAwait(true);
                return true;
            },
            CancellationToken.None);

    public enum Pass
    {
        Measure,
        Arrange,
        Render,
    }

    private sealed class ThrowingControl : Control
    {
        public Pass? Failing { get; set; }

        public override void Render(DrawingContext context)
        {
            this.ThrowIn(Pass.Render);
            context.FillRectangle(Brushes.Black, new Rect(this.Bounds.Size));
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            this.ThrowIn(Pass.Measure);
            return new Size(100, 100);
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            this.ThrowIn(Pass.Arrange);
            return finalSize;
        }

        private void ThrowIn(Pass pass)
        {
            if (this.Failing == pass)
            {
                throw new TimeoutException();
            }
        }
    }

    private sealed class DiscardedDefectException(string message) : Exception(message);
}
