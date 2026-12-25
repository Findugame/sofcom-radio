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
            vm.SelectedServer.Address = "radio.exemple:5002";
            vm.Callsign = "Kestrel";
            Set(vm, "MicLevel", 62.0); Set(vm, "MicAdvice", "Bon niveau");
            vm.MicGainDb = 6;
            await Shot(w, "1-formulaire");
            vm.ShowFullForm = false; await Shot(w, "2-retour");
            Set(vm, "IsOnline", true); Set(vm, "OnlineText", "6 en ligne"); Set(vm, "IsVoiceReady", true); Set(vm, "TalkCountText", "Tu parles sur 2/3");
            foreach (var c in vm.Channels) c.Refresh();
            var ch = vm.Channels;
            Set(ch[0], "IsReceiving", true); Set(ch[0], "Status", "Kestrel");
            Set(ch[1], "IsReceiving", true); Set(ch[1], "Status", "Un pseudo vraiment très long");
            ch[2].ToggleTalkCommand.Execute(null); Set(ch[2], "IsTransmitting", true); Set(ch[2], "KeyText", "F13");
            ch[7].ToggleMuteCommand.Execute(null); ch[3].Volume = 40; Set(ch[0], "KeyText", "Souris 4");
            Set(ch[0], "IsReceiving", true); Set(ch[0], "Status", "Kestrel");
            await Shot(w, "3-console");
            vm.ShowNotice("Fréquence refusée : tape un nombre de 1 à 400.");
            vm.LockProfileCommand.Execute(null);
            await Shot(w, "4-verrou");
            var menu = (Popup)w.FindName("ProfileMenu"); menu.StaysOpen = true; menu.IsOpen = true;
            await Shot((FrameworkElement)menu.Child, "5-profils"); menu.IsOpen = false;
            var o = new SofcomOverlay(vm, () => { }); o.Show();
            Set(ch[1], "IsReceiving", true); Set(ch[1], "Status", "Un pseudo vraiment très long"); Set(ch[0], "IsReceiving", true); Set(ch[0], "Status", "Kestrel"); Set(ch[2], "IsTransmitting", true); await Shot(o, "6-reduit"); o.Close();

            var m = SofcomProfiles.Instance;
            ch[0].Frequency = "300"; _log.WriteLine("verrou garde 251: " + ch[0].Frequency);
            vm.LockProfileCommand.Execute(null); _log.WriteLine("1 clic, encore verrou: " + vm.IsLocked + " / " + vm.LockText);
            vm.LockProfileCommand.Execute(null); _log.WriteLine("2 clics, ouvert: " + vm.IsUnlocked);
            ch[0].Frequency = "300,125"; _log.WriteLine("300.125: " + ch[0].Frequency);
            ch[0].Frequency = "abc"; _log.WriteLine("inchangé: " + ch[0].Frequency);
            ch[0].Frequency = "900"; _log.WriteLine("inchangé: " + ch[0].Frequency);
            var file = Path.Combine(_dir, "p.json"); m.Export(file); _log.WriteLine(File.ReadAllText(file)[..220]);
            m.Duplicate(); _log.WriteLine("copie: " + m.Current.Name + " " + m.Profiles.Count);
            m.Import(file); _log.WriteLine("import: " + m.Current.Name + " " + ch[0].Frequency + " " + m.Profiles.Count);
            m.Import(Path.Combine(AppContext.BaseDirectory, "awacs-radios.json"));
            _log.WriteLine("fichier SRS: " + string.Join(" | ", m.Current.Channels.Select(c => c.Name + " " + c.Frequency + " " + c.Modulation)));
            foreach (var bad in new[] { "nul", "{}", "{\"canaux\":[{\"nom\":\"X\",\"frequence\":900}]}", "[1,2]", "{\"canaux\":3}" })
                try { SofcomProfiles.Parse(bad, "x"); _log.WriteLine("ACCEPTÉ " + bad); } catch (FormatException e) { _log.WriteLine("refusé: " + e.Message); }
            for (var i = 1; i < 10; i++) _log.Write(SofcomTalk.SetArmed(i, true) + " "); _log.WriteLine(SofcomTalk.ArmedCount);
            vm.SelectedServer.Password = "é test"; _log.WriteLine("mot de passe: " + (vm.SelectedServer.Password == "é test") + " " + vm.SelectedServer.ProtectedPassword.Contains("test"));
            var pcm = new short[] { 100, -100, 30000, -30000 }; MicGain.Db = 20; MicGain.Apply(pcm); _log.WriteLine("gain: " + string.Join(",", pcm));
            var srs = new UI.ClientWindow.MainWindow(vm.Srs); srs.Show(); await Shot(srs, "7-srs"); srs.Close(); _log.WriteLine("srs caché: " + !srs.IsVisible);
        }
        catch (Exception e) { _log.WriteLine("CRASH " + e); }
        End();
    }
}
