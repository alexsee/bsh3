#pragma warning disable BSH0013
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using NUnit.Framework;

namespace BSH.Test;

public class TempScreenshotTests
{
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, uint x, uint y, uint data, nuint extra);
    [DllImport("user32.dll")] private static extern void keybd_event(byte key, byte scan, uint flags, nuint extra);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool PostMessage(nint window, uint message, nint w, nint l);

    private static void Click(int x, int y)
    {
        SetCursorPos(x, y);
        Thread.Sleep(300);
        mouse_event(2, 0, 0, 0, 0);
        Thread.Sleep(50);
        mouse_event(4, 0, 0, 0, 0);
        Thread.Sleep(900);
    }

    private static void Down(byte key) => keybd_event(key, 0, 0, 0);

    private static void Up(byte key) => keybd_event(key, 0, 2, 0);

    private static void Press(byte key)
    {
        Down(key);
        Thread.Sleep(50);
        Up(key);
        Thread.Sleep(1200);
    }

    [TestCase("en-US", false)]
    [TestCase("de-DE", false)]
    [TestCase("en-US", true)]
    public void Shot(string language, bool closeWhileConfirming)
    {
        var folder = Path.Combine(Environment.GetEnvironmentVariable("RUNNER_TEMP") ?? Path.GetTempPath(), "test-results");
        Directory.CreateDirectory(folder);
        var name = $"{language}-{closeWhileConfirming}";
        var resultFile = Path.Combine(folder, $"result-{name}.txt");
        var root = WinUiResourceParityTests.MainAppRoot;
        var exe = Directory.GetFiles(Path.Combine(root, "bin"), "BSH.MainApp.exe", SearchOption.AllDirectories).First();
        var info = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe) };
        info.Environment["BSH_SHOT"] = language + "|" + resultFile;
        foreach (var key in info.Environment.Keys.Where(key => new[] { "COR_", "CORECLR", "DOTNET_", "COMPlus", "MICROSOFT_", "MSBuild", "VSTEST" }
            .Any(prefix => key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) && !key.Equals("DOTNET_ROOT", StringComparison.OrdinalIgnoreCase)).ToList())
        {
            info.Environment.Remove(key);
        }

        void Shoot(string step)
        {
            using var bitmap = new Bitmap(1024, 768);
            using (var graphics = Graphics.FromImage(bitmap))
            {
                graphics.CopyFromScreen(0, 0, 0, 0, bitmap.Size);
            }

            bitmap.Save(Path.Combine(folder, $"shot-{name}-{step}.png"));
        }

        using var process = Process.Start(info);
        Thread.Sleep(18000);
        Shoot("1-open");
        Click(450, 300);
        Down(0x10);
        Click(450, 510);
        Up(0x10);
        Shoot("2-range");
        Click(732, 654);
        Thread.Sleep(1000);
        Shoot("3-confirm");
        if (closeWhileConfirming)
        {
            PostMessage(GetForegroundWindow(), 0x10, 0, 0);
            Thread.Sleep(4000);
            Shoot("4-closed");
        }
        else
        {
            Press(0x1B);
            Shoot("4-escape");
            Click(300, language == "de-DE" ? 231 : 213);
            Shoot("5-all");
            Click(732, 654);
            Thread.Sleep(1000);
            Shoot("6-confirm-all");
            Press(0x1B);
            Click(300, language == "de-DE" ? 231 : 213);
            Shoot("7-none");
            Click(450, 300);
            Click(732, 654);
            Thread.Sleep(1000);
            Shoot("8-confirm-one");
            Press(0x09);
            Press(0x0D);
            Thread.Sleep(2000);
            Shoot("9-done");
        }

        var exited = process.HasExited;
        if (!exited)
        {
            process.Kill();
            process.WaitForExit();
        }

        Assert.That(exited, Is.False);
        Assert.That(File.Exists(resultFile), Is.True);
    }
}
