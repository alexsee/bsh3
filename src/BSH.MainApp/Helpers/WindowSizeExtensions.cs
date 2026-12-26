// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using Microsoft.UI.Xaml;
using Windows.Foundation;
using Windows.Graphics;
using WinUIEx;

namespace BSH.MainApp.Helpers;

public static class WindowSizeExtensions
{
    /// <summary>
    /// Fits the height to the loaded content. It depends on the texts and the text size set in Windows.
    /// </summary>
    public static void FitHeightToContent(this WindowEx window, FrameworkElement content)
    {
        content.Measure(new Size(content.ActualWidth, double.PositiveInfinity));
        var height = content.DesiredSize.Height * content.XamlRoot.RasterizationScale;
        window.AppWindow.ResizeClient(new SizeInt32(window.AppWindow.ClientSize.Width, (int)Math.Ceiling(height)));
    }
}
