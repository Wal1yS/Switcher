using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

internal sealed class ClipboardSnapshot : IDisposable
{
    private const uint UnicodeText = 13;
    private static readonly uint OlePrivate = Native.RegisterClipboardFormat("Ole Private Data");
    private static readonly uint DataObject = Native.RegisterClipboardFormat("DataObject");
    private static readonly uint FileContents = Native.RegisterClipboardFormat("FileContents");
    private static readonly uint ChromiumData = Native.RegisterClipboardFormat("Chromium Web Custom MIME Data Format");
    private static readonly uint VisualStudioLine = Native.RegisterClipboardFormat("VisualStudioEditorOperationsLineCutCopyClipboardTag");
    private static readonly uint MsdevLine = Native.RegisterClipboardFormat("MSDEVLineSelect");
    private static readonly uint History = Native.RegisterClipboardFormat("CanIncludeInClipboardHistory");
    private static readonly uint Cloud = Native.RegisterClipboardFormat("CanUploadToCloudClipboard");
    private readonly Dictionary<uint, IntPtr> formats = new Dictionary<uint, IntPtr>();

    internal uint Sequence { get; private set; }

    internal static ClipboardSnapshot Capture(IntPtr window)
    {
        if (!Native.OpenClipboard(window))
            return null;

        var snapshot = new ClipboardSnapshot();
        bool complete = false;
        try
        {
            uint format = 0;
            while (true)
            {
                Native.SetLastError(0);
                format = Native.EnumClipboardFormats(format);
                if (format == 0)
                {
                    if (Marshal.GetLastWin32Error() != 0)
                        return null;
                    break;
                }
                // OLE uses these formats to locate its live object, not as payload.
                if (format == OlePrivate || format == DataObject)
                    continue;
                if (format == 0x80 || (format >= 0x200 && format < 0x400) || format == FileContents)
                    return null;
                IntPtr original = Native.GetClipboardData(format);
                if (original == IntPtr.Zero)
                    return null;
                uint duplicateFormat = format >= 0x82 && format <= 0x83 ? format - 0x80 : format;
                IntPtr copy = GetMediumType(format) == TYMED.TYMED_ENHMF
                    ? Native.CopyEnhMetaFile(original, null)
                    : Native.OleDuplicateData(original, (ushort)duplicateFormat, 0);
                if (copy == IntPtr.Zero)
                    return null;
                snapshot.formats.Add(format, copy);
            }
            snapshot.Sequence = Native.GetClipboardSequenceNumber();
            complete = true;
            return snapshot;
        }
        finally
        {
            Native.CloseClipboard();
            if (!complete)
                snapshot.Dispose();
        }
    }

    internal static bool ReadSelection(IntPtr window, uint previous, uint process, out uint sequence, out string text)
    {
        sequence = previous;
        text = null;
        if (!Native.OpenClipboard(window))
            return false;
        try
        {
            uint ownerProcess;
            Native.GetWindowThreadProcessId(Native.GetClipboardOwner(), out ownerProcess);
            if (Native.GetClipboardSequenceNumber() == previous || ownerProcess != process)
                return false;

            if (Native.GetClipboardData(VisualStudioLine) == IntPtr.Zero &&
                Native.GetClipboardData(MsdevLine) == IntPtr.Zero && !IsChromiumEmptySelection())
                text = ReadUnicode(Native.GetClipboardData(UnicodeText), 0);
            sequence = Native.GetClipboardSequenceNumber();
            return true;
        }
        finally { Native.CloseClipboard(); }
    }

    private static bool IsChromiumEmptySelection()
    {
        // Chromium stores the VS Code/Monaco clipboard metadata as UTF-16 in a binary format.
        string metadata = ReadUnicode(Native.GetClipboardData(ChromiumData), 32768);
        return metadata != null && metadata.Contains("vscode-editor-data") &&
            metadata.Contains("\"isFromEmptySelection\":true");
    }

    private static string ReadUnicode(IntPtr memory, int limit)
    {
        if (memory == IntPtr.Zero)
            return null;
        ulong bytes = Native.GlobalSize(memory).ToUInt64();
        if (bytes < 2)
            return null;
        int length = (int)Math.Min(bytes / 2, (ulong)(limit == 0 ? int.MaxValue / 2 : limit));
        IntPtr pointer = Native.GlobalLock(memory);
        if (pointer == IntPtr.Zero)
            return null;
        try
        {
            if (limit == 0)
            {
                int end = 0;
                while (end < length && Marshal.ReadInt16(pointer, end * 2) != 0)
                    end++;
                length = end;
            }
            return Marshal.PtrToStringUni(pointer, length);
        }
        finally { Native.GlobalUnlock(memory); }
    }

    internal static bool WriteReplacement(IntPtr window, string text, ref uint expected)
    {
        char[] chars = (text + "\0").ToCharArray();
        IntPtr data = Native.GlobalAlloc(2, new UIntPtr(checked((uint)chars.Length * 2)));
        if (data == IntPtr.Zero)
            return false;
        try
        {
            IntPtr pointer = Native.GlobalLock(data);
            if (pointer == IntPtr.Zero)
                return false;
            try { Marshal.Copy(chars, 0, pointer, chars.Length); }
            finally { Native.GlobalUnlock(data); }

            if (!Native.OpenClipboard(window))
                return false;
            try
            {
                if (Native.GetClipboardSequenceNumber() != expected || !Native.EmptyClipboard())
                    return false;
                WritePrivacyFlag(History);
                WritePrivacyFlag(Cloud);
                bool written = Native.SetClipboardData(UnicodeText, data) != IntPtr.Zero;
                expected = Native.GetClipboardSequenceNumber();
                if (written)
                    data = IntPtr.Zero;
                return written;
            }
            finally { Native.CloseClipboard(); }
        }
        finally { Free(UnicodeText, data); }
    }

    private static void WritePrivacyFlag(uint format)
    {
        if (format == 0)
            return;
        IntPtr data = Native.GlobalAlloc(0x42, new UIntPtr(4));
        if (data != IntPtr.Zero && Native.SetClipboardData(format, data) == IntPtr.Zero)
            Free(format, data);
    }

    internal bool TryRestore(IntPtr window, uint expected, bool ownsClipboard = false)
    {
        if (!Native.OpenClipboard(window))
            return false;
        try
        {
            // Windows can advance the sequence when it synthesizes another format for paste.
            if (ownsClipboard ? Native.GetClipboardOwner() != window
                : Native.GetClipboardSequenceNumber() != expected)
                return true; // Another application has supplied newer clipboard contents.
            if (!Native.EmptyClipboard())
                return false;
            foreach (var entry in formats)
            {
                if (Native.SetClipboardData(entry.Key, entry.Value) == IntPtr.Zero)
                    Free(entry.Key, entry.Value);
            }
            formats.Clear();
            return true;
        }
        finally { Native.CloseClipboard(); }
    }

    public void Dispose()
    {
        foreach (var entry in formats)
            Free(entry.Key, entry.Value);
        formats.Clear();
    }

    private static void Free(uint format, IntPtr data)
    {
        if (data == IntPtr.Zero)
            return;
        var medium = new STGMEDIUM { tymed = GetMediumType(format), unionmember = data };
        Native.ReleaseStgMedium(ref medium);
    }

    private static TYMED GetMediumType(uint format)
    {
        switch (format)
        {
            case 2: case 9: case 0x82: return TYMED.TYMED_GDI;
            case 3: case 0x83: return TYMED.TYMED_MFPICT;
            case 14: case 0x8E: return TYMED.TYMED_ENHMF;
            default: return TYMED.TYMED_HGLOBAL;
        }
    }
}
