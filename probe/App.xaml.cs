using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Probe;

public sealed class Bulk : ObservableCollection<string>
{
    public void ReplaceAll(IEnumerable<string> items)
    {
        Items.Clear();
        foreach (var i in items) Items.Add(i);
        OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
        OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }
}

public partial class App : Application
{
    private Window? window;
    public App()
    {
        InitializeComponent();
        UnhandledException += (_, e) => { Log("UNHANDLED " + e.Exception); Environment.Exit(2); };
    }
    private static void Log(string s) => File.AppendAllText(Environment.GetEnvironmentVariable("PROBE_LOG")!, s + "\n");
    private static IEnumerable<string> Rows(string p, int n = 5056) => Enumerable.Range(0, n).Select(i => p + i);

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        window = new Window();
        window.Activate();
        try { await Run(); Log("DONE"); }
        catch (Exception e) { Log("FAILED " + e); }
        Environment.Exit(0);
    }

    private static ScrollViewer Find(DependencyObject o)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++)
        {
            var c = VisualTreeHelper.GetChild(o, i);
            if (c is ScrollViewer s) return s;
            if (c is not null && VisualTreeHelper.GetChildrenCount(c) > 0 && Find(c) is { } r) return r;
        }
        return null!;
    }

    private async Task Run()
    {
        // 1. Old layout: outer ScrollViewer, clear + add one by one.
        var old = new ObservableCollection<string>(Rows("a"));
        var oldList = new ListView { ItemsSource = old };
        var outer = new ScrollViewer { Content = oldList, VerticalScrollMode = ScrollMode.Auto };
        window!.Content = new Grid { Children = { outer } };
        await Task.Delay(5000);
        outer.ChangeView(null, 60000, null, true);
        await Task.Delay(1500);
        Log($"OLD before={outer.VerticalOffset} height={outer.ScrollableHeight}");
        old.Clear();
        foreach (var r in Rows("b")) old.Add(r);
        await Task.Delay(5000);
        Log($"OLD after={outer.VerticalOffset}");

        // 2. PR layout.
        var items = new Bulk();
        items.ReplaceAll(Rows("a"));
        var list = new ListView { ItemsSource = items, Header = "h" };
        window.Content = new Grid { Children = { list } };
        await Task.Delay(1500);
        var sv = Find(list);
        async Task Seek() { sv.ChangeView(null, 60000, null, true); await Task.Delay(1000); }

        await Seek();
        Log($"PR before={sv.VerticalOffset} height={sv.ScrollableHeight}");
        items.ReplaceAll(Rows("b"));
        Log($"PR sync-after={sv.VerticalOffset}");
        list.SelectedItem = "b1500";
        await Task.Delay(1000);
        Log($"PR after={sv.VerticalOffset} selected={list.SelectedItem}");

        // 3. Candidate: capture, replace, UpdateLayout, ChangeView. Selection restored afterwards.
        void Reload(string p, int n = 5056)
        {
            var offset = sv.VerticalOffset;
            items.ReplaceAll(Rows(p, n));
            list.UpdateLayout();
            var ok = sv.ChangeView(null, offset, null, true);
            Log($"  reload {p}: captured={offset} changeView={ok} sync={sv.VerticalOffset}");
            list.UpdateLayout();
            Log($"    after second UpdateLayout={sv.VerticalOffset}");
        }
        await Seek();
        Reload("c");
        list.SelectedItem = "c1500";
        await Task.Delay(1000);
        Log($"FIX after={sv.VerticalOffset} selected={list.SelectedItem}");
        await Seek();
        Reload("d"); Reload("e");
        await Task.Delay(1000);
        Log($"FIX back-to-back after={sv.VerticalOffset}");
        await Seek();
        Reload("f"); await Task.Yield(); Reload("g");
        await Task.Delay(1000);
        Log($"FIX yielded after={sv.VerticalOffset}");
        await Seek();
        Reload("s", 100);
        await Task.Delay(1000);
        Log($"FIX shorter after={sv.VerticalOffset} height={sv.ScrollableHeight}");

        // 4. ScrollIntoView alone.
        items.ReplaceAll(Rows("a")); await Task.Delay(500); await Seek();
        items.ReplaceAll(Rows("z")); list.SelectedItem = "z1500"; list.ScrollIntoView("z1500");
        await Task.Delay(1000);
        Log($"SIV after={sv.VerticalOffset}");
    }
}
