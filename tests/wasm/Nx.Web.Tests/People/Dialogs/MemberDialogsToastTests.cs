// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Socket.Identity.Members;
using Nx.Web.Components.People.Dialogs;
using Nx.Web.ViewModels.Screens;
using Nx.Web.ViewModels.Screens.People;
using Xunit;

namespace Nx.Web.Tests.People.Dialogs;

/// <summary>Every change made from a member's dialogs says that it was made. Without resources a text is its key.</summary>
public sealed class MemberDialogsToastTests
{
    [Theory]
    [InlineData("roles", OpStatus.Ok, "Toast_MemberRolesSaved")]
    [InlineData("lock", OpStatus.Ok, "Toast_MemberLocked")]
    [InlineData("unlock", OpStatus.Ok, "Toast_MemberUnlocked")]
    [InlineData("edit", OpStatus.Ok, "Toast_MemberSaved")]
    [InlineData("reset", OpStatus.Ok, "Toast_PasswordReset")]
    [InlineData("lock", OpStatus.Forbidden, null)]
    public async Task Submit_SaysWhatWasDone_AndNothingWhenRefused(string action, OpStatus answer, string? expected)
    {
        FakeMembers fake = new();
        Guid memberId = fake.Add("An", "an@acme.vn", action == "unlock" ? Nx.Contracts.Identity.Members.MemberStatus.Disabled : Nx.Contracts.Identity.Members.MemberStatus.Active);
        _ = fake.Client.Roles.SetMemberRolesAsync(Arg.Any<Guid>(), Arg.Any<Nx.Contracts.Identity.Roles.RoleGrantWire[]>(), Arg.Any<Nx.Contracts.Identity.Roles.RoleGrantWire[]>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(answer));
        _ = fake.Client.Members.SetMemberDisabledAsync(Arg.Any<Guid>(), Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(answer));
        _ = fake.Client.Members.UpdateMemberByAdminAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(answer));
        _ = fake.Client.Members.ResetMemberPasswordAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(new PasswordWriteSnapshot(answer)));
        MembersScreen screen = await fake.ScreenAsync().ConfigureAwait(true);
        MemberRow row = FakeMembers.Row(screen, "An");
        switch (action)
        {
            case "roles":
                screen.RoleAssignment.Open(row);
                break;
            case "edit":
                screen.Edit.Open(row);
                break;
            case "reset":
                screen.Reset.Open(row);
                screen.Reset.Password = screen.Reset.PasswordRepeat = "New-Pass-123";
                break;
            default:
                screen.Lock.Open(row);
                break;
        }

        Type toastType = typeof(MemberDialogs).Assembly.GetType("Nx.Web.Services.ToastService", throwOnError: true)!;
        ServiceCollection services = new();
        _ = services.AddLogging().AddLocalization();
        _ = services.AddSingleton(new PageFolds());
        _ = services.AddSingleton(Substitute.For<Microsoft.JSInterop.IJSRuntime>());
        _ = services.AddSingleton<TimeProvider>(new FakeTimeProvider());
        _ = services.AddSingleton(toastType);
        using ServiceProvider provider = services.BuildServiceProvider();
        using ButtonRenderer renderer = new(provider, provider.GetRequiredService<ILoggerFactory>(), "lock-confirm");
        await renderer.Dispatcher.InvokeAsync(() => renderer.RenderAsync<MemberDialogs>(ParameterView.FromDictionary(new Dictionary<string, object?>
        {
            [nameof(MemberDialogs.Screen)] = screen,
        }))).ConfigureAwait(true);

        // A lock is a question with one button; the other dialogs are forms.
        await (action is "lock" or "unlock" ? renderer.ClickAsync() : renderer.SubmitAsync()).ConfigureAwait(true);

        object toasts = provider.GetRequiredService(toastType);
        IEnumerable items = (IEnumerable)toastType.GetProperty("Items")!.GetValue(toasts)!;
        string?[] keys = [.. items.Cast<object>().Select(static t => (string?)t.GetType().GetProperty("Key")!.GetValue(t))];
        Assert.Equal(expected is null ? [] : [expected], keys);
    }
}
