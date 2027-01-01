// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Android.App;
using Android.Content;
using Android.Provider;
using Android.Webkit;
using AndroidX.Core.Content;
using Nx.Shell.Platform.Files;
using Nx.Shell.Platform.Files.Abstractions;

namespace Nx.Android.Files;

/// <summary>
/// Shows a copy through the app's <c>FileProvider</c> (a content URI with a read grant for that URI only) and saves to
/// Downloads through <c>MediaStore</c>, which needs no storage permission from API 29. Nothing is logged.
/// </summary>
public sealed class AndroidFileHandoff : IPhoneFileHandoff
{
    // Both must match AndroidManifest.xml and Resources/xml/handoff_paths.xml.
    private const string FolderName = "handoff";
    private const string AuthoritySuffix = ".handoff";

    private const string AnyType = "application/octet-stream";
    private const string PackageType = "application/vnd.android.package-archive";

    private readonly Context _context;
    private readonly Func<Activity?> _resumedActivity;

    /// <summary>Creates the handoff over the application context and the activity that is in the foreground, if any.</summary>
    public AndroidFileHandoff(Context context, Func<Activity?> resumedActivity)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(resumedActivity);
        _context = context;
        _resumedActivity = resumedActivity;
    }

    /// <inheritdoc />
    public string CopiesDirectory => Path.Combine(_context.CacheDir!.AbsolutePath, FolderName);

    /// <inheritdoc />
    public Task<bool> OpenAsync(string copyPath, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(copyPath);
        ct.ThrowIfCancellationRequested();

        // Android drops a start from the background without saying so: nothing opened, and the member is told on return.
        string type = MimeTypeOf(copyPath);
        if (_resumedActivity() is not { } activity || type == PackageType)
        {
            return Task.FromResult(false);
        }

        using Java.IO.File file = new(copyPath);
        global::Android.Net.Uri uri = FileProvider.GetUriForFile(_context, _context.PackageName + AuthoritySuffix, file)!;
        using Intent view = new(Intent.ActionView);
        _ = view.SetDataAndType(uri, type);
        _ = view.AddFlags(ActivityFlags.GrantReadUriPermission | ActivityFlags.NewTask);
        try
        {
            activity.StartActivity(view);
            return Task.FromResult(true);
        }
        catch (ActivityNotFoundException)
        {
            return Task.FromResult(false);
        }
    }

    /// <inheritdoc />
    public async Task<bool> TrySaveToDownloadsAsync(string fileName, byte[] data, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(fileName);
        ArgumentNullException.ThrowIfNull(data);
        if (!OperatingSystem.IsAndroidVersionAtLeast(29))
        {
            return false;
        }

        await Task.Run(
            () =>
            {
                // Asked again: the analyzer does not carry the check above into the lambda.
                if (OperatingSystem.IsAndroidVersionAtLeast(29))
                {
                    this.WriteDownload(fileName, data, ct);
                }
            },
            ct).ConfigureAwait(true);
        return true;
    }

    // MediaStore numbers a name that is taken; a pending entry is not shown until it is whole.
    [System.Runtime.Versioning.SupportedOSPlatform("android29.0")]
    private void WriteDownload(string fileName, byte[] data, CancellationToken ct)
    {
        ContentResolver resolver = _context.ContentResolver!;
        using ContentValues values = new();
        values.Put(MediaStore.IMediaColumns.DisplayName, fileName);
        values.Put(MediaStore.IMediaColumns.MimeType, MimeTypeOf(fileName));
        values.Put(MediaStore.IMediaColumns.RelativePath, global::Android.OS.Environment.DirectoryDownloads);
        values.Put(MediaStore.IMediaColumns.IsPending, 1);

        global::Android.Net.Uri? entry = null;
        bool written = false;
        try
        {
            entry = resolver.Insert(MediaStore.Downloads.ExternalContentUri, values)
                ?? throw new IOException("The download could not be created.");
            using (Stream stream = resolver.OpenOutputStream(entry) ?? throw new IOException("The download could not be opened."))
            {
                ct.ThrowIfCancellationRequested();
                stream.Write(data, 0, data.Length);
                stream.Flush();
            }

            using ContentValues done = new();
            done.Put(MediaStore.IMediaColumns.IsPending, 0);
            _ = resolver.Update(entry, done, null, null);
            written = true;
        }
        catch (Java.Lang.Exception ex)
        {
            // The type name only: a Java message can carry the path or the file name.
            throw new IOException("The download could not be written: " + ex.GetType().Name);
        }
        finally
        {
            if (!written && entry is not null)
            {
                _ = resolver.Delete(entry, null, null);
            }
        }
    }

    private static string MimeTypeOf(string path)
    {
        string extension = PhoneFileNames.ExtensionOf(path).TrimStart('.');
        return MimeTypeMap.Singleton?.GetMimeTypeFromExtension(extension) ?? AnyType;
    }
}
