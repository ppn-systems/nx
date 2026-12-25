// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.IO.Pipes;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Logging;

namespace Nx.Shell.Platform;

/// <summary>
/// One running app per user and data directory. The first start holds a lock file, which the system releases when the
/// process ends however it ends, and listens on a local named pipe of the current user; a later start asks it over that
/// pipe to show its window.
/// </summary>
public sealed class SingleInstance : IDisposable
{
    private static readonly TimeSpan s_answerWait = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan s_retryPause = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan s_askPause = TimeSpan.FromMilliseconds(50);

    private readonly FileStream _lock;
    private readonly CancellationTokenSource _stop = new();
    private readonly Lock _gate = new();
    private readonly Task _listening;
    private Action? _show;
    private bool _isShowAwaited;

    private SingleInstance(string lockPath, string pipeName)
    {
        // Throws IOException while another process holds it.
        _lock = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        CancellationToken stop = _stop.Token;
        _listening = Task.Run(() => this.ListenAsync(pipeName, stop), CancellationToken.None);
    }

    /// <summary>Decides whether this start goes on. It does not while another one holds the directory.</summary>
    /// <param name="directory">The data directory of the app.</param>
    /// <param name="isShowcase">The demo is not limited.</param>
    /// <param name="instance">The lock of this start, to be disposed when the app ends; none for the demo.</param>
    /// <returns><see langword="false"/> after the running app was asked to show itself, or did not answer in time.</returns>
    public static bool TryStart(string directory, bool isShowcase, out SingleInstance? instance)
        => TryStart(directory, isShowcase, s_answerWait, out instance);

    // The wait for the running app's answer is a parameter so that a test that expects one can outlast a busy machine.
    internal static bool TryStart(string directory, bool isShowcase, TimeSpan answerWait, out SingleInstance? instance)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);

        instance = null;
        if (isShowcase)
        {
            return true;
        }

        _ = Directory.CreateDirectory(directory);
        string pipeName = PipeName(Environment.UserName, directory);
        try
        {
            instance = new SingleInstance(Path.Combine(directory, "instance.lock"), pipeName);
            return true;
        }
        catch (IOException)
        {
            _ = AskUntilAnsweredAsync(limit => AskOnceAsync(pipeName, limit), answerWait).GetAwaiter().GetResult();
            return false;
        }
    }

    /// <summary>Sets what shows the window. A request that came before is answered at once.</summary>
    /// <param name="show">Invoked on a background thread.</param>
    public void OnShowRequested(Action show)
    {
        ArgumentNullException.ThrowIfNull(show);

        bool isAwaited;
        lock (_gate)
        {
            _show = show;
            isAwaited = _isShowAwaited;
            _isShowAwaited = false;
        }

        if (isAwaited)
        {
            show();
        }
    }

    /// <summary>Stops listening and releases the lock.</summary>
    public void Dispose()
    {
        if (_stop.IsCancellationRequested)
        {
            return;
        }

        _stop.Cancel();

        // WaitAny does not throw what a listener that failed threw.
        _ = Task.WaitAny([_listening], s_answerWait);
        _stop.Dispose();
        _lock.Dispose();
    }

    // Short, because a pipe is a socket file on macOS, where a long path is refused.
    internal static string PipeName(string userName, string directory)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(userName + "\n" + Path.GetFullPath(directory)));
        return "nx-" + Convert.ToHexStringLower(hash.AsSpan(0, 8));
    }

    // A caller can reach the listener in the moment it closes, between two callers: its connection ends without an
    // answer, and only asking again reaches the next one. The token carries the whole wait, pauses included.
    internal static async Task<bool> AskUntilAnsweredAsync(Func<CancellationToken, Task<bool>> ask, TimeSpan wait)
    {
        using CancellationTokenSource limit = new(wait);
        try
        {
            while (true)
            {
                try
                {
                    if (await ask(limit.Token).ConfigureAwait(false))
                    {
                        return true;
                    }
                }
                catch (Exception ex) when (ex is IOException or TimeoutException
                    || (ex is SocketException socket && socket.SocketErrorCode != SocketError.AccessDenied))
                {
                    // The connection broke before the answer: the same as no answer.
                }

                await Task.Delay(s_askPause, limit.Token).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or SocketException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static async Task<bool> AskOnceAsync(string pipeName, CancellationToken limit)
    {
        NamedPipeClientStream pipe = new(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        await using (pipe.ConfigureAwait(false))
        {
            await pipe.ConnectAsync(limit).ConfigureAwait(false);
            if (OperatingSystem.IsWindows())
            {
                ForegroundHandOver.ToServerOf(pipe.SafePipeHandle);
            }

            byte[] message = [1];
            await pipe.WriteAsync(message, limit).ConfigureAwait(false);
            return await pipe.ReadAsync(message, limit).ConfigureAwait(false) == 1;
        }
    }

    private async Task ListenAsync(string pipeName, CancellationToken stop)
    {
        bool isFailureLogged = false;
        while (!stop.IsCancellationRequested)
        {
            try
            {
                NamedPipeServerStream pipe = new(
                    pipeName,
                    PipeDirection.InOut,
                    1,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await using (pipe.ConfigureAwait(false))
                {
                    await pipe.WaitForConnectionAsync(stop).ConfigureAwait(false);
                    await this.AnswerAsync(pipe, stop).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
                // Stopped, or a caller that stayed silent: the loop's condition tells them apart.
            }
            catch (Exception ex) when (ex is IOException or SocketException or UnauthorizedAccessException)
            {
                // A socket file on Unix that cannot be bound: tried again, and said once. The type only: no path.
                if (!isFailureLogged)
                {
                    isFailureLogged = true;
                    Logger.TryGet(LogEventLevel.Warning, "SingleInstance")?.Log(this, "The pipe cannot be opened: {Failure}", ex.GetType().Name);
                }

                await Task.Delay(s_retryPause, stop).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
        }
    }

    private async Task AnswerAsync(NamedPipeServerStream pipe, CancellationToken stop)
    {
        using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        limit.CancelAfter(s_answerWait);
        byte[] message = new byte[1];
        if (await pipe.ReadAsync(message, limit.Token).ConfigureAwait(false) != 1)
        {
            return;
        }

        Action? show;
        lock (_gate)
        {
            show = _show;
            _isShowAwaited = show is null;
        }

        show?.Invoke();
        await pipe.WriteAsync(message, limit.Token).ConfigureAwait(false);

        // Until the caller has read the answer and left, so that closing the pipe cannot take it back.
        _ = await pipe.ReadAsync(message, limit.Token).ConfigureAwait(false);
    }
}
