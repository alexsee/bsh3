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
    [TestCase("en-US|error")]
    [TestCase("de-DE|trayError")]
    [TestCase("en-US|eventError")]
    [TestCase("de-DE|delete")]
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

        var data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Alexosoft", "Backup Service Home 3");
        foreach (var log in Directory.GetFiles(data, "*", SearchOption.AllDirectories).Where(file => !file.Contains(".bshdb")))
        {
            using var source = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var target = File.Create(Path.Combine(folder, $"log-{scenario.Replace('|', '-')}-{Path.GetFileName(log)}"));
            source.CopyTo(target);
        }

        var events = Process.Start(new ProcessStartInfo("wevtutil", "qe Application /c:6 /rd:true /f:text") { RedirectStandardOutput = true, UseShellExecute = false })!;
        File.WriteAllText(Path.Combine(folder, $"events-{scenario.Replace('|', '-')}.txt"), events.StandardOutput.ReadToEnd());

        Assert.That(exited, Is.False);
    }
}

