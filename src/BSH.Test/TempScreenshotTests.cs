#pragma warning disable BSH0013
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;
using NUnit.Framework;

namespace BSH.Test;

public class TempScreenshotTests
{
    [TestCase("en-US|open")]
    [TestCase("de-DE|open")]
    [TestCase("en-US|tray")]
    [TestCase("de-DE|toast")]
    [TestCase("en-US|many")]
    [Apartment(ApartmentState.STA)]
    public void Shot(string scenario)
    {
        var root = WinUiResourceParityTests.MainAppRoot;
        var exe = Directory.GetFiles(Path.Combine(root, "bin"), "BSH.MainApp.exe", SearchOption.AllDirectories).First();
        var info = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe) };
        info.Environment["BSH_SHOT"] = scenario;
        foreach (var name in info.Environment.Keys.Where(key => new[] { "COR_", "CORECLR", "DOTNET_", "COMPlus", "MICROSOFT_", "MSBuild", "VSTEST" }
            .Any(prefix => key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) && !key.Equals("DOTNET_ROOT", StringComparison.OrdinalIgnoreCase)).ToList())
        {
            info.Environment.Remove(name);
        }

        using var process = Process.Start(info);
        Thread.Sleep(8000);
        PromoteTrayIcon();
        Thread.Sleep(3000);
        Capture(scenario, "1-before");
        Thread.Sleep(6000);
        Capture(scenario, "2-reported");
        Thread.Sleep(9000);
        Capture(scenario, "3-opened");
        TestContext.Out.WriteLine("Foreground: " + Foreground());

        if (scenario.EndsWith("many"))
        {
            MoveWindow(GetForegroundWindow(), 20, 20, 980, 690, true);
            Thread.Sleep(1500);
            Capture(scenario, "4-resized");
        }

        SendKeys.SendWait("+{TAB}");
        Thread.Sleep(500);
        SendKeys.SendWait(" ");
        Thread.Sleep(1500);
        Capture(scenario, "5-copied");
        TestContext.Out.WriteLine("Clipboard: " + string.Concat(Clipboard.GetText().Take(600)));
        SendKeys.SendWait("{ESC}");
        Thread.Sleep(2000);
        Capture(scenario, "6-closed");
        TestContext.Out.WriteLine("Foreground: " + Foreground());

        var exited = process.HasExited;
        if (!exited)
        {
            process.Kill();
            process.WaitForExit();
        }

        Assert.That(exited, Is.False);
    }

    private static void PromoteTrayIcon()
    {
        using var settings = Registry.CurrentUser.OpenSubKey(@"Control Panel\NotifyIconSettings");
        foreach (var id in settings?.GetSubKeyNames() ?? [])
        {
            using var icon = settings.OpenSubKey(id, writable: true);
            if (icon.GetValue("ExecutablePath")?.ToString()?.Contains("BSH.MainApp") == true)
            {
                icon.SetValue("IsPromoted", 1, RegistryValueKind.DWord);
                TestContext.Out.WriteLine("Promoted " + id);
            }
        }
    }

    private static void Capture(string scenario, string step)
    {
        var folder = Path.Combine(Environment.GetEnvironmentVariable("RUNNER_TEMP") ?? Path.GetTempPath(), "test-results");
        Directory.CreateDirectory(folder);
        using var bitmap = new Bitmap(1024, 768);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.CopyFromScreen(0, 0, 0, 0, bitmap.Size);
        }

        bitmap.Save(Path.Combine(folder, $"shot-{scenario.Replace('|', '-')}-{step}.png"));
    }

    private static string Foreground()
    {
        var text = new System.Text.StringBuilder(200);
        GetWindowText(GetForegroundWindow(), text, 200);
        return text.ToString();
    }

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(nint window, System.Text.StringBuilder text, int length);

    [DllImport("user32.dll")]
    private static extern bool MoveWindow(nint window, int x, int y, int width, int height, bool repaint);
}
