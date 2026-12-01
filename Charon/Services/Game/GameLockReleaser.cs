using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using Charon.Features.Tweaks;

namespace Charon.Services.Game;

/// <summary>
/// Closes this process's own hold on the game's numbered client locks (<see cref="GameLock"/>).
///
/// Adapted from BossMod's MultiboxUnlock (awgil/ffxiv_bossmod), BSD 3-Clause, Copyright (c) 2022-2024,
/// Andrew Gilewsky. The full licence is in LICENSE-BossMod.txt beside this file's feature
/// (Features/Tweaks). Changed here: the name test is <see cref="GameLock.IsNumbered"/>, the growing
/// buffer has a limit, and what was closed is returned.
/// </summary>
public static unsafe class GameLockReleaser
{
    private const int ProcessHandleInformation = 51;
    private const int ObjectNameInformation = 1;
    private const int ObjectTypeInformation = 2;
    private const uint StatusInfoLengthMismatch = 0xC0000004;

    /// <summary>
    /// Returns the short names of the locks that were closed (empty = this process holds none), or
    /// null when Windows would not list the handles. Call it on the game's main thread.
    /// </summary>
    public static IReadOnlyList<string>? Release()
    {
        if (Handles() is not { } handles)
            return null;

        var closed = new List<string>();
        foreach (var handle in handles)
        {
            // Asking for a NAME can hang on some kinds of object (BossMod's note: file objects), so
            // the type is read first and only a mutex is ever asked for its name.
            if (Query(handle, ObjectTypeInformation) != GameLock.ObjectType)
                continue;

            var name = Query(handle, ObjectNameInformation);
            if (GameLock.IsNumbered(name) && CloseHandle(handle))
                closed.Add(GameLock.ShortName(name));
        }

        return closed;
    }

    private static List<nint>? Handles()
    {
        var size = 0x8000u;
        for (var attempt = 0; attempt < 8; attempt++)
        {
            var buffer = new byte[size];
            fixed (byte* start = buffer)
            {
                uint needed;
                var status = NtQueryInformationProcess(-1, ProcessHandleInformation, start, size, &needed);
                if ((uint)status == StatusInfoLengthMismatch)
                {
                    size = Math.Max(needed, size) + 0x1000; // more can be opened before the next call
                    continue;
                }

                if (status < 0)
                    return null;

                var snapshot = (HandleSnapshot*)start;
                var entries = (HandleEntry*)(snapshot + 1);
                var handles = new List<nint>((int)snapshot->Count);
                for (var i = 0; i < (int)snapshot->Count; i++)
                    handles.Add(entries[i].Handle);
                return handles;
            }
        }

        return null;
    }

    /// <summary>The object's type or name: both answers begin with the text.</summary>
    private static string Query(nint handle, int information)
    {
        const int size = 1024;
        var buffer = stackalloc byte[size];
        uint needed;
        if (NtQueryObject(handle, information, buffer, size, &needed) < 0)
            return string.Empty;

        var text = (UnicodeString*)buffer;
        return text->Buffer == null ? string.Empty : Encoding.Unicode.GetString(text->Buffer, text->Length);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HandleSnapshot
    {
        public nint Count;
        public nint Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HandleEntry
    {
        public nint Handle;
        public nint HandleCount;
        public nint PointerCount;
        public uint GrantedAccess;
        public uint ObjectTypeIndex;
        public uint HandleAttributes;
        public uint Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct UnicodeString
    {
        public ushort Length;
        public ushort MaximumLength;
        public byte* Buffer;
    }

    [DllImport("ntdll.dll")]
    private static extern int NtQueryInformationProcess(nint process, int information, void* buffer, uint size, uint* needed);

    [DllImport("ntdll.dll")]
    private static extern int NtQueryObject(nint handle, int information, void* buffer, uint size, uint* needed);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(nint handle);
}
