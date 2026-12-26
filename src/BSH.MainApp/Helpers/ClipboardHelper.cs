// Copyright (c) Alexander Seeliger. All Rights Reserved.
// Licensed under the Apache License, Version 2.0.

using System.Diagnostics.CodeAnalysis;
using Serilog;
using Windows.ApplicationModel.DataTransfer;

namespace BSH.MainApp.Helpers;

[ExcludeFromCodeCoverage]
internal static class ClipboardHelper
{
    public static bool TryCopy(string text)
    {
        try
        {
            var package = new DataPackage();
            package.SetText(text);
            Clipboard.SetContent(package);
            // Keeps the text available after the app exits.
            Clipboard.Flush();
            return true;
        }
        catch (Exception ex)
        {
            // Another program can block the clipboard. The button keeps its text, so the user can try again.
            Log.Warning(ex, "The text could not be copied to the clipboard.");
            return false;
        }
    }
}
