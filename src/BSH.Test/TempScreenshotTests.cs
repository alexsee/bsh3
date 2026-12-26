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
    [TestCase("en-US")]
    [TestCase("de-DE")]
    public void Shot(string language)
    {
        var root = WinUiResourceParityTests.MainAppRoot;
        var exe = Directory.GetFiles(Path.Combine(root, "bin"), "BSH.MainApp.exe", SearchOption.AllDirectories).First();
        var info = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe) };
        info.Environment["BSH_SHOT"] = language;
        var folder = Path.Combine(Environment.GetEnvironmentVariable("RUNNER_TEMP") ?? Path.GetTempPath(), "test-results");
        Directory.CreateDirectory(folder);
        info.Environment["BSH_SHOT_LOG"] = Path.Combine(folder, $"shot-{language}.log");
        info.RedirectStandardError = true;
        foreach (var name in info.Environment.Keys.Where(key => new[] { "COR_", "CORECLR", "DOTNET_", "COMPlus", "MICROSOFT_", "MSBuild", "VSTEST" }
            .Any(prefix => key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))).ToList())
        {
            TestContext.Out.WriteLine($"removed {name}={info.Environment[name]}");
            if (!name.Equals("DOTNET_ROOT", StringComparison.OrdinalIgnoreCase))
            {
                info.Environment.Remove(name);
            }
        }

        using var process = Process.Start(info);
        Thread.Sleep(25000);
        using var bitmap = new Bitmap(1024, 768);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.CopyFromScreen(0, 0, 0, 0, bitmap.Size);
        }

        bitmap.Save(Path.Combine(folder, $"shot-{language}.png"));
        TestContext.Out.WriteLine($"{exe} exited: {process.HasExited}");
        if (process.HasExited)
        {
            TestContext.Out.WriteLine($"code {process.ExitCode:X} {process.StandardError.ReadToEnd()}");
        }

        if (!process.HasExited)
        {
            process.Kill();
            process.WaitForExit();
        }
    }
}
