// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Sessions;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Identity;
using Nx.Socket.Identity.Compliance;
using Nx.Socket.Identity.Sessions;
using Nx.Web.Pages.Organization;
using Nx.Web.ViewModels.Screens.AuditLog;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests.AuditLog;

/// <summary>What an entry says about the fields that were changed, and about values that stand for none.</summary>
public sealed class AuditFieldNameTests
{
    // The guard: a name the server can write has a word in both languages.
    [Theory]
    [InlineData("Resources/Strings.resx")]
    [InlineData("Resources/Strings.en.resx")]
    public void EveryFieldName_HasAWord(string file)
    {
        Dictionary<string, string> texts = XDocument.Parse(PortalAssets.ReadSource(file)).Root!.Elements("data")
            .ToDictionary(static d => d.Attribute("name")!.Value, static d => d.Element("value")!.Value, StringComparer.Ordinal);
        AuditFieldName[] names =
        [
            .. typeof(AuditFieldName).GetFields(BindingFlags.Public | BindingFlags.Static).Select(static f => (AuditFieldName)f.GetValue(null)!),
        ];
        Assert.NotEmpty(names);

        Assert.Empty(names
            .Where(f => AuditText.ValueKey(f.Action, AuditDetailKeys.Fields, f.Name) is not { } key || string.IsNullOrWhiteSpace(texts.GetValueOrDefault(key)))
            .Select(static f => $"{f.Action}: {f.Name}"));
    }

    [Theory]
    [InlineData("vi-VN", AuditAction.StaffRecordChanged, "{\"fields\":[\"birthDate\",\"account\",\"shoeSize\"]}", "Ngày sinh, Tài khoản, shoeSize")]
    [InlineData("en-US", AuditAction.StaffRecordChanged, "{\"fields\":[\"birthDate\",\"account\",\"shoeSize\"]}", "Date of birth, Account, shoeSize")]
    [InlineData("vi-VN", AuditAction.MemberUpdatedByAdmin, "{\"fields\":[\"displayName\",\"email\"]}", "Tên hiển thị, Email")]
    [InlineData("en-US", AuditAction.StaffRecordChanged, "{\"fields\":[\"name\",\"email\"]}", "Full name, Contact e-mail")]
    [InlineData("en-US", AuditAction.StaffFileChanged, "{\"fields\":[\"name\",\"kind\",\"link\"]}", "File name, Kind of paper, Linked contract or event")]
    public async Task Panel_NamesTheChangedFieldsInTheReadersLanguage(string language, AuditAction action, string detail, string expected)
    {
        IReadOnlyList<string> lines = await PanelAsync(language, action, detail).ConfigureAwait(true);

        Assert.Contains(expected, lines);
    }

    // The first page of the rooms read under supervision has no room to start after.
    [Theory]
    [InlineData("vi-VN", "{\"count\":3,\"afterRoomId\":null}")]
    [InlineData("en-US", "{\"count\":3,\"afterRoomId\":\"00000000-0000-0000-0000-000000000000\"}")]
    public async Task Panel_GivesNoLineToNothing(string language, string detail)
    {
        IReadOnlyList<string> lines = await PanelAsync(language, AuditAction.ChatOverseeRoomsListed, detail).ConfigureAwait(true);

        Assert.Contains("3", lines);
        Assert.DoesNotContain(lines, static l => l is "null" or "00000000-0000-0000-0000-000000000000" or "—");
    }

    [Theory]
    [InlineData(AuditAction.StaffRetentionChanged, "{\"before\":0,\"after\":24}", "— → 24")]
    [InlineData(AuditAction.StaffRetentionChanged, "{\"before\":24,\"after\":0}", "24 → —")]
    [InlineData(AuditAction.CustomRoleUpserted, "{\"inherits\":[]}", "—")]
    public async Task Panel_MarksAnEmptyValueWithADash(AuditAction action, string detail, string expected)
    {
        IReadOnlyList<string> lines = await PanelAsync("en-US", action, detail).ConfigureAwait(true);

        Assert.Contains(expected, lines);
    }

