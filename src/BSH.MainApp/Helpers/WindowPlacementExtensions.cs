// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.Foundation;
using Windows.Graphics;
using WinUIEx;

namespace BSH.MainApp.Helpers;

[ExcludeFromCodeCoverage]
public static class WindowPlacementExtensions
{
    private const int GwlpHwndParent = -8;

    /// <summary>
    /// Blocks the main window while this window is open.
    /// </summary>
    public static void MakeModalToMainWindow(this WindowEx window)
    {
        SetWindowLongPtr(window.GetWindowHandle(), GwlpHwndParent, App.MainWindow.GetWindowHandle());

        if (window.AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsModal = true;
        }
    }

    /// <summary>
    /// Returns false while the window is hidden in the tray or minimized.
    /// </summary>
    public static bool IsOnScreen(this WindowEx window)
    {
        return window.AppWindow.IsVisible && !IsMinimized(window);
    }

    public static void CenterOnMainWindow(this WindowEx window)
    {
        // Windows moves a minimized window far outside the screen.
        if (IsMinimized(App.MainWindow))
        {
            window.CenterOnScreen();
            return;
        }

        var mainWindow = App.MainWindow.AppWindow;
        var mainPosition = mainWindow.Position;
        var mainSize = mainWindow.Size;
        var windowSize = window.AppWindow.Size;

        window.AppWindow.Move(new PointInt32(
            mainPosition.X + ((mainSize.Width - windowSize.Width) / 2),
            mainPosition.Y + ((mainSize.Height - windowSize.Height) / 2)));
    }

    /// <summary>
    /// Returns true while another window is modal to this window.
    /// </summary>
    public static bool IsBlockedByDialog(this WindowEx window)
    {
        return !IsWindowEnabled(window.GetWindowHandle());
    }

    /// <summary>
    /// The height depends on the texts and the text size set in Windows. It never exceeds the screen.
    /// </summary>
    public static void FitHeightToContent(this WindowEx window, FrameworkElement root)
    {
        root.Measure(new Size(root.ActualWidth, double.PositiveInfinity));
        var height = (int)Math.Ceiling(root.DesiredSize.Height * root.XamlRoot.RasterizationScale);

        var appWindow = window.AppWindow;
        var workArea = DisplayArea.GetFromWindowId(appWindow.Id, DisplayAreaFallback.Nearest).WorkArea;
        var frameHeight = appWindow.Size.Height - appWindow.ClientSize.Height;
        appWindow.ResizeClient(new SizeInt32(appWindow.ClientSize.Width, Math.Min(height, workArea.Height - frameHeight)));
        root.InvalidateMeasure();

        var overflow = appWindow.Position.Y + appWindow.Size.Height - (workArea.Y + workArea.Height);
        if (overflow > 0)
        {
            appWindow.Move(new PointInt32(appWindow.Position.X, appWindow.Position.Y - overflow));
        }
    }

    private static bool IsMinimized(WindowEx window)
    {
        return window.AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized };
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowEnabled(nint windowHandle);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern nint SetWindowLongPtr(nint windowHandle, int index, nint newValue);
}
