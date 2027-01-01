// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Shell.Push;
using Nx.Shell.Services.Session;
using Nx.Socket.Identity.Members;
using Nx.UI.Core.Platform.Abstractions;
using Nx.UI.Tests.Fixtures;
using Xunit;

namespace Nx.UI.Tests.Session;

/// <summary>A session with a temporary password asks the server for nothing on its own until the password is changed.</summary>
[Collection("Headless")] // The push token source is process-wide.
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources; sessions are disposed via await using.")]
public sealed class RequiredPasswordSessionTests
{
    [Fact]
    public async Task PushRegistration_WaitsForTheNewPassword()
    {
        TaskCompletionSource tokenAsked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        IPushTokenSource source = Substitute.For<IPushTokenSource>();
#pragma warning disable CA2012 // NSubstitute configuration call; the value task is completed.
        _ = source.GetTokenAsync(Arg.Any<CancellationToken>()).Returns(call =>
        {
            _ = tokenAsked.TrySetResult();
            return ValueTask.FromResult<string?>(null);
        });
#pragma warning restore CA2012
        IPushTokenSource previous = PushRegistrationHost.TokenSource;
        PushRegistrationHost.TokenSource = source;
        try
        {
            SessionHarness h = new([], mustChangePassword: true);
            await using (h.ConfigureAwait(true))
            {
                SocketWorkspaceSession account = h.Session;
                int ended = 0;
                account.PasswordChangeRequirementEnded += () => ended++;
                _ = h.Socket.DeviceSessions.ChangeOwnPasswordAsync("temporary", "chosen-password", false, Arg.Any<CancellationToken>())
                    .Returns(new PasswordWriteSnapshot(OpStatus.Ok, 0));

                Assert.True(account.IsPasswordChangeRequired);
                Assert.Empty(h.Socket.Members.ReceivedCalls());
                Assert.False(tokenAsked.Task.IsCompleted);

                (OpStatus status, _) = await account.ChangeOwnPasswordAsync("temporary", "chosen-password").ConfigureAwait(true);

                Assert.Equal(OpStatus.Ok, status);
                Assert.False(account.IsPasswordChangeRequired);
                Assert.Equal(1, ended);
                await tokenAsked.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
            }
        }
        finally
        {
            PushRegistrationHost.TokenSource = previous;
        }
    }
}