    // The newest page is asked for as "before the greatest number", and an empty page has no first or last message.
    [Theory]
    [InlineData("{\"beforeSeq\":9223372036854775807,\"limit\":50,\"fromSeq\":0,\"toSeq\":0,\"count\":0}", new[] { "limit", "count" })]
    [InlineData("{\"beforeSeq\":41,\"limit\":50,\"fromSeq\":1,\"toSeq\":40,\"count\":40}", new[] { "beforeSeq", "limit", "fromSeq", "toSeq", "count" })]
    public void Detail_OfARoomRead_LeavesOutTheCursorsThatStandForNone(string detail, string[] keys)
        => Assert.Equal(keys, AuditDetailReader.Parse(detail).Select(static i => i.Key));

    [Fact]
    public void AChangedFile_CallsItsKindByOneName()
        => Assert.Equal(
            AuditText.ValueKey(AuditAction.StaffFileChanged, AuditDetailKeys.Fields, AuditFieldName.FileKind.Name),
            AuditText.LabelKey(AuditAction.StaffFileChanged, AuditDetailKeys.FileKind));

    // The texts of the values in the panel of one entry, each as drawn.
    private static async Task<IReadOnlyList<string>> PanelAsync(string language, AuditAction action, string detail)
    {
        CultureInfo culture = CultureInfo.CurrentCulture;
        CultureInfo uiCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        try
        {
            ISocketSession client = FakeSocketSessionFactory.NewSession();
            _ = client.DeviceSessions.AuthenticateSessionAsync(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(new SessionAuthOutcome(
                    OpStatus.Ok, IdentityAuthFailure.None, "nxs_rotated", Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), "Owner", [AdminPermissions.AuditRead])));
            DateTimeOffset now = new(2026, 3, 11, 5, 0, 0, TimeSpan.Zero);
            AuditEntrySnapshot entry = new(
                Guid.CreateVersion7(), now.ToUnixTimeMilliseconds(), action, Guid.CreateVersion7(), "Lê An",
                AuditTargetKind.None, Guid.Empty, Guid.Empty, string.Empty, detail);
            _ = client.Compliance.ReadAuditLogAsync(Arg.Any<AuditLogFilter>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(new AuditLogPage(OpStatus.Ok, [entry], false, new PagedTotal(1, false))));
            FakeSocketSessionFactory factory = new();
            factory.Enqueue(client);
            FakeTimeProvider time = new(now);
            AdminSession admin = await PortalPageHarness.SignInAsync(factory, Guid.CreateVersion7(), time).ConfigureAwait(true);
            await using ConfiguredAsyncDisposable adminScope = admin.ConfigureAwait(true);
            RecordingJs js = new();
            ServiceCollection services = PortalPageHarness.Services(admin, time, new FixedNavigation("audit"), js, "Resources");
            ServiceProvider provider = services.BuildServiceProvider();
            await using ConfiguredAsyncDisposable providerScope = provider.ConfigureAwait(true);
            using DomRenderer page = new(provider, js);

            await page.ShowAsync<Audit>().ConfigureAwait(true);
            await PortalPageHarness.UntilAsync(async () => await page.FindAsync(static n => n.HasClass("act-detail")).ConfigureAwait(true) is not null).ConfigureAwait(true);
            await page.ClickAsync((await page.FindAsync(static n => n.HasClass("act-detail")).ConfigureAwait(true))!).ConfigureAwait(true);

            IReadOnlyList<DomNode> nodes = await page.NodesAsync().ConfigureAwait(true);
            return [.. nodes.Where(static n => n.Tag == "dd").Select(static n => n.Text.Trim())];
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
            CultureInfo.CurrentUICulture = uiCulture;
        }
    }
}
