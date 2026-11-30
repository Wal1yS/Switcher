using System;
using System.Runtime.InteropServices;

internal static class Native
{
    internal const int KeyDown = 0x0100, KeyUp = 0x0101, SysKeyDown = 0x0104, SysKeyUp = 0x0105;
    internal const int LeftShift = 0xA0, RightShift = 0xA1, LeftAlt = 0xA4, RightAlt = 0xA5;
    internal const int ControlKey = 0x11, LeftWin = 0x5B, RightWin = 0x5C;
    internal static readonly UIntPtr OwnInput = new UIntPtr(0x53574348);

    internal delegate IntPtr HookProc(int code, IntPtr message, IntPtr data);

    [StructLayout(LayoutKind.Sequential)]
    internal struct KeyboardEvent
    {
        internal int Key, Scan, Flags, Time;
        internal UIntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct GuiThreadInfo
    {
        internal int Size, Flags;
        internal IntPtr Active, Focus, Capture, MenuOwner, MoveSize, Caret;
        internal int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        internal int Type;
        internal InputData Data;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputData
    {
        [FieldOffset(0)] internal KeyboardInput Keyboard;
        // INPUT has the size and alignment of its largest union member.
        [FieldOffset(0)] internal MouseInput Mouse;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardInput
    {
        internal ushort Key, Scan;
        internal uint Flags, Time;
        internal UIntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        internal int X, Y;
        internal uint MouseData, Flags, Time;
        internal UIntPtr ExtraInfo;
    }

    internal static bool SendControlShortcut(ushort key)
    {
        Input[] inputs = {
            MakeInput(0xA2, false), MakeInput(key, false),
            MakeInput(key, true), MakeInput(0xA2, true)
        };
        uint sent = SendInput((uint)inputs.Length, inputs, Marshal.SizeOf(typeof(Input)));
        if (sent > 0 && sent < inputs.Length)
            SendInput(2, new[] { MakeInput(key, true), MakeInput(0xA2, true) }, Marshal.SizeOf(typeof(Input)));
        return sent == inputs.Length;
    }

    private static Input MakeInput(ushort key, bool up)
    {
        return new Input {
            Type = 1,
            Data = new InputData {
                Keyboard = new KeyboardInput { Key = key, Flags = up ? 2u : 0u, ExtraInfo = OwnInput }
            }
        };
    }

    internal static bool IsDown(int key)
    {
        return GetAsyncKeyState(key) < 0;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    internal static extern IntPtr GetModuleHandle(string name);
    [DllImport("user32.dll", SetLastError = true)]
    internal static extern IntPtr SetWindowsHookEx(int type, HookProc callback, IntPtr module, uint thread);
    [DllImport("user32.dll")]
    internal static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")]
    internal static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);
    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint count, Input[] inputs, int size);
    [DllImport("user32.dll")]
    internal static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]
    internal static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
    [DllImport("user32.dll")]
    internal static extern bool GetGUIThreadInfo(uint thread, ref GuiThreadInfo info);
    [DllImport("user32.dll")]
    internal static extern IntPtr GetKeyboardLayout(uint thread);
    [DllImport("user32.dll")]
    internal static extern int GetKeyboardLayoutList(int size, [Out] IntPtr[] layouts);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    internal static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    internal static extern uint MapVirtualKeyEx(uint code, uint kind, IntPtr layout);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    internal static extern int ToUnicodeEx(uint key, uint scan, byte[] state, [Out] char[] buffer,
        int size, uint flags, IntPtr layout);

    [DllImport("user32.dll")]
    internal static extern bool OpenClipboard(IntPtr owner);
    [DllImport("user32.dll")]
    internal static extern bool CloseClipboard();
    [DllImport("user32.dll")]
    internal static extern bool EmptyClipboard();
    [DllImport("user32.dll", SetLastError = true)]
    internal static extern uint EnumClipboardFormats(uint previous);
    [DllImport("user32.dll")]
    internal static extern IntPtr GetClipboardData(uint format);
    [DllImport("user32.dll")]
    internal static extern IntPtr SetClipboardData(uint format, IntPtr data);
    [DllImport("user32.dll")]
    internal static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll")]
    internal static extern IntPtr GetClipboardOwner();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    internal static extern uint RegisterClipboardFormat(string name);
    [DllImport("ole32.dll")]
    internal static extern IntPtr OleDuplicateData(IntPtr data, ushort format, uint flags);
    [DllImport("ole32.dll")]
    internal static extern void ReleaseStgMedium(ref System.Runtime.InteropServices.ComTypes.STGMEDIUM medium);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
    internal static extern IntPtr CopyEnhMetaFile(IntPtr source, string file);
    [DllImport("kernel32.dll")]
    internal static extern IntPtr GlobalAlloc(uint flags, UIntPtr bytes);
    [DllImport("kernel32.dll")]
    internal static extern IntPtr GlobalLock(IntPtr memory);
    [DllImport("kernel32.dll")]
    internal static extern bool GlobalUnlock(IntPtr memory);
    [DllImport("kernel32.dll")]
    internal static extern UIntPtr GlobalSize(IntPtr memory);
    [DllImport("kernel32.dll")]
    internal static extern void SetLastError(uint error);
}
