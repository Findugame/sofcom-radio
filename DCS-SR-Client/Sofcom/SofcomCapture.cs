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

    private class Faux
    {
        public string Guid, Name, Unit; public System.Collections.Concurrent.ConcurrentDictionary<string, Common.Models.Player.SRClientBase> Seen = new();
        private System.Net.Sockets.TcpClient _t; private StreamWriter _o;
        public static async Task<Faux> New(string name, string unit)
        {
            var f = new Faux { Guid = System.Guid.NewGuid().ToString("N")[..22], Name = name, Unit = unit, _t = new System.Net.Sockets.TcpClient() };
            await f._t.ConnectAsync("127.0.0.1", 5002); f._o = new StreamWriter(f._t.GetStream()) { AutoFlush = true }; var r = new StreamReader(f._t.GetStream());
            _ = Task.Run(async () => { try { string l; while ((l = await r.ReadLineAsync()) != null) { var m = Common.Models.NetworkMessage.Decode(l); if (m.Client?.ClientGuid != null && m.Client.RadioInfo != null) f.Seen[m.Client.ClientGuid] = m.Client; } } catch { } });
            f.Send(Common.Models.NetworkMessage.MessageType.SYNC, 0); await Task.Delay(300);
            f.Send(Common.Models.NetworkMessage.MessageType.EXTERNAL_AWACS_MODE_PASSWORD, 0); await Task.Delay(300); f.Say(unit); return f;
        }
        public void Say(string unit) { Unit = unit; Send(Common.Models.NetworkMessage.MessageType.RADIO_UPDATE, 2); }
        private void Send(Common.Models.NetworkMessage.MessageType t, int side) => _o.Write(new Common.Models.NetworkMessage { MsgType = t, ExternalAWACSModePassword = "essai", Client = new Common.Models.Player.SRClientBase { ClientGuid = Guid, Name = Name, Coalition = side, LatLngPosition = new Common.Models.Player.LatLngPosition(), RadioInfo = new Common.Models.Player.PlayerRadioInfoBase { unit = Unit } } }.Encode());
        public void Close() => _t.Close();
    }

    private static async Task Escouade(SofcomWindow w, SofcomViewModel vm, Network.DCS.Models.DCSState.DCSPlayerRadioInfo live)
    {
        var me = Singletons.ClientStateSingleton.Instance.ShortGUID; var sq = vm.Squad;
        var osprey = await Faux.New("Osprey", "EAM;S1;0;;;1"); var swift = await Faux.New("Swift", "EAM"); var merlin = await Faux.New("Merlin", "EAM;S1;0;;;1");
        string Liste() => string.Join(" ", sq.Rows.Select(r => r is SofcomSquadRow x ? "[" + x.Channel.ShortName + " " + x.CountText + "]" : ((SofcomSquadPerson)r).Name + "/" + ((SofcomSquadPerson)r).Note + ((SofcomSquadPerson)r).LeadsText)) + " || " + string.Join(",", sq.Unplaced.Select(u => u.Name)) + " || libres " + string.Join(",", sq.Free.Select(u => u.Name + "/" + u.Note));
        string Canaux() => "ecoute " + string.Join(",", vm.Channels.Where(c => !c.IsMuted).Select(c => c.ShortName)) + " | son " + string.Join(",", live.radios.Skip(1).Where(r => r.volume > 0).Select(r => r.name)) + " | arme " + SofcomTalk.ArmedMask + " | allumes " + live.radios.Skip(1).Count(r => r.modulation != Common.Models.Player.Modulation.DISABLED);
        async Task L(string t) { await Task.Delay(1500); osprey.Seen.TryGetValue(me, out var m); _log.WriteLine($"* {t}\n    {Liste()}\n    {Canaux()}\n    recu par Osprey: {m?.RadioInfo.unit} ({m?.RadioInfo.radios.Count(r => r.modulation != Common.Models.Player.Modulation.DISABLED)} canaux) avis '{vm.Notice}'"); }
        SofcomMember Qui(string n) => sq.Rows.OfType<SofcomSquadPerson>().Concat(sq.Unplaced).Concat(sq.Free).First(p => p.Member.Name == n || (n == "" && p.IsMe)).Member;
        SofcomSquadPerson Per(string n) => sq.Rows.OfType<SofcomSquadPerson>().First(p => p.Member.Name == n || (n == "" && p.IsMe));
        void Chef(string n) => Per(n).LeaderCommand.Execute(null);
        vm.ShowStrips = true; vm.Channels[4].ToggleMuteCommand.Execute(null); SofcomTalk.SetArmedMask(6); await L("mode libre, SUPPORT coupe");
        async Task I(string t) { await Task.Delay(900); _log.WriteLine($"  invite, {t}: '{sq.InviteText}' escouade {vm.IsSquadMode}"); }
        await I("personne chef"); merlin.Say("EAM;S1;0;RED 1;;1"); await I("Merlin simple joueur");
        osprey.Say("EAM;S1;0;SUNRAY;;1"); await I("Osprey SUNRAY"); await Shot(w, "9-invite"); var o2 = new SofcomOverlay(vm, () => { }); o2.Show(); await Shot(o2, "9-invite-reduit"); o2.Close();
        merlin.Say("EAM;S1;0;RED 1;RED;1"); await I("Merlin chef aussi, le nom reste");
        sq.DeclineCommand.Execute(null); await I("non merci"); osprey.Say("EAM;S1;0;;;1"); merlin.Say("EAM;S1;0;;;1"); await I("plus de chef"); osprey.Say("EAM;S1;0;SUNRAY;;1"); await I("nouvelle operation");
        vm.SquadModeCommand.Execute(null); await I("rejoint"); vm.FreeModeCommand.Execute(null); await I("je repars en libre"); osprey.Say("EAM;S1;0;;;1"); await I("fini");
        vm.SquadModeCommand.Execute(null); await L("mode escouade, sans place"); await Shot(w, "5-escouade0");
        merlin.Say("EAM;S1;1;RED 1;;1;" + me + "=1=BLUE 2="); await L("Merlin n'est pas chef : ordre ignore");
        sq.Place(Qui("Osprey"), "RED"); await L("je ne suis pas chef : refuse");
        osprey.Say("EAM;S1;1;SUNRAY;;1;" + me + "=1=RED 1=;" + swift.Guid + "=1=BLUE 1="); await L("SUNRAY me met dans RED 1");
        vm.Channels[0].ToggleMuteCommand.Execute(null); await L("je veux entendre les chefs"); await Shot(w, "6-joueur");
        vm.FreeModeCommand.Execute(null); await L("retour en libre"); vm.SquadModeCommand.Execute(null); await L("retour en escouade");
        Chef(""); await L("je deviens chef de RED"); await Shot(w, "7-chef");
        merlin.Say("EAM;S1;1;RED 1;;0"); await L("Merlin en libre"); await Shot(w, "7-separes"); merlin.Say("EAM;S1;1;RED 1;;1"); await L("Merlin revient"); sq.Place(Qui("Merlin"), "RED 2"); merlin.Say("EAM;S1;2;RED 2;;1"); await L("je place Merlin dans RED 2");
        Chef("Merlin"); await L("je passe RED a Merlin, il n'a pas repondu"); merlin.Say("EAM;S1;3;RED 2;RED;1"); await L("Merlin a obei : je ne suis plus chef");
        merlin.Say("EAM;S1;3;RED 2;RED;1;" + me + "=9=SUPPORT="); await L("Merlin me met dans SUPPORT"); Chef(""); await L("chef de SUPPORT"); var ov = new SofcomOverlay(vm, () => { }); ov.Show(); await Shot(ov, "8-reduit"); ov.Close();
        sq.Place(Qui(""), "SQUAD"); await L("SQUAD"); sq.Place(Qui("Swift"), "BLUE 2"); await L("Swift BLUE 2"); osprey.Say("EAM;S1;1;SUNRAY;;1"); await L("SUNRAY oublie Swift : je le garde"); Set(vm.Channels[1], "IsReceiving", true); await Shot(w, "8-squad");
        await Task.Delay(1500); _log.WriteLine("* garde " + vm.Settings.Place + " / " + vm.Settings.Leads + " / libre " + vm.Settings.ArmedChannels + " / escouade " + vm.Settings.SquadArmed);
        sq.LeaveCommand.Execute(null); await L("sans place"); osprey.Close(); swift.Close(); merlin.Close(); await Task.Delay(800); vm.FreeModeCommand.Execute(null); vm.ShowTree = true; vm.Channels[4].ToggleMuteCommand.Execute(null); await L("libre, comme au debut");
        static SofcomProfiles P() => SofcomProfiles.Instance;
    }

    public static async Task RunAsync(SofcomWindow w, SofcomViewModel vm)
    {
        try
        {
            void Vue() { if (vm.ShowTree) vm.ShowStrips = true; else vm.ShowTree = true; }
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
            Vue(); _log.WriteLine("arbre " + vm.ShowTree);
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
            Vue(); Set(vm.Channels[0], "IsReceiving", true); Set(vm.Channels[0], "Status", "Kestrel"); SofcomTalk.SetArmedMask(6); vm.Channels[4].ToggleMuteCommand.Execute(null); foreach (var c in vm.Channels) c.Refresh(); Set(vm.Channels[0], "IsReceiving", true); Set(vm.Channels[0], "Status", "Kestrel"); Set(vm.Channels[2], "IsTransmitting", true); await Shot(w, "2-console");
            Vue(); await Shot(w, "3-arbre"); Vue();
            var ov = new SofcomOverlay(vm, () => { }); ov.Show(); await Shot(ov, "4-reduit"); ov.Close(); vm.Channels[4].ToggleMuteCommand.Execute(null); Set(vm.Channels[0], "IsReceiving", false); Vue(); tm.Start();
            await Escouade(w, vm, live);
            P.SetFrequency(3, 299.5); await Task.Delay(500); _log.WriteLine("RED change: " + live.radios[3].freq / 1e6);
            vm.Channels[1].Volume = 30; await Task.Delay(300); _log.WriteLine("volume SQUAD " + live.radios[2].volume);
            for (var k = 0; k < 2; k++) { await Task.Run(() => Common.Network.Singletons.EventBus.Instance.PublishOnUIThreadAsync(new Singletons.ToogleAwacsRadioOverlayMessage())); await Task.Delay(900); _log.WriteLine("touche fenetre: reduite " + Application.Current.Windows.OfType<SofcomOverlay>().Any(o => o.IsVisible) + " grande " + w.IsVisible); }
            vm.SquadModeCommand.Execute(null); _log.WriteLine("escouade avant de quitter " + vm.IsSquadMode);
            await Out(); _log.WriteLine("grande fenetre revenue " + w.IsVisible);
            await Go("deuxieme connexion"); _log.WriteLine("reconnecte en libre " + vm.IsFreeMode); _log.WriteLine("RED garde " + live.radios[3].freq / 1e6 + " volume " + live.radios[2].volume);
            Vue(); await Out(); await Go("depuis la console");
            foreach (var pr in Process.GetProcessesByName("SRS-Server-Commandline")) pr.Kill(); await Task.Delay(4000); _log.WriteLine($"serveur coupe: en ligne {vm.IsOnline} erreur '{vm.Error}'");
            await Task.Delay(1500); await Go("serveur eteint");
        }
        catch (Exception e) { _log.WriteLine("CRASH " + e); }
        End();
    }
}
