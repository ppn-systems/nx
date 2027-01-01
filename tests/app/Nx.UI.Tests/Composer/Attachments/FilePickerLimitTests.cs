// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using NSubstitute;
using Nx.Shell.Platform.Files;
using Nx.UI.Components.Services;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Platform;
using Nx.UI.Tests.Fixtures;
using SkiaSharp;
using Xunit;

namespace Nx.UI.Tests.Composer.Attachments;

/// <summary>The file picker's size and folder limits: nothing above a limit is read in, and a folder is never packed incomplete.</summary>
[Collection("Headless")]
public sealed class FilePickerLimitTests : IDisposable
{
    private const int Limit = (int)ChatAttachmentPreview.MaxChatAttachmentBytes;

    private readonly string _directory = Directory.CreateTempSubdirectory("nx-picker-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public async Task UnknownSize_AboveLimit_IsRejected_AndExactlyAtLimit_IsAccepted()
    {
        AttachmentBatch result = await new DesktopFilePickerService(() => null)
            .ReadPickedAsync([UnsizedFile("big.bin", Limit + 1), UnsizedFile("ok.bin", Limit)], isImage: false, CancellationToken.None)
            .ConfigureAwait(true);

        Assert.Equal(AttachmentRefusals.TooLarge, result.Refusals);
        PickedMediaFile file = Assert.Single(result);
        Assert.Equal("ok.bin", file.FileName);
        Assert.Equal(Limit, file.Data.Length);
    }

    [Fact]
    public async Task AFileThatCannotBeRead_IsSaid_AndTheOthersArePicked()
    {
        IStorageFile locked = Substitute.For<IStorageFile>();
        _ = locked.Name.Returns("locked.bin");
        _ = locked.GetBasicPropertiesAsync().Returns(Task.FromResult(new StorageItemProperties(1, null, null)));
        _ = locked.OpenReadAsync().Returns(Task.FromException<Stream>(new UnauthorizedAccessException()));

        AttachmentBatch result = await new DesktopFilePickerService(() => null)
            .ReadPickedAsync([locked, UnsizedFile("ok.bin", 3)], isImage: false, CancellationToken.None)
            .ConfigureAwait(true);

        Assert.Equal(AttachmentRefusals.Unreadable, result.Refusals);
        Assert.Equal("ok.bin", Assert.Single(result).FileName);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(4UL)]
    [InlineData(100UL)]
    [InlineData(200_000UL)]
    [InlineData(400_000UL)]
    public async Task Reader_ReturnsTheExactBytes_WhateverSizeWasReported(ulong? reported)
    {
        byte[] content = new byte[200_000];
        new Random(7).NextBytes(content);
        using MemoryStream source = new(content);

        byte[]? read = await BoundedStreamReader.ReadAsync(source, reported, content.Length, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(content, read);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(4UL)]
    [InlineData(10UL)]
    public async Task Reader_OneByteAboveTheLimit_IsRefused_WhateverSizeWasReported(ulong? reported)
    {
        using MemoryStream source = new(new byte[11]);

        Assert.Null(await BoundedStreamReader.ReadAsync(source, reported, 10, CancellationToken.None).ConfigureAwait(true));
    }

    [Fact]
    public async Task Folder_AtTheFileLimit_IsPackedWhole_AndOneMoreRefusesIt()
    {
        for (int i = 0; i < 200; i++)
        {
            await File.WriteAllTextAsync(Path.Combine(_directory, $"f{i}.txt"), "x").ConfigureAwait(true);
        }

        (PickedMediaFile? zip, List<string> rejected) = await PackAsync(Folder(_directory)).ConfigureAwait(true);

        Assert.Empty(rejected);
        Assert.Equal(200, EntryNames(zip!).Count);

        await File.WriteAllTextAsync(Path.Combine(_directory, "one-more.txt"), "x").ConfigureAwait(true);

        (zip, rejected) = await PackAsync(Folder(_directory)).ConfigureAwait(true);

        Assert.Null(zip);
        Assert.Equal([FolderRejection.TooManyFiles.ToString()], rejected);
    }

    [Fact]
    public async Task Folder_AtTheByteLimit_IsPacked_AndOneMoreByteRefusesIt()
    {
        string sub = Directory.CreateDirectory(Path.Combine(_directory, "sub")).FullName;
        await File.WriteAllBytesAsync(Path.Combine(_directory, "a.bin"), new byte[Limit / 2]).ConfigureAwait(true);
        await File.WriteAllBytesAsync(Path.Combine(sub, "b.bin"), new byte[Limit - (Limit / 2)]).ConfigureAwait(true);

        (PickedMediaFile? zip, List<string> rejected) = await PackAsync(Folder(_directory)).ConfigureAwait(true);

        Assert.Empty(rejected);
        Assert.Equal(["a.bin", "sub/b.bin"], EntryNames(zip!).Order(StringComparer.Ordinal));

        await File.WriteAllBytesAsync(Path.Combine(sub, "c.bin"), [1]).ConfigureAwait(true);

        (zip, rejected) = await PackAsync(Folder(_directory)).ConfigureAwait(true);

        Assert.Null(zip);
        Assert.Equal([FolderRejection.TooLarge.ToString()], rejected);
    }

    [Fact]
    public async Task Folder_WhoseArchiveOutgrowsTheLimit_IsRefused()
    {
        byte[] incompressible = new byte[Limit];
        new Random(7).NextBytes(incompressible);
        await File.WriteAllBytesAsync(Path.Combine(_directory, "noise.bin"), incompressible).ConfigureAwait(true);

        (PickedMediaFile? zip, List<string> rejected) = await PackAsync(Folder(_directory)).ConfigureAwait(true);

        Assert.Null(zip);
        Assert.Equal([FolderRejection.TooLarge.ToString()], rejected);
    }

    [Fact]
    public async Task Folder_LinksOutOfTheFolder_AreNotFollowed()
    {
        string root = Directory.CreateDirectory(Path.Combine(_directory, "root")).FullName;
        string outside = Directory.CreateDirectory(Path.Combine(_directory, "outside")).FullName;
        await File.WriteAllTextAsync(Path.Combine(outside, "secret.txt"), "secret").ConfigureAwait(true);
        await File.WriteAllTextAsync(Path.Combine(root, "kept.txt"), "kept").ConfigureAwait(true);
        _ = File.CreateSymbolicLink(Path.Combine(root, "file-link.txt"), Path.Combine(outside, "secret.txt"));
        _ = Directory.CreateSymbolicLink(Path.Combine(root, "dir-link"), outside);

        (PickedMediaFile? zip, List<string> rejected) = await PackAsync(Folder(root)).ConfigureAwait(true);

        Assert.Empty(rejected);
        Assert.Equal(["kept.txt"], EntryNames(zip!));
    }

    [Fact]
    public async Task Folder_ProviderNamesWithSeparatorsOrDots_StayInsideTheArchive()
    {
        IStorageFolder root = Substitute.For<IStorageFolder>();
        _ = root.Name.Returns("root");
        _ = root.GetItemsAsync().Returns(_ => Items([UnsizedFile("..", 1), UnsizedFile("../../etc/passwd", 1), UnsizedFile("a\\b", 1)]));

        (PickedMediaFile? zip, _) = await PackAsync(root).ConfigureAwait(true);

        Assert.Equal(["_", ".._.._etc_passwd", "a_b"], EntryNames(zip!));
    }

    [Fact]
    public async Task Folder_NamesThatBecomeTheSame_GetDistinctEntries()
    {
        IStorageFolder sub = Substitute.For<IStorageFolder>();
        _ = sub.Name.Returns("h_i.txt");
        _ = sub.GetItemsAsync().Returns(_ => Items([UnsizedFile("inner", 1)]));
        IStorageFolder root = Substitute.For<IStorageFolder>();
        _ = root.Name.Returns("root");
        _ = root.GetItemsAsync().Returns(_ => Items(
            [UnsizedFile("h\\i.txt", 1), UnsizedFile("h_i.txt", 2), UnsizedFile("H_I.txt", 3), UnsizedFile("h_i (1).txt", 4), sub]));

        (PickedMediaFile? zip, _) = await PackAsync(root).ConfigureAwait(true);

        Assert.Equal(["h_i.txt", "h_i (1).txt", "H_I (2).txt", "h_i (1) (1).txt", "h_i (3).txt/inner"], EntryNames(zip!));
    }

    [Fact]
    public async Task SingleImagePick_ReturnsNothing_ForAnImageThatCannotBeRead()
    {
        IReadOnlyList<PickedMediaFile> bad = await PickImageFileAsync("bad.png", [1, 2, 3]).ConfigureAwait(true);
        IReadOnlyList<PickedMediaFile> good = await PickImageFileAsync("photo.jpg", Jpeg(40, 20, 1)).ConfigureAwait(true);

        Assert.Null(DesktopFilePickerService.FirstReadableImage(bad));
        Assert.Same(good[0], DesktopFilePickerService.FirstReadableImage(good));
        Assert.Null(DesktopFilePickerService.FirstReadableImage([]));
    }

    [Theory]
    [InlineData(AppLocale.Vietnamese)]
    [InlineData(AppLocale.English)]
    public void FolderRefusalTexts_ExistInBothLanguages_AndNameTheLimits(AppLocale locale)
    {
        LocalizationService loc = new() { Locale = locale };

        Assert.Contains("50 MB", loc.AttachmentFolderTooLarge, StringComparison.Ordinal);
        Assert.Contains("200", loc.Format("AttachmentFolderTooManyFiles", 200), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData((short)1)]
    [InlineData((short)6)]
    public async Task ImageSize_ComesFromTheHeader_AsTheDecodedPictureHadIt_RotatedPhotosIncluded(short orientation)
    {
        byte[] jpeg = Jpeg(40, 20, orientation);

        _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                using MemoryStream stream = new(jpeg);
                using Bitmap decoded = new(stream);

                PickedMediaFile file = Assert.Single(await PickImageFileAsync("photo.jpg", jpeg).ConfigureAwait(true));

                Assert.Equal((decoded.PixelSize.Width, decoded.PixelSize.Height), (file.ImageWidth, file.ImageHeight));
                Assert.Equal((40, 20), (file.ImageWidth, file.ImageHeight));
                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
    }

    [Fact]
    public async Task ImageSize_IsReadFromACutOffPicture_AndAnUnreadableImageIsStillPicked()
    {
        byte[] jpeg = Jpeg(40, 20, 1);

        PickedMediaFile cut = Assert.Single(await PickImageFileAsync("cut.jpg", jpeg[..^4]).ConfigureAwait(true));
        PickedMediaFile unreadable = Assert.Single(await PickImageFileAsync("bad.png", [1, 2, 3]).ConfigureAwait(true));

        Assert.Equal((40, 20), (cut.ImageWidth, cut.ImageHeight));
        Assert.Equal((0, 0), (unreadable.ImageWidth, unreadable.ImageHeight));
        Assert.Equal([1, 2, 3], unreadable.Data);
    }

    private static async Task<IReadOnlyList<PickedMediaFile>> ReadAsync(IStorageFile file)
        => await new DesktopFilePickerService(() => null).ReadPickedAsync([file], isImage: true, CancellationToken.None).ConfigureAwait(true);

    private static Task<IReadOnlyList<PickedMediaFile>> PickImageFileAsync(string name, byte[] content)
    {
        IStorageFile file = Substitute.For<IStorageFile>();
        _ = file.Name.Returns(name);
        _ = file.GetBasicPropertiesAsync().Returns(Task.FromResult(new StorageItemProperties((ulong)content.Length, null, null)));
        _ = file.OpenReadAsync().Returns(_ => Task.FromResult<Stream>(new MemoryStream(content)));
        return ReadAsync(file);
    }

    /// <summary>A JPEG with an EXIF segment that states <paramref name="orientation"/> (6 is a photo taken with the phone upright).</summary>
    private static byte[] Jpeg(int width, int height, short orientation)
    {
        using SKBitmap bitmap = new(width, height);
        using SKData encoded = bitmap.Encode(SKEncodedImageFormat.Jpeg, 90);
        byte[] jpeg = encoded.ToArray();
        byte[] exif =
        [
            0xFF, 0xE1, 0x00, 0x22, (byte)'E', (byte)'x', (byte)'i', (byte)'f', 0, 0,
            (byte)'M', (byte)'M', 0, 42, 0, 0, 0, 8,
            0, 1, 0x01, 0x12, 0, 3, 0, 0, 0, 1, 0, (byte)orientation, 0, 0, 0, 0, 0, 0,
        ];
        return [.. jpeg[..2], .. exif, .. jpeg[2..]];
    }

    private static async Task<(PickedMediaFile? Zip, List<string> Rejected)> PackAsync(IStorageFolder folder)
    {
        List<string> rejected = [];
        DesktopFilePickerService service = new(() => null, rejected.Add, folderRejectedMessage: reason => reason.ToString());
        PickedMediaFile? zip = await service.PackFolderAsync(folder, CancellationToken.None).ConfigureAwait(true);
        return (zip, rejected);
    }

    private static List<string> EntryNames(PickedMediaFile zip)
    {
        using MemoryStream stream = new(zip.Data);
        using ZipArchive archive = new(stream, ZipArchiveMode.Read);
        return [.. archive.Entries.Select(entry => entry.FullName)];
    }

    /// <summary>A file whose provider reports no size, as some cloud files on phones do.</summary>
    private static IStorageFile UnsizedFile(string name, int length)
    {
        IStorageFile file = Substitute.For<IStorageFile>();
        _ = file.Name.Returns(name);
        _ = file.GetBasicPropertiesAsync().Returns(Task.FromResult(new StorageItemProperties(null, null, null)));
        _ = file.OpenReadAsync().Returns(_ => Task.FromResult<Stream>(new MemoryStream(new byte[length])));
        return file;
    }

    /// <summary>A storage folder over a real directory, links included, as the desktop provider lists it.</summary>
    private static IStorageFolder Folder(string path)
    {
        IStorageFolder folder = Substitute.For<IStorageFolder>();
        _ = folder.Name.Returns(Path.GetFileName(path));
        _ = folder.Path.Returns(new Uri(path));
        _ = folder.GetItemsAsync().Returns(_ => Items(
        [
            .. Directory.GetDirectories(path).Select(Folder),
            .. Directory.GetFiles(path).Select(DiskFile),
        ]));
        return folder;
    }

    private static IStorageFile DiskFile(string path)
    {
        IStorageFile file = Substitute.For<IStorageFile>();
        _ = file.Name.Returns(Path.GetFileName(path));
        _ = file.Path.Returns(new Uri(path));
        _ = file.OpenReadAsync().Returns(_ => Task.FromResult<Stream>(File.OpenRead(path)));
        return file;
    }

    private static async IAsyncEnumerable<IStorageItem> Items(IReadOnlyList<IStorageItem> items)
    {
        await Task.Yield();
        foreach (IStorageItem item in items)
        {
            yield return item;
        }
    }
}
