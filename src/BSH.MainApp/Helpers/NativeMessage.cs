// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;

namespace BSH.MainApp;

[ExcludeFromCodeCoverage]
internal static class NativeMessage
{
    private const uint MbIconError = 0x00000010;
    private const uint MbSetForeground = 0x00010000;
    private const uint MbTopMost = 0x00040000;

    public static void Show(string caption, string text)
    {
        _ = MessageBox(IntPtr.Zero, text, caption, 0x00000030);
    }

    /// <summary>
    /// Shows an error above all other windows. It works on any thread and without the WinUI message loop.
    /// </summary>
    public static void ShowFatalError(string caption, string text)
    {
        _ = MessageBox(IntPtr.Zero, text, caption, MbIconError | MbSetForeground | MbTopMost);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int MessageBox(IntPtr hWnd, string text, string caption, uint type);
}
