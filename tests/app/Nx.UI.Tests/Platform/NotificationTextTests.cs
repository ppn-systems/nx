// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Threading.Tasks;
using Nx.Desktop.Notifications;
using Nx.UI.Core.Workspace;
using Nx.UI.Storage.Preferences;
using Xunit;

namespace Nx.UI.Tests.Platform;

public sealed class NotificationTextTests
{
    [Theory]
    [InlineData("Dạ em gửi <b>&\nhai dòng", "Dạ em gửi <b>&\nhai dòng")]
    [InlineData("chào \U0001F600 nhé", "chào \U0001F600 nhé")]
    [InlineData("a\u0000b\u0008c", "a b c")]
    public void Showable_KeepsWhatXmlCanHold_AndReplacesTheRest(string text, string expected)
        => Assert.Equal(expected, PackageDesktopNotifier.Showable(text));

    [Fact]
    public void Showable_HalfOfAPair_IsReplaced()
        => Assert.Equal("a b ", PackageDesktopNotifier.Showable("a" + '\uD83D' + "b" + '\uDE00'));

    [Fact]
    public async Task PreferencesStoredBeforeTheSwitchExisted_ShowTheTextAndKeepRunning()
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".json");
        await File.WriteAllTextAsync(path, """{ "StartOnSystemStartup": false, "CloseToTray": false, "LockOnIdle": true }""").ConfigureAwait(true);
        try
        {
            UserPreferences loaded = await new JsonFileUserPreferencesStore(path).LoadAsync().ConfigureAwait(true);

            Assert.True(loaded.LockOnIdle);
            Assert.False(loaded.QuitsOnClose);
            Assert.Null(loaded.StartsWithSystem);
            Assert.False(loaded.HideMessageInNotification);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
