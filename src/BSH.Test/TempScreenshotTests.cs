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
    [TestCase("en-US|progress|open")]
    [TestCase("de-DE|progress|open")]
    [TestCase("en-US|canceling|open")]
    [TestCase("de-DE|canceling|open")]
    [TestCase("en-US|ftp|open")]
    [TestCase("de-DE|ftp|open")]
    [TestCase("en-US|ftperror|open")]
    [TestCase("de-DE|ftperror|open")]
    [TestCase("en-US|backup|open")]
    [TestCase("de-DE|backup|open")]
    [TestCase("en-US|backupmin|open")]
    [TestCase("de-DE|backupmin|open")]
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
        Thread.Sleep(18000);
        var folder = Path.Combine(Environment.GetEnvironmentVariable("RUNNER_TEMP") ?? Path.GetTempPath(), "test-results");
        Directory.CreateDirectory(folder);
        using var bitmap = new Bitmap(1024, 768);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.CopyFromScreen(0, 0, 0, 0, bitmap.Size);
        }

        bitmap.Save(Path.Combine(folder, $"shot-{scenario.Replace('|', '-')}.png"));
        var exited = process.HasExited;
        if (!exited)
        {
            process.Kill();
            process.WaitForExit();
        }

        Assert.That(exited, Is.False);
    }
}
