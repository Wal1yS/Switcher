using System;
using System.ComponentModel;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        try
        {
            if (args.Length != 0 && args[0] == "--uninstall")
            {
                Startup.SetEnabled(false);
                return;
            }
            if (args.Length != 0 && args[0] == "--install")
                Startup.SetEnabled(true);

            bool firstInstance;
            using (var instance = new Mutex(true, @"Local\LayoutSwitcher.AltShift", out firstInstance))
            {
                if (!firstInstance)
                    return;
                Application.EnableVisualStyles();
                using (var switcher = new Switcher())
                    Application.Run(switcher);
            }
        }
        catch (Exception error)
        {
            MessageBox.Show(error.Message, "Switcher", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}

internal static class Startup
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "LayoutSwitcher";
    private static string Command { get { return "\"" + Application.ExecutablePath + "\""; } }

    internal static bool IsEnabled()
    {
        using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKey))
            return key != null && string.Equals(key.GetValue(ValueName) as string, Command,
                StringComparison.OrdinalIgnoreCase);
    }

    internal static void SetEnabled(bool enabled)
    {
        using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKey))
        {
            if (enabled)
                key.SetValue(ValueName, Command, RegistryValueKind.String);
            else
                key.DeleteValue(ValueName, false);
        }
    }
}

internal sealed class Switcher : ApplicationContext
{
    private readonly Control dispatcher;
    private readonly IntPtr clipboardWindow;
    private readonly NotifyIcon tray;
    private readonly Icon trayIcon;
    private readonly ContextMenuStrip menu;
    private readonly Native.HookProc keyboardProc, mouseProc;
    private IntPtr keyboardHook, mouseHook;
    private int modifiers, activity;
    private bool eligible, chord, altReleasedFirst, working, exiting;
    private Target original;

