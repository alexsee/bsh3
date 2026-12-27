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
    [TestCase("en-US|disk|elevated")]
    [TestCase("en-US|disk|standard")]
    [TestCase("de-DE|disk|elevated")]
    [TestCase("de-DE|files|standard")]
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

        foreach (var old in Process.GetProcessesByName("BSH.MainApp"))
        {
            old.Kill();
            old.WaitForExit();
        }

        if (scenario.EndsWith("standard"))
        {
            StartWithMediumIntegrity(exe, scenario, info.Environment);
        }
        else
        {
            Process.Start(info).Dispose();
        }

        Thread.Sleep(8000);
        using var process = Process.GetProcessesByName("BSH.MainApp").First();
        PromoteTrayIcon();
        Thread.Sleep(3000);
        Capture(scenario, "1-before");
        Thread.Sleep(6000);
        Capture(scenario, "2-reported");
        if (scenario.EndsWith("standard"))
        {
            OpenAndClickNotification(scenario);
        }
        else
        {
            Thread.Sleep(9000);
        }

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

        var logs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Alexosoft");
        foreach (var file in Directory.GetFiles(logs, "*", SearchOption.AllDirectories).Where(file => file.EndsWith(".txt") || file.EndsWith(".log")))
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            TestContext.Out.WriteLine(file + "\n" + new StreamReader(stream).ReadToEnd().Split('\n').Where(line => line.Contains("SHOT") || line.Contains("otification")).Aggregate("", (all, line) => all + line));
        }

        var exited = process.HasExited;
        if (!exited)
        {
            process.Kill();
            process.WaitForExit();
        }

        Assert.That(exited, Is.False);
    }

    private static void OpenAndClickNotification(string scenario)
    {
        keybd_event(0x5B, 0, 0, 0);
        keybd_event(0x4E, 0, 0, 0);
        keybd_event(0x4E, 0, 2, 0);
        keybd_event(0x5B, 0, 2, 0);
        Thread.Sleep(3000);
        Capture(scenario, "2b-center");

        const string script = @"
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$all = [Windows.Automation.AutomationElement]::RootElement.FindAll('Descendants', [Windows.Automation.Condition]::TrueCondition)
foreach ($e in $all) { $c = $e.Current; if ($c.Name -match 'could not be backed up|nicht gesichert|Not enough disk|Zu wenig Speicher') { $r = $c.BoundingRectangle; '{0};{1};{2};{3}' -f [int]($r.X + $r.Width / 2), [int]($r.Y + $r.Height / 2), $c.ClassName, $c.Name } }";
        var info = new ProcessStartInfo("powershell.exe", "-NoProfile -EncodedCommand " + Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(script)))
        {
            RedirectStandardOutput = true,
            UseShellExecute = false
        };
        using var powershell = Process.Start(info);
        var output = powershell.StandardOutput.ReadToEnd();
        TestContext.Out.WriteLine("Notification elements: " + output);
        var hit = output.Split('\n', StringSplitOptions.RemoveEmptyEntries).LastOrDefault()?.Split(';');
        if (hit?.Length >= 2)
        {
            SetCursorPos(int.Parse(hit[0]), int.Parse(hit[1]));
            Thread.Sleep(300);
            mouse_event(2, 0, 0, 0, 0);
            mouse_event(4, 0, 0, 0, 0);
        }

        Thread.Sleep(5000);
    }

    // Windows does not support app notifications from elevated apps, and the runner is elevated.
    private static void StartWithMediumIntegrity(string exe, string scenario, System.Collections.Generic.IDictionary<string, string> environment)
    {
        Check(OpenProcessToken(Process.GetCurrentProcess().Handle, 0xF01FF, out var own), "open");
        Check(DuplicateTokenEx(own, 0x2000000, 0, 2, 1, out var token), "duplicate");
        Check(ConvertStringSidToSid("S-1-16-8192", out var sid), "sid");
        var label = new TokenLabel { Sid = sid, Attributes = 0x20 };
        Check(SetTokenInformation(token, 25, ref label, Marshal.SizeOf<TokenLabel>() + 12), "integrity");
        var block = string.Concat(environment.OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase).Select(pair => pair.Key + "=" + pair.Value + "\0")) + "\0";
        var startup = new StartupInfo { Size = Marshal.SizeOf<StartupInfo>() };
        Check(CreateProcessAsUser(token, exe, null, 0, 0, false, 0x400, block, Path.GetDirectoryName(exe), ref startup, out _), "start");
    }

    private static void Check(bool ok, string step)
    {
        if (!ok)
        {
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(), step + ": " + Marshal.GetLastPInvokeErrorMessage());
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TokenLabel
    {
        public nint Sid;
        public int Attributes;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartupInfo
    {
        public int Size;
        public nint Reserved, Desktop, Title;
        public int X, Y, XSize, YSize, XCountChars, YCountChars, FillAttribute, Flags;
        public short ShowWindow, Reserved2Size;
        public nint Reserved2, StdInput, StdOutput, StdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInformation
    {
        public nint Process, Thread;
        public int ProcessId, ThreadId;
    }

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(nint process, uint access, out nint token);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool DuplicateTokenEx(nint token, uint access, nint attributes, int level, int type, out nint copy);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool ConvertStringSidToSid(string text, out nint sid);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool SetTokenInformation(nint token, int kind, ref TokenLabel value, int size);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CreateProcessAsUser(nint token, string application, string commandLine, nint processAttributes, nint threadAttributes, bool inherit, uint flags, string environment, string directory, ref StartupInfo startup, out ProcessInformation information);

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
    private static extern void keybd_event(byte key, byte scan, uint flags, nint extra);

    [DllImport("user32.dll")]
    private static extern void mouse_event(uint flags, int x, int y, uint data, nint extra);

    [DllImport("user32.dll")]
    private static extern bool SetCursorPos(int x, int y);

    [DllImport("user32.dll")]
    private static extern bool MoveWindow(nint window, int x, int y, int width, int height, bool repaint);
}
