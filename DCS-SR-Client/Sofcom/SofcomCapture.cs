using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.Sofcom;

public static class SofcomCapture
{
    private static StringWriter _log = new();
    private static string _dir;
    private static void Set(object o, string n, object v) => o.GetType().GetProperty(n)!.GetSetMethod(true)!.Invoke(o, new[] { v });

    public static void Prepare(string dir)
    {
        _dir = dir;
        PresentationTraceSources.Refresh();
        PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Warning;
        PresentationTraceSources.DataBindingSource.Listeners.Add(new TextWriterTraceListener(_log));
        Application.Current.DispatcherUnhandledException += (_, e) => { _log.WriteLine("CRASH " + e.Exception); End(); };
    }

    private static void End() { File.WriteAllText(Path.Combine(_dir, "log.txt"), _log.ToString()); File.WriteAllText(Path.Combine(_dir, "fini.txt"), "ok"); Environment.Exit(0); }

    private static T Find<T>(DependencyObject o) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++)
        { var c = VisualTreeHelper.GetChild(o, i); if (c is T t) return t; if (Find<T>(c) is { } f) return f; }
        return null;
    }
    private static async Task Shot(FrameworkElement e, string name)
    {
        await Task.Delay(500);
        await e.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        var b = new RenderTargetBitmap((int)e.ActualWidth, (int)e.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        b.Render(e);
        var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(new FormatConvertedBitmap(b, PixelFormats.Bgr24, null, 0)));
        using var f = File.Create(Path.Combine(_dir, name + ".png")); enc.Save(f);
    }

    public static async Task RunAsync(SofcomWindow w, SofcomViewModel vm)
    {
        try
        {
            ((DispatcherTimer)typeof(SofcomViewModel).GetField("_timer", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(vm)!).Stop();
            _log.WriteLine("serveurs repris: " + string.Join(" ; ", vm.Settings.Servers.Select(x => x.Name + " " + x.Address + " " + (x.Password == "essai"))));
            _log.WriteLine("profil repris: " + vm.ProfileName + " " + string.Join(" ", vm.Channels.Select(c => c.Name + c.Frequency)));
            _log.WriteLine("touches: " + vm.TalkKeyText + " | " + string.Join(" ", vm.Channels.Select(c => c.KeyText)));
            _log.WriteLine("callsign " + vm.Callsign + " reglages dans " + Common.Settings.GlobalSettingsStore.Path);
            _log.WriteLine("desinstaller possible " + vm.Options.CanUninstall);
            await Shot(w, "1-formulaire");
            vm.ShowSettingsCommand.Execute(null);
            Set(vm, "MicLevel", 62.0); Set(vm, "MicAdvice", "Bon niveau");
            await Task.Delay(300);
            var tabs = Find<System.Windows.Controls.TabControl>(w);
            for (var t = 0; t < 4; t++) { tabs.SelectedIndex = t; await Shot(w, "2-reglages-" + t); }
            vm.Options.CleanOthers = false; vm.Options.RadioEffect = 40; vm.Options.ReleaseDelay = 220; vm.Options.BeepMyEnd = false;
            _log.WriteLine($"options {vm.Options.CleanOthers} {vm.Options.RadioEffectText} {vm.Options.ReleaseDelayText} {vm.Options.BeepMyEnd} {vm.Options.SpeakerVolumeText} gain {vm.MicGainText}");
            vm.Options.Keys[2].ClearCommand.Execute(null); _log.WriteLine("effacer: " + vm.Options.Keys[2].KeyText + " / " + vm.Channels[0].KeyText);
            vm.HideSettingsCommand.Execute(null);
            Set(vm, "IsOnline", true); foreach (var c in vm.Channels) c.Refresh(); await Shot(w, "3-console");
        }
        catch (Exception e) { _log.WriteLine("CRASH " + e); }
        End();
    }
}
