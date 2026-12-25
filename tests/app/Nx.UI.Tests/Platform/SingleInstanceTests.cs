// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.IO.Pipes;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Nx.Shell.Platform;
using Xunit;

namespace Nx.UI.Tests.Platform;

// Both ends of the pipe need the thread pool: beside the parallel tests, which hold its threads, they can get none in
// time. So these run alone, and whoever expects an answer waits far longer than the app does: threads can still be held.
[CollectionDefinition(nameof(SingleInstanceTests), DisableParallelization = true)]
[Collection(nameof(SingleInstanceTests))]
[System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "A refused start gives no instance.")]
public sealed class SingleInstanceTests : IDisposable
{
    private static readonly TimeSpan s_answered = TimeSpan.FromSeconds(30);

    private readonly string _directory = Path.Combine(Path.GetTempPath(), "nx-single-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Fact]
    public void ASecondStart_IsRefused_AndAsksTheFirst_UntilTheFirstEnds()
    {
        Assert.True(SingleInstance.TryStart(_directory, isShowcase: false, out SingleInstance? first));
        using (first)
        {
            Assert.NotNull(first);
            int asked = 0;
            first.OnShowRequested(() => Interlocked.Increment(ref asked));

            Assert.False(SingleInstance.TryStart(_directory, isShowcase: false, s_answered, out SingleInstance? second));
            Assert.Null(second);
            Assert.Equal(1, Volatile.Read(ref asked));
            Assert.False(SingleInstance.TryStart(_directory, isShowcase: false, s_answered, out _));
            Assert.Equal(2, Volatile.Read(ref asked));
        }

        // The lock file is still there; only holding it counts, as after a crash.
        Assert.True(SingleInstance.TryStart(_directory, isShowcase: false, out SingleInstance? next));
        using (next)
        {
            Assert.NotNull(next);
        }
    }

    [Fact]
    public void ARequestBeforeTheWindowIsThere_IsKeptForIt()
    {
        Assert.True(SingleInstance.TryStart(_directory, isShowcase: false, out SingleInstance? first));
        using (first)
        {
            Assert.False(SingleInstance.TryStart(_directory, isShowcase: false, s_answered, out _));
            int asked = 0;

            first!.OnShowRequested(() => asked++);

            Assert.Equal(1, asked);
        }
    }

    [Fact]
    public void AHolderThatDoesNotAnswer_StillRefuses_AfterABoundedWait()
    {
        _ = Directory.CreateDirectory(_directory);
        using FileStream held = new(Path.Combine(_directory, "instance.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);

        Assert.False(SingleInstance.TryStart(_directory, isShowcase: false, out SingleInstance? second));
        Assert.Null(second);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASecondStart_WhoseConnectionEndsWithoutAnAnswer_AsksAgain(bool isRequestReadFirst)
    {
        _ = Directory.CreateDirectory(_directory);
        using FileStream held = new(Path.Combine(_directory, "instance.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        string name = SingleInstance.PipeName(Environment.UserName, _directory);
        using CancellationTokenSource limit = new(s_answered + s_answered);
        Task listener = DropThenAnswerAsync(Listen(name), name, isRequestReadFirst, limit.Token);

        Assert.False(SingleInstance.TryStart(_directory, isShowcase: false, s_answered, out _));

        // Without a second request the listener is still waiting for one here.
        limit.CancelAfter(s_answered);
        await listener.ConfigureAwait(true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASecondStart_KeepsAsking_WhileNothingListensAtThePath(bool isBoundSocket)
    {
        // Only Unix has a socket file.
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        _ = Directory.CreateDirectory(_directory);
        using FileStream held = new(Path.Combine(_directory, "instance.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        string name = SingleInstance.PipeName(Environment.UserName, _directory);
        string path = Path.Combine(Path.GetTempPath(), "CoreFxPipe_" + name);
        using System.Net.Sockets.Socket notListening = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        if (isBoundSocket)
        {
            notListening.Bind(new UnixDomainSocketEndPoint(path));
        }
        else
        {
            await File.WriteAllBytesAsync(path, []).ConfigureAwait(true);
        }

        Task caller = Task.Run(() => SingleInstance.TryStart(_directory, isShowcase: false, s_answered, out _));
        await Task.Delay(TimeSpan.FromMilliseconds(500)).ConfigureAwait(true);
        Assert.False(caller.IsCompleted);

        notListening.Dispose();
        File.Delete(path);
        using CancellationTokenSource limit = new(s_answered);
        await AnswerOneAsync(Listen(name), limit.Token).ConfigureAwait(true);
        await caller.ConfigureAwait(true);
    }

    [Fact]
    public async Task AnAnsweredRequest_IsNotAskedAgain()
    {
        int asked = 0;

        bool isAnswered = await SingleInstance.AskUntilAnsweredAsync(
            _ => Task.FromResult(++asked > 0),
            s_answered).ConfigureAwait(true);

        Assert.True(isAnswered);
        Assert.Equal(1, asked);
    }

    [Fact]
    public async Task ARequestThatIsNeverAnswered_IsAskedWithAPause_UntilTheWaitIsOver()
    {
        int asked = 0;

        bool isAnswered = await SingleInstance.AskUntilAnsweredAsync(
            _ =>
            {
                asked++;
                return Task.FromResult(false);
            },
            TimeSpan.FromMilliseconds(500)).ConfigureAwait(true);

        Assert.False(isAnswered);
        Assert.InRange(asked, 2, 30);
    }

    [Theory]
    [InlineData("io")]
    [InlineData("timeout")]
    [InlineData("reset")]
    public async Task ABrokenConnection_IsAskedAgain(string failure)
    {
        int asked = 0;

        bool isAnswered = await SingleInstance.AskUntilAnsweredAsync(
            _ => ++asked == 1 ? Task.FromException<bool>(Failure(failure)) : Task.FromResult(true),
            s_answered).ConfigureAwait(true);

        Assert.True(isAnswered);
        Assert.Equal(2, asked);
    }

    [Theory]
    [InlineData("unauthorized")]
    [InlineData("denied")]
    public async Task NoAccess_EndsTheAskingAtOnce(string failure)
    {
        int asked = 0;

        bool isAnswered = await SingleInstance.AskUntilAnsweredAsync(
            _ =>
            {
                asked++;
                return Task.FromException<bool>(Failure(failure));
            },
            TimeSpan.FromSeconds(5)).ConfigureAwait(true);

        Assert.False(isAnswered);
        Assert.Equal(1, asked);
    }

    [Fact]
    public void APipeThatCannotBeBound_IsTriedAgain_AndAnswersOnceItCan()
    {
        // Only Unix has a socket file to stand in the way.
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string socket = Path.Combine(Path.GetTempPath(), "CoreFxPipe_" + SingleInstance.PipeName(Environment.UserName, _directory));
        _ = Directory.CreateDirectory(Path.Combine(socket, "in-the-way"));
        try
        {
            Assert.True(SingleInstance.TryStart(_directory, isShowcase: false, out SingleInstance? first));
            using (first)
            {
                int asked = 0;
                first!.OnShowRequested(() => Interlocked.Increment(ref asked));
                Assert.False(SingleInstance.TryStart(_directory, isShowcase: false, out _));
                Assert.Equal(0, Volatile.Read(ref asked));

                Directory.Delete(socket, recursive: true);

                Assert.False(SingleInstance.TryStart(_directory, isShowcase: false, s_answered, out _));
                Assert.Equal(1, Volatile.Read(ref asked));
            }
        }
        finally
        {
            if (Directory.Exists(socket))
            {
                Directory.Delete(socket, recursive: true);
            }
        }
    }

    [Fact]
    public void TheDemo_IsNotLimited()
    {
        Assert.True(SingleInstance.TryStart(_directory, isShowcase: false, out SingleInstance? first));
        using (first)
        {
            Assert.True(SingleInstance.TryStart(_directory, isShowcase: true, out SingleInstance? demo));
            Assert.Null(demo);
        }
    }

    [Fact]
    public void ThePipe_DiffersPerUserAndPerDirectory()
    {
        string name = SingleInstance.PipeName("an", _directory);

        Assert.Equal(name, SingleInstance.PipeName("an", _directory));
        Assert.NotEqual(name, SingleInstance.PipeName("binh", _directory));
        Assert.NotEqual(name, SingleInstance.PipeName("an", _directory + "-khác"));
    }

    private static Exception Failure(string kind) => kind switch
    {
        "io" => new IOException(),
        "timeout" => new TimeoutException(),
        "reset" => new SocketException((int)SocketError.ConnectionReset),
        "denied" => new SocketException((int)SocketError.AccessDenied),
        _ => new UnauthorizedAccessException(),
    };

    // A listener that lets the first caller go without an answer, as the app does between two callers.
    private static async Task DropThenAnswerAsync(NamedPipeServerStream dropping, string name, bool isRequestReadFirst, CancellationToken limit)
    {
        byte[] message = new byte[1];
        await using (dropping.ConfigureAwait(false))
        {
            await dropping.WaitForConnectionAsync(limit).ConfigureAwait(false);
            if (isRequestReadFirst)
            {
                await dropping.ReadExactlyAsync(message, limit).ConfigureAwait(false);
            }
        }

        await AnswerOneAsync(Listen(name), limit).ConfigureAwait(false);
    }

    private static async Task AnswerOneAsync(NamedPipeServerStream answering, CancellationToken limit)
    {
        byte[] message = new byte[1];
        await using (answering.ConfigureAwait(false))
        {
            await answering.WaitForConnectionAsync(limit).ConfigureAwait(false);
            await answering.ReadExactlyAsync(message, limit).ConfigureAwait(false);
            await answering.WriteAsync(message, limit).ConfigureAwait(false);
            _ = await answering.ReadAsync(message, limit).ConfigureAwait(false);
        }
    }

    private static NamedPipeServerStream Listen(string name) =>
        new(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
}
