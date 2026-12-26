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
            string Levels() => string.Join(" ", vm.Channels.Take(7).Select(c => c.Volume + (c.IsMuted ? "coupe" : "") + (c.IsLeft ? "G" : c.IsRight ? "D" : ""))) + " parle " + SofcomTalk.ArmedMask;
            var mem = Environment.GetEnvironmentVariable("SOFCOM_MEM");
            if (mem == "1") { vm.Channels[0].Volume = 35; vm.Channels[1].ToggleMuteCommand.Execute(null); vm.Channels[2].IsLeft = true; vm.Channels[5].IsRight = true; SofcomTalk.SetArmedMask(12); await Task.Delay(2500); }
            if (mem != null)
            {
                vm.Channels[0].GetType(); Set(vm, "IsOnline", true); await Shot(w, "7-memoire" + mem);
                var radios = new System.Collections.Generic.List<string>(); void Walk(DependencyObject o) { for (var i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) { var c = VisualTreeHelper.GetChild(o, i); if (c is System.Windows.Controls.RadioButton { IsChecked: true, IsVisible: true } r) radios.Add((string)r.Content); Walk(c); } } Walk(w);
                _log.WriteLine("niveaux " + Levels() + " affiche " + string.Join(" ", radios)); File.WriteAllText(Path.Combine(_dir, "mem" + mem + ".txt"), _log.ToString()); Environment.Exit(0);
            }
            if (Environment.GetEnvironmentVariable("SOFCOM_MAJ") != null)
            {
                vm.Update.Start(); for (var t = 0; t < 60 && !vm.Update.IsReady; t++) await Task.Delay(250);
                vm.SelectedServer.Address = "radio.exemple"; await Shot(w, "8-maj");
                vm.ShowSettingsCommand.Execute(null); await Task.Delay(300); Find<System.Windows.Controls.TabControl>(w).SelectedIndex = 3; await Shot(w, "9-maj");
                Environment.SetEnvironmentVariable("SOFCOM_MAJ", null); Environment.SetEnvironmentVariable("SOFCOM_CAPTURE", null);
                typeof(SofcomWindow).GetMethod("Update_Click", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(w, new object[] { w, null }); return;
            }
            ((DispatcherTimer)typeof(SofcomViewModel).GetField("_timer", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(vm)!).Stop();
            var P = SofcomProfiles.Instance;
            ((DispatcherTimer)typeof(SofcomViewModel).GetField("_timer", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(vm)!).Start();
            P.Import(System.IO.Path.Combine(_dir, "essai-canaux.json"));
            vm.SwitchViewCommand.Execute(null); _log.WriteLine("arbre " + vm.ShowTree);
            vm.SelectedServer.Address = "127.0.0.1:5002"; vm.SelectedServer.Password = "mauvais";
            async Task Go(string t) { vm.ConnectCommand.Execute(null); for (var i = 0; i < 160 && !vm.IsOnline && (vm.IsBusy || i < 5); i++) await Task.Delay(200); await Task.Delay(700); _log.WriteLine($"{t}: en ligne {vm.IsOnline} erreur '{vm.Error}' {vm.OnlineText}"); }
            async Task Out() { vm.DisconnectCommand.Execute(null); await Task.Delay(2500); _log.WriteLine("quitte: en ligne " + vm.IsOnline + " occupe " + vm.IsBusy); }
            _log.WriteLine("titre " + w.Title); await Go("mauvais mot de passe"); await Task.Delay(1500);
            vm.SelectedServer.Password = "essai"; await Go("bon mot de passe");
            var live = Singletons.ClientStateSingleton.Instance.DcsPlayerRadioInfo;
            string Live() => string.Join(" ", live.radios.Skip(1).Select(r => r.name + "=" + r.freq / 1e6));
            _log.WriteLine("envoye au serveur: " + Live());
            vm.Channels[2].IsLeft = true; vm.Channels[3].IsRight = true; vm.Channels[4].IsRight = true; vm.Channels[4].IsCenter = true;
            float PanOf(Common.Settings.ProfileSettingsKeys k) => Common.Settings.GlobalSettingsStore.Instance.ProfileSettingsStore.GetClientSettingFloat(k);
            _log.WriteLine("oreilles " + PanOf(Common.Settings.ProfileSettingsKeys.Radio3Channel) + " " + PanOf(Common.Settings.ProfileSettingsKeys.Radio4Channel) + " " + PanOf(Common.Settings.ProfileSettingsKeys.Radio5Channel) + " " + PanOf(Common.Settings.ProfileSettingsKeys.Radio1Channel));
            vm.Tree.Selected = vm.Channels[2]; await Shot(w, "1-connecte");
            var tm = (DispatcherTimer)typeof(SofcomViewModel).GetField("_timer", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(vm)!; tm.Stop();
            vm.SwitchViewCommand.Execute(null); Set(vm.Channels[0], "IsReceiving", true); Set(vm.Channels[0], "Status", "Kestrel"); SofcomTalk.SetArmedMask(6); vm.Channels[4].ToggleMuteCommand.Execute(null); foreach (var c in vm.Channels) c.Refresh(); Set(vm.Channels[0], "IsReceiving", true); Set(vm.Channels[0], "Status", "Kestrel"); Set(vm.Channels[2], "IsTransmitting", true); await Shot(w, "2-console");
            vm.SwitchViewCommand.Execute(null); await Shot(w, "3-arbre"); vm.SwitchViewCommand.Execute(null);
            var ov = new SofcomOverlay(vm, () => { }); ov.Show(); await Shot(ov, "4-reduit"); ov.Close(); vm.Channels[4].ToggleMuteCommand.Execute(null); Set(vm.Channels[0], "IsReceiving", false); vm.SwitchViewCommand.Execute(null); tm.Start();
            {
                System.Collections.Generic.List<Common.Settings.Input.InputBindState> B(params Common.Settings.InputBinding[] on) => new[] { Common.Settings.InputBinding.Ptt, Common.Settings.InputBinding.NextRadio, Common.Settings.InputBinding.PreviousRadio, Common.Settings.InputBinding.Switch1, Common.Settings.InputBinding.Switch3, Common.Settings.InputBinding.Switch10 }.Select(x => new Common.Settings.Input.InputBindState { MainDevice = new Common.Settings.Input.InputDevice { InputBind = x }, IsActive = on.Contains(x) }).ToList();
                void K(string t, params Common.Settings.InputBinding[] on) { SofcomTalk.UpdateKeys(B(on)); _log.WriteLine($"  {t}: voix {SofcomTalk.Pressed} arme {SofcomTalk.ArmedMask}"); }
                SofcomTalk.SetArmedMask(6); _log.WriteLine("touches parle"); K("canal3 tenu", Common.Settings.InputBinding.Switch3); K("lache"); K("ptt", Common.Settings.InputBinding.Ptt); K("lache");
                vm.Options.KeysChoose = true; _log.WriteLine("touches choisit " + vm.Settings.KeysChooseChannel + " " + vm.Options.KeysTalk); K("canal3", Common.Settings.InputBinding.Switch3); SofcomTalk.SetArmedMask(6); K("canal3 encore tenu", Common.Settings.InputBinding.Switch3); K("lache"); K("canal3", Common.Settings.InputBinding.Switch3); K("lache"); K("ptt", Common.Settings.InputBinding.Ptt); K("ptt et canal1", Common.Settings.InputBinding.Ptt, Common.Settings.InputBinding.Switch1); K("lache");
                K("canal10", Common.Settings.InputBinding.Switch10); K("lache"); K("suivant", Common.Settings.InputBinding.NextRadio); K("tenu", Common.Settings.InputBinding.NextRadio); K("lache"); K("precedent", Common.Settings.InputBinding.PreviousRadio); K("lache"); var fr = P.Current.Channels[8].Frequency; P.Current.Channels[8].Frequency = 0; K("precedent, 9 vide", Common.Settings.InputBinding.PreviousRadio); K("lache"); P.Current.Channels[8].Frequency = fr; SofcomTalk.SetArmedMask(0); K("suivant sans rien", Common.Settings.InputBinding.NextRadio); K("lache"); SofcomTalk.SetArmedMask(0); K("precedent sans rien", Common.Settings.InputBinding.PreviousRadio); K("lache");
                vm.ShowSettingsCommand.Execute(null); await Task.Delay(400); Find<System.Windows.Controls.TabControl>(w).SelectedIndex = 1; await Shot(w, "5-touches"); vm.Options.KeysTalk = true; await Shot(w, "6-touches"); _log.WriteLine("remis " + vm.Settings.KeysChooseChannel); vm.ShowSettingsCommand.Execute(null); await Task.Delay(300);
            }
            P.SetFrequency(3, 299.5); await Task.Delay(500); _log.WriteLine("RED change: " + live.radios[3].freq / 1e6);
            vm.Channels[1].Volume = 30; await Task.Delay(300); _log.WriteLine("volume SQUAD " + live.radios[2].volume);
            for (var k = 0; k < 2; k++) { await Task.Run(() => Common.Network.Singletons.EventBus.Instance.PublishOnUIThreadAsync(new Singletons.ToogleAwacsRadioOverlayMessage())); await Task.Delay(900); _log.WriteLine("touche fenetre: reduite " + Application.Current.Windows.OfType<SofcomOverlay>().Any(o => o.IsVisible) + " grande " + w.IsVisible); }
            await Out(); _log.WriteLine("grande fenetre revenue " + w.IsVisible);
            await Go("deuxieme connexion"); _log.WriteLine("RED garde " + live.radios[3].freq / 1e6 + " volume " + live.radios[2].volume);
            vm.SwitchViewCommand.Execute(null); await Out(); await Go("depuis la console");
            foreach (var pr in Process.GetProcessesByName("SRS-Server-Commandline")) pr.Kill(); await Task.Delay(4000); _log.WriteLine($"serveur coupe: en ligne {vm.IsOnline} erreur '{vm.Error}'");
            await Task.Delay(1500); await Go("serveur eteint");
        }
        catch (Exception e) { _log.WriteLine("CRASH " + e); }
        End();
    }
}
