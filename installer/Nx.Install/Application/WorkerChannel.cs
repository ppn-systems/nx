// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Nx.Install.Abstractions;
using Nx.Install.Domain;

namespace Nx.Install.Application;

/// <summary>
/// The line protocol between the window, which runs as the signed-in user, and the elevated worker. The worker sends
/// progress, its failure and the question whether the new version starts; the window sends cancel and the answer.
/// </summary>
public static partial class WorkerChannel
{
    /// <summary>The worker did what was asked.</summary>
    public const int Succeeded = 0;

    /// <summary>The worker failed.</summary>
    public const int Failed = 1;

    /// <summary>The window cancelled and everything was put back.</summary>
    public const int Cancelled = 2;

    private const string Cancel = "C";
    private const string Started = "Y";
    private const string NotStarted = "N";

    /// <summary>A pipe name nobody can guess.</summary>
    public static string NewPipeName() => "ppn-install-" + Guid.NewGuid().ToString("N");

    /// <summary>Whether <paramref name="name"/> is one <see cref="NewPipeName"/> makes, so that it names no other pipe.</summary>
    public static bool IsPipeName(string? name) => name is not null && PipeName().IsMatch(name);

    /// <summary>
    /// The window's side: starts the worker with <paramref name="startWorker"/>, which returns <see langword="null"/> when
    /// the administrator prompt was refused, and follows it to its end.
    /// </summary>
    public static async Task RunElevatedAsync(
        InstallCommand command,
        Func<string, IWorkerProcess?> startWorker,
        IProgress<InstallProgress> progress,
        Func<CancellationToken, Task<bool>>? tryStart,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(startWorker);
        ArgumentNullException.ThrowIfNull(progress);

        string name = NewPipeName();
        NamedPipeServerStream pipe = new(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        await using (pipe.ConfigureAwait(false))
        {
            using IWorkerProcess worker = startWorker((command with { Worker = true, PipeName = name }).ToArguments())
                ?? throw new InstallFailedException(InstallFailure.ElevationRefused);
            Task<int> exit = worker.WaitForExitAsync();

            using CancellationTokenSource connecting = new();
            Task connected = pipe.WaitForConnectionAsync(connecting.Token);
            if (await Task.WhenAny(connected, exit).ConfigureAwait(false) == exit)
            {
                // A quick worker has ended before the connection it made is reported here.
                _ = await Task.WhenAny(connected, Task.Delay(TimeSpan.FromSeconds(1), CancellationToken.None)).ConfigureAwait(false);
            }

            if (!connected.IsCompleted)
            {
                await connecting.CancelAsync().ConfigureAwait(false);
                throw new InstallFailedException(InstallFailure.Unexpected, "The elevated process ended at once.");
            }

            await connected.ConfigureAwait(false);
            InstallFailedException? failure = null;
            using StreamReader reader = new(pipe, Encoding.UTF8, false, 1024, leaveOpen: true);
            LineSender sender = new(pipe);
            using (cancellationToken.Register(() => sender.Send(Cancel)))
            {
                while (await ReadAsync(reader).ConfigureAwait(false) is { } line)
                {
                    string[] parts = line.Split('\t');
                    if (parts is ["P", var stage, var fraction, var done, var total, var speed, var attempt])
                    {
                        progress.Report(new InstallProgress(
                            (InstallStage)int.Parse(stage, CultureInfo.InvariantCulture),
                            double.Parse(fraction, CultureInfo.InvariantCulture),
                            long.Parse(done, CultureInfo.InvariantCulture),
                            long.Parse(total, CultureInfo.InvariantCulture),
                            double.Parse(speed, CultureInfo.InvariantCulture),
                            int.Parse(attempt, CultureInfo.InvariantCulture)));
                    }
                    else if (parts is ["E", var kind, var detail])
                    {
                        failure = new InstallFailedException((InstallFailure)int.Parse(kind, CultureInfo.InvariantCulture), detail);
                    }
                    else if (parts is ["V"])
                    {
                        bool started = tryStart is null || await StartsAsync(tryStart).ConfigureAwait(false);
                        sender.Send(started ? Started : NotStarted);
                    }
                }
            }

            int code = await exit.ConfigureAwait(false);
            if (code == Cancelled)
            {
                throw new OperationCanceledException(cancellationToken);
            }

            if (code != Succeeded)
            {
                throw failure ?? new InstallFailedException(InstallFailure.Unexpected, $"Exit code {code}.");
            }
        }
    }

    /// <summary>The worker's side: connects to the window's pipe and runs <paramref name="command"/> for it.</summary>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Every failure goes to the window, which shows it.")]
    public static async Task<int> ServeAsync(
        InstallCommand command,
        Func<IProgress<InstallProgress>, Func<CancellationToken, Task<bool>>?, CancellationToken, Task> operation,
        Func<bool> appIsRunning)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(operation);
        ArgumentNullException.ThrowIfNull(appIsRunning);
        if (!IsPipeName(command.PipeName))
        {
            return Failed;
        }

        // Identification only: the window's process is not elevated and must not act with this process's token.
        NamedPipeClientStream pipe = new(".", command.PipeName!, PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
        await using (pipe.ConfigureAwait(false))
        {
            await pipe.ConnectAsync(10_000, CancellationToken.None).ConfigureAwait(false);
            LineSender sender = new(pipe);
            using CancellationTokenSource cancel = new();
            TaskCompletionSource<bool?> answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _ = ListenAsync(pipe, cancel, answer);

            // Without an answer, because the window is gone, the new version counts as not started unless it is seen
            // running: putting the earlier one back is the safe side.
            async Task<bool> AskToStartAsync(CancellationToken token)
            {
                sender.Send("V");
                return await answer.Task.ConfigureAwait(false) ?? appIsRunning();
            }

            Func<CancellationToken, Task<bool>>? tryStart = command.Operation == InstallOperation.ApplyStaged ? AskToStartAsync : null;
            try
            {
                await operation(new SentProgress(sender), tryStart, cancel.Token).ConfigureAwait(false);
                return Succeeded;
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested)
            {
                return Cancelled;
            }
            catch (Exception ex)
            {
                InstallFailedException failure = Describe(ex);
                sender.Send(string.Create(CultureInfo.InvariantCulture, $"E\t{(int)failure.Failure}\t{OneLine(failure.Message)}"));
                return Failed;
            }
        }
    }

    /// <summary>The failure that <paramref name="exception"/> stands for.</summary>
    public static InstallFailedException Describe(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return exception switch
        {
            InstallFailedException failed => failed,
            System.Net.Http.HttpRequestException => new InstallFailedException(InstallFailure.Network, exception.Message),
            _ => new InstallFailedException(InstallFailure.Unexpected, exception.Message),
        };
    }

    // A version that cannot be started at all has not started; the worker must hear that and not a closed pipe.
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Whatever stops the start means the same.")]
    private static async Task<bool> StartsAsync(Func<CancellationToken, Task<bool>> tryStart)
    {
        try
        {
            return await tryStart(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static async Task ListenAsync(Stream pipe, CancellationTokenSource cancel, TaskCompletionSource<bool?> answer)
    {
        using StreamReader reader = new(pipe, Encoding.UTF8, false, 1024, leaveOpen: true);
        while (await ReadAsync(reader).ConfigureAwait(false) is { } line)
        {
            if (line == Cancel)
            {
                await CancelQuietlyAsync(cancel).ConfigureAwait(false);
            }
            else if (line is Started or NotStarted)
            {
                _ = answer.TrySetResult(line == Started);
            }
        }

        // The window is gone: before the installation is changed that cancels.
        _ = answer.TrySetResult(null);
        await CancelQuietlyAsync(cancel).ConfigureAwait(false);
    }

    private static async Task CancelQuietlyAsync(CancellationTokenSource cancel)
    {
        try
        {
            await cancel.CancelAsync().ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
            // The operation has ended.
        }
    }

    private static async Task<string?> ReadAsync(StreamReader reader)
    {
        try
        {
            return await reader.ReadLineAsync().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            return null;
        }
    }

    private static string OneLine(string text) => text.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');

    [GeneratedRegex("^ppn-install-[0-9a-f]{32}$", RegexOptions.CultureInvariant)]
    private static partial Regex PipeName();

    private sealed class LineSender(Stream pipe)
    {
        private readonly Lock _gate = new();

        internal void Send(string line)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(line + "\n");
            lock (_gate)
            {
                try
                {
                    pipe.Write(bytes);
                    pipe.Flush();
                }
                catch (Exception ex) when (ex is IOException or ObjectDisposedException)
                {
                    // The other side is gone; what it had asked for goes on.
                }
            }
        }
    }

    private sealed class SentProgress(LineSender sender) : IProgress<InstallProgress>
    {
        public void Report(InstallProgress value) => sender.Send(string.Create(
            CultureInfo.InvariantCulture,
            $"P\t{(int)value.Stage}\t{value.Fraction}\t{value.DoneBytes}\t{value.TotalBytes}\t{value.BytesPerSecond}\t{value.Attempt}"));
    }
}
