// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Nx.Install.Presentation;

/// <summary>Encapsulates Windows <c>ITaskbarList3</c> COM taskbar progress reporting.</summary>
[SupportedOSPlatform("windows")]
internal sealed partial class Win32TaskbarProgress : IDisposable
{
    private const uint ClsctxInprocServer = 1;
    private const int TbpfNoProgress = 0;
    private const int TbpfNormal = 2;
    private const int TbpfError = 4;

    private static readonly Guid s_clsidTaskbarList = new("56FDF344-FD6D-11d0-958A-006097C9A090");
    private static readonly Guid s_iidTaskbarList3 = new("EA1AFB91-9E28-4B86-90E9-9E9F8A5EEFAF");

    private unsafe void*** _taskbarList;

    internal unsafe Win32TaskbarProgress()
    {
        Guid clsid = s_clsidTaskbarList;
        Guid iid = s_iidTaskbarList3;
        if (CoCreateInstance(in clsid, 0, ClsctxInprocServer, in iid, out nint ptr) == 0 && ptr != 0)
        {
            _taskbarList = (void***)ptr;
            delegate* unmanaged[Stdcall]<void*, int> hrInit =
                (delegate* unmanaged[Stdcall]<void*, int>)(*_taskbarList)[3];
            _ = hrInit(_taskbarList);
        }
    }

    internal unsafe void SetProgress(nint hwnd, double progress)
    {
        if (_taskbarList == null)
        {
            return;
        }

        this.SetState(hwnd, TbpfNormal);
        delegate* unmanaged[Stdcall]<void*, nint, ulong, ulong, int> setProgressValue =
            (delegate* unmanaged[Stdcall]<void*, nint, ulong, ulong, int>)(*_taskbarList)[9];
        _ = setProgressValue(_taskbarList, hwnd, (ulong)Math.Round(progress * 1000d), 1000UL);
    }

    internal void Clear(nint hwnd) => this.SetState(hwnd, TbpfNoProgress);

    internal void SetError(nint hwnd) => this.SetState(hwnd, TbpfError);

    public unsafe void Dispose()
    {
        if (_taskbarList != null)
        {
            delegate* unmanaged[Stdcall]<void*, uint> release =
                (delegate* unmanaged[Stdcall]<void*, uint>)(*_taskbarList)[2];
            _ = release(_taskbarList);
            _taskbarList = null;
        }
    }

    private unsafe void SetState(nint hwnd, int flags)
    {
        if (_taskbarList == null)
        {
            return;
        }

        delegate* unmanaged[Stdcall]<void*, nint, int, int> setProgressState =
            (delegate* unmanaged[Stdcall]<void*, nint, int, int>)(*_taskbarList)[10];
        _ = setProgressState(_taskbarList, hwnd, flags);
    }

    [LibraryImport("ole32.dll")]
    private static partial int CoCreateInstance(in Guid rclsid, nint pUnkOuter, uint dwClsContext, in Guid riid, out nint ppv);
}
