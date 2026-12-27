#pragma warning disable BSH0013
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using NUnit.Framework;

namespace BSH.Test;

public class TempScreenshotTests
{
    [TestCase("en-US|ftp")]
    [TestCase("de-DE|ftp")]
    [TestCase("en-US|local")]
    [TestCase("de-DE|local")]
    [TestCase("de-DE|idle")]
    [TestCase("en-US|idle")]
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
        var clock = Stopwatch.StartNew();
        // The FTP connection to an address that never answers fails after its timeout.
        foreach (var second in scenario.EndsWith("ftp") ? new[] { 14, 50 } : new[] { 14 })
        {
            Thread.Sleep(Math.Max(0, (second * 1000) - (int)clock.ElapsedMilliseconds));
            Capture($"shot-{scenario.Replace('|', '-')}-{second}.png");
        }

        var exited = process.HasExited;
        if (!exited)
        {
            process.Kill();
            process.WaitForExit();
        }

        Assert.That(exited, Is.False);
    }

    private static void Capture(string name)
    {
        var folder = Path.Combine(Environment.GetEnvironmentVariable("RUNNER_TEMP") ?? Path.GetTempPath(), "test-results");
        Directory.CreateDirectory(folder);
        using var bitmap = new Bitmap(1024, 768);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.CopyFromScreen(0, 0, 0, 0, bitmap.Size);
        }

        bitmap.Save(Path.Combine(folder, name));
    }
}