    internal Switcher()
    {
        dispatcher = new Control();
        clipboardWindow = dispatcher.Handle;
        keyboardProc = OnKeyboard;
        mouseProc = OnMouse;
        IntPtr module = Native.GetModuleHandle(null);
        keyboardHook = Native.SetWindowsHookEx(13, keyboardProc, module, 0);
        if (keyboardHook == IntPtr.Zero)
            throw new Win32Exception();
        mouseHook = Native.SetWindowsHookEx(14, mouseProc, module, 0);
        if (mouseHook == IntPtr.Zero)
        {
            var error = new Win32Exception();
            Native.UnhookWindowsHookEx(keyboardHook);
            throw error;
        }

        menu = new ContextMenuStrip();
        var autostart = new ToolStripMenuItem("Запускать при входе в Windows");
        autostart.Click += delegate
        {
            try { Startup.SetEnabled(!Startup.IsEnabled()); }
            catch (Exception error) { MessageBox.Show(error.Message, "Switcher"); }
        };
        menu.Opening += delegate { autostart.Checked = Startup.IsEnabled(); };
        menu.Items.Add(autostart);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Выход", null, delegate
        {
            exiting = true;
            if (!working)
                ExitThread();
        });
        trayIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        tray = new NotifyIcon {
            Icon = trayIcon ?? SystemIcons.Application, Text = "Switcher · Alt+Shift",
            ContextMenuStrip = menu, Visible = true
        };
    }

    private IntPtr OnKeyboard(int code, IntPtr message, IntPtr data)
    {
        if (code >= 0)
        {
            var key = (Native.KeyboardEvent)Marshal.PtrToStructure(data, typeof(Native.KeyboardEvent));
            int kind = message.ToInt32();
            // Windows can synthesize a Ctrl release during a layout switch even
            // while Shift is still held (scan 0x21D is the synthetic Ctrl code).
            bool layoutControlRelease = key.Key == 0xA2 && key.Scan == 0x21D && (key.Flags & 0x80) != 0;
            if (!layoutControlRelease && key.ExtraInfo != Native.OwnInput &&
                (kind == Native.KeyDown || kind == Native.SysKeyDown ||
                kind == Native.KeyUp || kind == Native.SysKeyUp))
                ObserveKey(key.Key, kind == Native.KeyDown || kind == Native.SysKeyDown);
        }
        return Native.CallNextHookEx(keyboardHook, code, message, data);
    }

    private IntPtr OnMouse(int code, IntPtr message, IntPtr data)
    {
        // Button presses, releases and scrolling can move the selection in the same control.
        if (code >= 0 && message.ToInt32() >= 0x0201 && message.ToInt32() <= 0x020E)
        {
            activity++;
            eligible = false;
        }
        return Native.CallNextHookEx(mouseHook, code, message, data);
    }

    private void ObserveKey(int key, bool down)
    {
        int bit;
        switch (key)
        {
            case Native.LeftShift: bit = 1; break;
            case Native.RightShift: bit = 2; break;
            case Native.LeftAlt: bit = 4; break;
            case Native.RightAlt: bit = 8; break;
            default:
                // A trailing key-up (including the Ctrl release Windows may emit when
                // switching layouts) cannot change the selection on its own.
                if (!down && modifiers == 0)
                    return;
                activity++;
                eligible = false;
                return;
        }
        activity++;
        if (down)
        {
            if (modifiers == 0)
            {
                eligible = !Native.IsDown(Native.ControlKey) && !Native.IsDown(Native.LeftWin) &&
                    !Native.IsDown(Native.RightWin);
                chord = false;
                altReleasedFirst = false;
                if (eligible)
                    original = Target.Read();
            }
            modifiers |= bit;
            chord |= (modifiers & 3) != 0 && (modifiers & 12) != 0;
        }
        else
        {
            modifiers &= ~bit;
            altReleasedFirst |= chord && eligible && (bit & 12) != 0 && (modifiers & 3) != 0;
            if (modifiers == 0 && chord && eligible && !exiting && original.Layout != IntPtr.Zero)
            {
                Target target = original;
                int version = activity;
                bool cancelMenu = altReleasedFirst;
                dispatcher.BeginInvoke((Action)(() => ConvertSelection(target, version, cancelMenu)));
                eligible = false;
            }
        }
    }

    private bool StillCurrent(Target target, int version)
    {
        return !exiting && activity == version && target.SameWindow(Target.Read()) &&
            !Native.IsDown(1) && !Native.IsDown(2);
    }

    private async void ConvertSelection(Target target, int version, bool cancelMenu)
    {
        // Give Windows the original key releases before checking the new layout.
        await Task.Delay(25);
        if (!StillCurrent(target, version))
            return;
        if (cancelMenu)
        {
            // Releasing Alt before Shift can put Win32 into keyboard menu mode.
            Native.PostMessage(target.Window, 0x001F, IntPtr.Zero, IntPtr.Zero);
            await Task.Delay(20);
            if (!StillCurrent(target, version))
                return;
        }

        IntPtr destination = Target.Read().Layout;
        for (int attempt = 0; destination == target.Layout && attempt < 4; attempt++)
        {
            await Task.Delay(20);
            if (!StillCurrent(target, version))
                return;
            destination = Target.Read().Layout;
        }
        if (destination == target.Layout)
        {
            IntPtr next = KeyboardLayout.Next(target.Layout);
            if (next == IntPtr.Zero || !Native.PostMessage(target.Focus, 0x0050, new IntPtr(2), next))
                return;
            for (int attempt = 0; destination == target.Layout && attempt < 10; attempt++)
            {
                await Task.Delay(20);
                if (!StillCurrent(target, version))
                    return;
                destination = Target.Read().Layout;
            }
        }
        if (working || destination == IntPtr.Zero || destination == target.Layout)
            return;

        working = true;
        try
        {
            await ReplaceText(target, destination, version);
        }
        finally
        {
            working = false;
            if (exiting)
                ExitThread();
        }
    }

    private async Task ReplaceText(Target target, IntPtr destination, int version)
    {
        ClipboardSnapshot snapshot = null;
        for (int attempt = 0; attempt < 4 && snapshot == null; attempt++)
        {
            if (!StillCurrent(target, version))
                return;
            snapshot = ClipboardSnapshot.Capture(clipboardWindow);
            if (snapshot == null)
                await Task.Delay(20);
        }
        using (snapshot)
        {
            if (snapshot == null || !StillCurrent(target, version) ||
                Native.GetClipboardSequenceNumber() != snapshot.Sequence || !Native.SendControlShortcut(0x43))
                return;

            uint sequence = snapshot.Sequence;
            bool ownsClipboard = false;
            for (int attempt = 0; attempt < 20; attempt++)
            {
                await Task.Delay(20);
                string text;
                if (ClipboardSnapshot.ReadSelection(clipboardWindow, snapshot.Sequence, target.Process,
                    out sequence, out text))
                {
                    if (!StillCurrent(target, version) || Target.Read().Layout != destination ||
                        string.IsNullOrEmpty(text))
                        break;
                    string converted = KeyboardLayout.Convert(text, target.Layout, destination);
                    if (converted != text && StillCurrent(target, version))
                    {
                        ownsClipboard = ClipboardSnapshot.WriteReplacement(clipboardWindow, converted, ref sequence);
                        if (ownsClipboard && Native.SendControlShortcut(0x56))
                            await Task.Delay(200);
                    }
                    break;
                }
            }

            if (sequence != snapshot.Sequence)
            {
                for (int attempt = 0; attempt < 20; attempt++)
                {
                    if (snapshot.TryRestore(clipboardWindow, sequence, ownsClipboard))
                        break;
                    await Task.Delay(25);
                }
            }
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Native.UnhookWindowsHookEx(keyboardHook);
            Native.UnhookWindowsHookEx(mouseHook);
            tray.Dispose();
            if (trayIcon != null)
                trayIcon.Dispose();
            menu.Dispose();
            dispatcher.Dispose();
        }
        base.Dispose(disposing);
    }

    private struct Target
    {
        internal IntPtr Window, Focus, Layout;
        internal uint Process;

        internal static Target Read()
        {
            IntPtr window = Native.GetForegroundWindow();
            if (window == IntPtr.Zero)
                return default(Target);
            uint process;
            uint thread = Native.GetWindowThreadProcessId(window, out process);
            if (thread == 0)
                return default(Target);
            var info = new Native.GuiThreadInfo { Size = Marshal.SizeOf(typeof(Native.GuiThreadInfo)) };
            IntPtr focus = Native.GetGUIThreadInfo(thread, ref info) && info.Focus != IntPtr.Zero
                ? info.Focus : window;
            return new Target { Window = window, Focus = focus, Process = process,
                Layout = Native.GetKeyboardLayout(thread) };
        }

        internal bool SameWindow(Target other)
        {
            return Window == other.Window && Focus == other.Focus && Process == other.Process;
        }
    }
}
