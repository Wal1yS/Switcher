using System;
using System.Collections.Generic;
using System.Text;

internal static class KeyboardLayout
{
    internal static string Convert(string text, IntPtr source, IntPtr destination)
    {
        var characters = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int modifiers = 0; modifiers < 4; modifiers++)
        {
            byte[] state = new byte[256];
            if ((modifiers & 1) != 0)
                state[0x10] = state[Native.LeftShift] = 0x80;
            if ((modifiers & 2) != 0)
            {
                state[Native.ControlKey] = state[0xA2] = 0x80;
                state[0x12] = state[Native.RightAlt] = 0x80;
            }
            char[] buffer = new char[8];
            // The main keyboard includes the ISO key next to left Shift.
            for (uint scan = 0x02; scan <= 0x56; scan++)
            {
                if (scan == 0x37 || (scan >= 0x3A && scan != 0x56))
                    continue;
                string from = ReadCharacter(source, scan, state, buffer);
                if (from != null && !characters.ContainsKey(from))
                    characters.Add(from, ReadCharacter(destination, scan, state, buffer) ?? from);
            }
        }

        var result = new StringBuilder(text.Length);
        for (int index = 0; index < text.Length;)
        {
            int length = char.IsSurrogatePair(text, index) ? 2 : 1;
            string character = text.Substring(index, length);
            string replacement;
            result.Append(characters.TryGetValue(character, out replacement) ? replacement : character);
            index += length;
        }
        return result.ToString();
    }

    private static string ReadCharacter(IntPtr layout, uint scan, byte[] state, char[] buffer)
    {
        uint key = Native.MapVirtualKeyEx(scan, 3, layout);
        if (key == 0)
            return null;

        // Bit 2 prevents ToUnicodeEx from advancing the system dead-key state.
        int count = Native.ToUnicodeEx(key, scan, state, buffer, buffer.Length, 4, layout);
        if (count != 1 && (count != 2 || !char.IsSurrogatePair(buffer[0], buffer[1])))
            return null;
        return !char.IsControl(buffer[0]) && !char.IsWhiteSpace(buffer[0])
            ? new string(buffer, 0, count) : null;
    }

    internal static IntPtr Next(IntPtr current)
    {
        int size = Native.GetKeyboardLayoutList(0, null);
        if (size < 2)
            return IntPtr.Zero;
        var layouts = new IntPtr[size];
        int count = Native.GetKeyboardLayoutList(size, layouts);
        int index = Array.IndexOf(layouts, current, 0, count);
        return count >= 2 && index >= 0 ? layouts[(index + 1) % count] : IntPtr.Zero;
    }
}
