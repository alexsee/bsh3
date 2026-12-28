// Temporary reproduction driver. Not for merging.
#pragma warning disable
#nullable disable
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using Brightbits.BSH.Engine;
using Brightbits.BSH.Engine.Contracts;
using BSH.MainApp.Contracts.Services;
using BSH.MainApp.Models;
using BSH.MainApp.ViewModels;
using BSH.MainApp.Views;
using CommunityToolkit.WinUI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;

namespace BSH.MainApp;

public static class ReproDriver
{
    static readonly string Dir = Environment.GetEnvironmentVariable("BSH_REPRO_DIR");
    static void Log(string s) => File.AppendAllText(Path.Combine(Dir, "log.txt"), $"{DateTime.Now:HH:mm:ss.fff} {s}\n");

    public static async void Start()
    {
        if (string.IsNullOrEmpty(Dir)) return;
        try { await RunAsync(); } catch (Exception ex) { Log("DRIVER FAILED " + ex); }
        Log("DONE");
        File.WriteAllText(Path.Combine(Dir, "done"), "");
    }

    static async Task Ask(string kind, string arg)
    {
        var f = Path.Combine(Dir, "request.txt");
        File.WriteAllText(f + ".tmp", kind + "|" + arg);
        File.Move(f + ".tmp", f, true);
        for (var i = 0; i < 100 && File.Exists(f); i++) await Task.Delay(50);
    }
    static string Desc(object r) => r is bool b ? b.ToString() : string.Join(" ", r.GetType().GetProperties().Where(x => x.PropertyType == typeof(bool)).Select(x => x.Name + "=" + x.GetValue(r)));
    static Task Shot(string name) => Ask("shot", name);

    static T Page<T>() where T : class => App.GetService<INavigationService>().Frame.Content as T;

    static async Task RunAsync()
    {
        await Task.Delay(3000);
        var src = Path.Combine(Dir, "data", "big"); var dst = Path.Combine(Dir, "target");
        Directory.CreateDirectory(src);
        var t0 = new DateTime(2026, 1, 1, 8, 0, 0);
        void Add(string rel, int size, DateTime d) { var f = Path.Combine(src, rel); Directory.CreateDirectory(Path.GetDirectoryName(f)); File.WriteAllBytes(f, new byte[size]); File.SetLastWriteTime(f, d); }
        for (var i = 1; i <= 5400; i++) Add($"Photo {i}.txt", 1 + (i * 7919) % 5000, t0.AddMinutes((i * 104729) % 400000));
        foreach (var d in new[] { "Invoices", "archive", "Trip 2", "Trip 10" }) Add(d + "\\inside.txt", 10, t0);
        Add("Ärzte.txt", 3000000, t0.AddYears(-1)); Add("budget.txt", 6000, t0.AddMonths(11));
        App.GetService<ISetupService>().ApplyNewConfiguration(new NewSetupConfiguration { SourceFolders = new[] { src }, TargetKind = MediaTargetKind.LocalDrive, LocalBackupFolder = dst, TaskType = TaskType.Manual, MediaVolumeSerial = "" });
        App.GetService<IConfigurationManager>().DbStatus = "0";
        await App.GetService<IOrchestrationService>().StartAsync(true);
        var nav = App.GetService<INavigationService>(); var jobs = App.GetService<IJobService>();
        nav.NavigateTo(typeof(MainViewModel).FullName, null, true);
        App.MainWindow.Activate();
        Log("backup one " + Desc(await jobs.CreateBackupAsync("one", "", true)));
        await Task.Delay(1500); Add("Photo 1.txt", 9000, t0.AddYears(2));
        Log("backup two " + Desc(await jobs.CreateBackupAsync("two", "", true)));
        await Step("sort", SortAsync);
    }

    static async Task SortAsync()
    {
        App.GetService<INavigationService>().NavigateTo(typeof(BrowserViewModel).FullName);
        await Task.Delay(5000);
        var page = Page<BrowserPage>(); var vm = page.ViewModel;
        var list = (ListView)page.FindName("FilesListView");
        var sv = list.FindDescendant<ScrollViewer>();
        string State()
        {
            var isp = (ItemsStackPanel)list.ItemsPanelRoot;
            var visible = Enumerable.Range(isp.FirstVisibleIndex, Math.Min(8, isp.LastVisibleIndex - isp.FirstVisibleIndex + 1)).Select(i => vm.Items[i]).Select(i => i.IsFile ? $"{i.Name}[{i.FileSize:0};{i.FileDateModified:yyyy-MM-dd HH:mm}]" : i.Name + "/");
            return $"{vm.CurrentVersion.Title} count={vm.Items.Count} {vm.SortColumn} desc={vm.SortDescending} offset={sv.VerticalOffset:0} realized={isp.Children.Count} selected={list.SelectedItems.Count}/{vm.SelectedItems.Count} current={vm.CurrentItem?.Name} visible={isp.FirstVisibleIndex}-{isp.LastVisibleIndex}: " + string.Join(", ", visible);
        }
        async Task Click(string header, string shot = null)
        {
            var b = (Button)page.FindName(header + "ColumnHeader");
            var w = System.Diagnostics.Stopwatch.StartNew();
            ((IInvokeProvider)new ButtonAutomationPeer(b).GetPattern(PatternInterface.Invoke)).Invoke();
            await Task.Delay(1); page.UpdateLayout(); var ms = w.ElapsedMilliseconds;
            await Task.Delay(1200);
            Log($"click {header} ({ms} ms) header='{Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(b)}' enabled={b.IsEnabled} | " + State());
            if (shot != null) await Shot(shot);
        }
        Log("open " + State()); await Shot("1-open");
        await Click("Name", "2-name-desc"); await Click("Size", "3-size-asc"); await Click("Size", "4-size-desc");
        await Click("LastModified"); await Click("LastModified", "5-date-desc");
        Log("--- other backup and refresh, scrolled");
        await Click("Name");
        sv.ChangeView(null, sv.ScrollableHeight * 0.5, null, true); await Task.Delay(800); Log("scrolled " + State()); await Shot("6-scrolled");
        vm.CurrentVersion = vm.Versions.First(v => v.Title == "one"); await Task.Delay(3000); Log("switched " + State());
        vm.RefreshCommand.Execute(null); await Task.Delay(3000); Log("refreshed " + State());
        Log("--- one selected");
        vm.ToggleInfoPane = true;
        list.SelectedItem = vm.Items[((ItemsStackPanel)list.ItemsPanelRoot).FirstVisibleIndex + 3]; await Task.Delay(800); Log("before " + State());
        await Click("Size", "7-one-selected"); vm.ToggleInfoPane = false;
        Log("--- three selected");
        list.SelectedItem = null; foreach (var i in new[] { 10, 11, 900 }) list.SelectedItems.Add(vm.Items[i]); await Task.Delay(500); Log("before " + State() + " :: " + string.Join(",", vm.SelectedItems.Select(x => x.Name).Order()));
        await Click("Name"); Log("after :: " + string.Join(",", vm.SelectedItems.Select(x => x.Name).Order()));
        Log("--- multi-select, all selected");
        vm.IsMultiSelectMode = true; await Task.Delay(500); list.SelectAll(); await Task.Delay(1500); Log("before " + State());
        await Click("Size", "8-all-selected");
        list.DeselectRange(new Microsoft.UI.Xaml.Data.ItemIndexRange(0, (uint)vm.Items.Count)); await Task.Delay(500);
        for (var i = 5; i < vm.Items.Count; i += 2) list.SelectRange(new Microsoft.UI.Xaml.Data.ItemIndexRange(i, 1)); await Task.Delay(1500); Log("every other, before " + State());
        await Click("Name");
        vm.IsMultiSelectMode = false; await Task.Delay(500);
        Log("--- search");
        vm.SearchTerms = "Photo 1"; await vm.CommitSearchCommand.ExecuteAsync(null); await Task.Delay(1500); await Click("Size", "9-search");
        vm.SearchTerms = "zzz"; await vm.CommitSearchCommand.ExecuteAsync(null); await Task.Delay(1000); await Shot("10-search-empty");
    }

    static async Task Step(string n, Func<Task> f)
    {
        Log("=== " + n);
        try { await f(); } catch (Exception ex) { Log("STEP FAILED " + ex); }
    }

}
