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

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern void mouse_event(uint f, int x, int y, uint d, UIntPtr e);
    private static T Cherche<T>(DependencyObject o, Func<T, bool> f) where T : DependencyObject { for (var i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) { var c = VisualTreeHelper.GetChild(o, i); if (c is UIElement { IsVisible: false }) continue; if (c is T t && f(t)) return t; if (Cherche(c, f) is { } r) return r; } return null; }
    private static async Task Va(FrameworkElement e, double fx = .5) { var q = e.PointToScreen(new Point(e.ActualWidth * fx, e.ActualHeight / 2)); SetCursorPos((int)q.X, (int)q.Y); await Task.Delay(250); }
    private static async Task Clic(FrameworkElement e) { await Va(e); mouse_event(2, 0, 0, 0, UIntPtr.Zero); await Task.Delay(120); mouse_event(4, 0, 0, 0, UIntPtr.Zero); await Task.Delay(600); }
    private static async Task Glisse(FrameworkElement a, FrameworkElement b) { await Va(a); mouse_event(2, 0, 0, 0, UIntPtr.Zero); await Task.Delay(150); mouse_event(1, 12, 3, 0, UIntPtr.Zero); await Task.Delay(150); await Va(b, .3); mouse_event(1, 2, 1, 0, UIntPtr.Zero); await Task.Delay(200); mouse_event(4, 0, 0, 0, UIntPtr.Zero); await Task.Delay(700); }

    private static async Task Souris(SofcomWindow w, SofcomViewModel vm)
    {
        w.Topmost = true; w.Activate(); await Task.Delay(500); var S = SofcomSquad.Instance; void E(string t) => _log.WriteLine($"  souris {t}: place '{S.MyPost.Place}' chef '{S.MyPost.Leads}' | {vm.Live.CountText} | avis '{vm.Notice}'");
        FrameworkElement Texte(string x) => Cherche<System.Windows.Controls.TextBlock>(w, q => q.Text == x);
        FrameworkElement Bouton(string x, Func<object, bool> d) => Cherche<System.Windows.Controls.Button>(w, q => (q.Content as string) == x && d(q.DataContext));
        vm.ShowList = true; await Task.Delay(500); await Shot(w, "3-sansplace"); E("depart");
        await Clic(Bouton("M'y mettre", d => d is SofcomSquadRow { Channel.Name: "BLUE 1" })); E("bouton M'y mettre BLUE 1");
        await Clic(Bouton("BLUE LEAD", d => d is SofcomSquadPerson)); E("bouton Chef"); await Shot(w, "3-chef");
        await Clic(Bouton("Retirer", d => d is SofcomSquadPerson)); E("bouton Plus chef");
        await Glisse(Texte("Kestrel (toi)"), Texte("RED 1")); E("nom glisse sur RED 1"); await Glisse(Texte("Kestrel (toi)"), Texte("Sans place")); E("nom glisse sur Sans place");
        await Glisse(Texte("Kestrel (toi)"), Texte("RED 2")); E("nom glisse sur RED 2"); await Clic(Bouton("Quitter ma place", _ => true)); E("quitter");
        await Clic(Cherche<System.Windows.Controls.RadioButton>(w, q => (q.Content as string) == "Organigramme")); E("onglet " + vm.ShowTree); await Clic(Bouton("Modifier", _ => true)); _log.WriteLine("  souris modifier " + vm.Tree.IsEditing);
        var bs = Cherche<System.Windows.Controls.ContentControl>(w, q => q.Tag is 9); var bb = Cherche<System.Windows.Controls.ContentControl>(w, q => q.Tag is 11); await Va(bs, .06); mouse_event(2, 0, 0, 0, UIntPtr.Zero); await Task.Delay(150); mouse_event(1, 10, 2, 0, UIntPtr.Zero); await Task.Delay(150); await Va(bb); mouse_event(1, 2, 1, 0, UIntPtr.Zero); await Task.Delay(200); mouse_event(4, 0, 0, 0, UIntPtr.Zero); await Task.Delay(600);
        _log.WriteLine("  souris SUPPORT glisse sur AIR 1: sous " + SofcomTable.Instance.Shown.Channels[8].Parent + " (11 attendu)"); await Clic(Bouton("Annuler", _ => true)); _log.WriteLine("  souris annuler " + vm.Tree.IsEditing + " sous " + SofcomTable.Instance.Shown.Channels[8].Parent);
        vm.ShowList = true; w.Topmost = false; SetCursorPos(5, 5); await Task.Delay(300);
    }

    private static async Task VoixMenu(SofcomWindow w, SofcomViewModel vm)
    {
        var X = vm.Voices; var menu = (Popup)w.FindName("VoicesMenu"); string Etat() => $"ouvert {menu.IsOpen} on {X.IsOn} seul {X.IsAlone} | " + string.Join(" ", X.People.Select(p => p.Name + "=" + p.TrimText + (p.IsTalking ? "*" : ""))) + " | marge " + Common.Audio.Utility.VoiceLevels.HeadroomDb;
        _log.WriteLine("  voix depart " + Etat() + " remplace speex " + Common.Audio.Utility.VoiceLevels.IsEnabled);
        w.Topmost = true; w.Activate(); await Task.Delay(400); await Clic(Cherche<System.Windows.Controls.Button>(w, q => (q.Content as string) == "Voix")); _log.WriteLine("  voix clic " + Etat());
        var osp = Cherche<System.Windows.Controls.Slider>(menu.Child, q => ((SofcomVoiceRow)q.DataContext).Name == "Osprey"); var mer = Cherche<System.Windows.Controls.Slider>(menu.Child, q => ((SofcomVoiceRow)q.DataContext).Name == "Merlin");
        async Task Pose(FrameworkElement e, double f) { await Va(e, f); mouse_event(2, 0, 0, 0, UIntPtr.Zero); await Task.Delay(120); mouse_event(4, 0, 0, 0, UIntPtr.Zero); await Task.Delay(400); }
        await Pose(osp, .85); await Pose(mer, .2); _log.WriteLine("  voix curseurs " + Etat());
        vm.Options.RadioEffect = 50; await Task.Delay(300); _log.WriteLine("  voix effet 50 " + Etat()); vm.Options.RadioEffect = 100;
        Common.Audio.Utility.VoiceLevels.Get("Osprey").LevelDb = -40; var lignes = X.People;
        await Task.Delay(1800); _log.WriteLine("  voix memes lignes " + ReferenceEquals(lignes, X.People)); await Shot((FrameworkElement)menu.Child, "1-voix"); await Shot(w, "1-fenetre");
        var bo = Cherche<System.Windows.Controls.Button>(menu.Child, q => q.Command == X.ToggleCommand); await Clic(bo); _log.WriteLine("  voix eteint " + Etat()); await Shot((FrameworkElement)menu.Child, "1-voix-off"); await Clic(bo); _log.WriteLine("  voix rallume " + Etat());
        using (var j = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(SofcomSettings.Folder, "reglages.json")))) _log.WriteLine("  voix fichier " + j.RootElement.GetProperty("Voices").GetRawText().Replace("\r\n", " "));
        await Clic((FrameworkElement)w.FindName("ProfileButton")); await Task.Delay(300); _log.WriteLine("  voix clic a cote " + Etat()); ((Popup)w.FindName("ProfileMenu")).IsOpen = false;
        w.Topmost = false; SetCursorPos(5, 5); await Task.Delay(300);
    }

    private static async Task Escouade(SofcomWindow w, SofcomViewModel vm, Network.DCS.Models.DCSState.DCSPlayerRadioInfo live)
    {
        var me = Singletons.ClientStateSingleton.Instance.ShortGUID; var sq = vm.Squad;
        const string Z = "EAM;S2;";
        var osprey = await Faux.New("Osprey", Z + "0;;;1;0-"); var swift = await Faux.New("Swift", "EAM"); var merlin = await Faux.New("Merlin", Z + "0;;;1;0-");
        var T = SofcomTable.Instance; var V = vm.Live; var tr = vm.Tree; var op = vm.Options;
        string Court(string u) { if (u == null) return "rien"; var k = u.IndexOf("T="); if (k < 0) return u; var f = u.IndexOf(';', k); return u[..(k + 14)] + "...(" + ((f < 0 ? u.Length : f) - k) + " signes)" + (f < 0 ? "" : u[f..]); }
        string Liste() => string.Join(" ", sq.Rows.Select(r => r is SofcomSquadRow x ? "[" + x.Channel.ShortName + " " + x.CountText + (x.IsFolded ? " plie" : "") + "]" : ((SofcomSquadPerson)r).Name + "/" + ((SofcomSquadPerson)r).Note + ((SofcomSquadPerson)r).LeadsText)) + " || " + string.Join(",", sq.Unplaced.Select(u => u.Name)) + " || libres " + string.Join(",", sq.Free.Select(u => u.Name + "/" + u.Note));
        string Radios() => string.Join(" ", live.radios.Skip(1).Where(r => r.modulation != Common.Models.Player.Modulation.DISABLED).Select(r => r.name + "=" + r.freq / 1e6 + (r.volume == 1 ? "" : "v" + r.volume)));
        string Arme() => string.Join(",", V.Channels.Where(c => c.IsArmed).Select(c => c.ShortName));
        async Task L(string t) { await Task.Delay(1500); osprey.Seen.TryGetValue(me, out var m); _log.WriteLine($"* {t}\n    {Liste()}\n    {V.CountText} radios {Radios()} | arme {(vm.IsSquadMode ? Arme() : SofcomTalk.ArmedMask)}\n    recu par Osprey: {Court(m?.RadioInfo.unit)} avis '{vm.Notice}'"); }
        SofcomSquadPerson Per(string n) => sq.Rows.OfType<SofcomSquadPerson>().Concat(sq.Unplaced).Concat(sq.Free).First(p => p.Member.Name == n || (n == "" && p.IsMe));
        SofcomChannelViewModel C(string n) => V.Channels.First(c => c.Name == n);
        async Task Code(string c) { op.EditCode = c; op.ApplyCodeCommand.Execute(null); await Task.Delay(1800); _log.WriteLine($"  code '{c}': {op.CodeStatus} | bouton {op.ApplyCodeText} | a le code {op.HasCode} modifier {tr.CanEdit} version {T.Version}"); }

        vm.Channels[4].ToggleMuteCommand.Execute(null); SofcomTalk.SetArmedMask(6); await L("mode libre, SUPPORT coupe"); await VoixMenu(w, vm); _log.WriteLine("  petite fenetre " + vm.SmallChannels.Count);
        vm.SquadModeCommand.Execute(null); await L("escouade, sans place"); _log.WriteLine("  petite fenetre " + vm.SmallChannels.Count);
        await Code("court"); await Code("code d'essai 1"); op.ApplyCodeCommand.Execute(null); await Task.Delay(1800); _log.WriteLine("  creer: " + op.CodeStatus + " version " + T.Version + " " + op.TableStatus); await L("tableau cree : je l'envoie");
        osprey.Say(Z + "0;;;1;" + T.Id); await L("Osprey l'a, pas Merlin"); merlin.Say(Z + "0;;;1;" + T.Id); await L("tous a jour : plus rien a envoyer");
        await Souris(w, vm);
        op.ForgetCodeCommand.Execute(null); _log.WriteLine("  oublie: modifier " + tr.CanEdit); await Code("mauvais code 99"); await Code("code d'essai 1");
        vm.ShowTree = true; tr.EditCommand.Execute(null); C("SQUAD AIR").Frequency = "260"; C("AIR 1").Frequency = "261,5"; C("AIR 2").Frequency = "999"; _log.WriteLine("  avis " + vm.Notice); C("AIR 2").Frequency = "262"; C("AIR 1").Name = "red"; _log.WriteLine("  avis " + vm.Notice + " nom " + V.Channels[10].Name);
        tr.AddCommand.Execute(null); C("CANAL 1").Name = "RECON"; C("RECON").Frequency = "263"; tr.Move(C("RECON").Number, C("SQUAD AIR").Number, null); await Shot(w, "4-modifier"); _log.WriteLine("  pendant la modif, tableau en cours AIR 1=" + T.Current.Channels[10].Frequency + " version " + T.Version);
        vm.ShowList = true; _log.WriteLine("  liste refusee: " + vm.ShowList + " " + vm.Notice); tr.DoneCommand.Execute(null); await L("modifie, version " + T.Version);
        // une version signee par quelqu'un d'autre qui a le code, une fausse, et une d'un autre code
        SofcomTable Autre() => (SofcomTable)Activator.CreateInstance(typeof(SofcomTable), true);
        var b = Autre(); var d = b.Current.Copy("x"); d.Channels[2].Name = "ROUGE"; d.Channels[2].Frequency = 252.75; b.Publish(d); var bon = b.Payload; var idBon = b.Id;
        var x = Autre(); x.Reset(); x.SetCode("un autre code", SofcomTable.GetPrivateKey("un autre code"), true); for (var k = 0; k < 6; k++) x.Publish(x.Current); var pirate = x.Payload; var idPirate = x.Id;
        merlin.Say(Z + "0;;;1;" + idPirate + ";T=" + pirate); await L("tableau d'un autre code, version 7 : refuse, version " + T.Version);
        merlin.Say(Z + "0;;;1;9-abcdef;T=" + bon[..20] + (bon[20] == 'A' ? 'B' : 'A') + bon[21..]); await L("tableau abime : refuse, version " + T.Version); merlin.Say(Z + "0;;;1;" + T.Id);
        osprey.Say(Z + "1;SUNRAY;;1;" + T.Id + ";" + me + "=21=RED 1=RED;" + swift.Guid + "=1=BLUE 1="); await L("SUNRAY me met dans RED 1, chef de RED"); vm.ShowList = true; await Shot(w, "5-liste"); vm.ShowTree = true; await Task.Delay(4000); await Shot(w, "6-orga");
        osprey.Say(Z + "1;SUNRAY;;1;" + idBon + ";T=" + bon); await L("Osprey envoie la version " + T.Version + " : RED devient ROUGE"); merlin.Say(Z + "1;SQUAD AIR;;1;" + T.Id + ";" + me + "=25=AIR 1="); await L("le chef AIR me veut dans AIR 1 : refuse");
        sq.Rows.OfType<SofcomSquadRow>().First(q => q.Channel.Name == "SQUAD AIR").FoldCommand.Execute(null);
        sq.Place(Per("Merlin").Member, "RED 2"); await L("je veux prendre le chef AIR : refuse"); merlin.Say(Z + "2;;;1;" + T.Id); await Task.Delay(700); sq.Place(Per("Merlin").Member, "RED 2"); await L("Merlin sans place : je le prends");
        // allumer, eteindre, limite, oreille, volume, touches
        C("BLUE").ToggleTalkCommand.Execute(null); await L("je parle sur BLUE, il s'allume"); foreach (var n in new[] { "BLUE 1", "BLUE 2", "SUPPORT", "SQUAD AIR", "AIR 1", "AIR 2" }) C(n).ToggleMuteCommand.Execute(null); await L("dix au plus");
        C("BLUE 1").ToggleMuteCommand.Execute(null); C("RED 1").Volume = 40; C("RED 1").IsLeft = true; await Task.Delay(300); var rr = V.RadioOf(4); _log.WriteLine($"  RED 1 radio {rr} volume {live.radios[rr].volume} cote {Common.Audio.Providers.RadioMixingProvider.BalanceOverride(rr)} autre {Common.Audio.Providers.RadioMixingProvider.BalanceOverride(V.RadioOf(1))}");
        System.Collections.Generic.List<Common.Settings.Input.InputBindState> B(params Common.Settings.InputBinding[] on) => new[] { Common.Settings.InputBinding.Ptt, Common.Settings.InputBinding.NextRadio, Common.Settings.InputBinding.Switch1, Common.Settings.InputBinding.Squad4, Common.Settings.InputBinding.Squad7 }.Select(q => new Common.Settings.Input.InputBindState { MainDevice = new Common.Settings.Input.InputDevice { InputBind = q }, IsActive = on.Contains(q) }).ToList();
        string Voix() => string.Join(",", V.Channels.Where(c => V.RadioOf(c.Number) is var q and > 0 && (SofcomTalk.Pressed & (1 << q)) != 0).Select(c => c.ShortName)); var tm = (DispatcherTimer)typeof(SofcomViewModel).GetField("_timer", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(vm)!;
        async Task K(string t, params Common.Settings.InputBinding[] on) { SofcomTalk.UpdateKeys(B(on)); var v = Voix(); await Task.Delay(250); SofcomTalk.UpdateKeys(B(on)); _log.WriteLine($"  touche {t}: voix '{v}' puis '{Voix()}' arme {Arme()}"); SofcomTalk.UpdateKeys(B()); }
        await K("RED 1", Common.Settings.InputBinding.Squad4); await K("ancienne touche 1", Common.Settings.InputBinding.Switch1); await K("BLUE 1 eteint", Common.Settings.InputBinding.Squad7); await K("parler", Common.Settings.InputBinding.Ptt); for (var k = 0; k < 3; k++) { await K("suivant", Common.Settings.InputBinding.NextRadio); await Task.Delay(150); }
        await K("parler", Common.Settings.InputBinding.Ptt); await L("apres les touches"); var ov = new SofcomOverlay(vm, () => { }); ov.Show(); await Shot(ov, "8-reduit"); ov.Close();
        SofcomTalk.SetArmedMask(0); V.Set(V.OnMask & ~(1 << 7) & ~(1 << 8), 0); tr.Groups.First().ToggleCommand.Execute(null); await L(tr.Groups.First().Text);
        vm.FreeModeCommand.Execute(null); await L("retour en libre"); _log.WriteLine("  cote rendu " + (Common.Audio.Providers.RadioMixingProvider.BalanceOverride == null)); vm.SquadModeCommand.Execute(null); await L("retour en escouade");
        vm.ShowSettingsCommand.Execute(null); await Task.Delay(300); Find<System.Windows.Controls.TabControl>(w).SelectedIndex = 0; await Shot(w, "1-reglages"); Find<System.Windows.Controls.TabControl>(w).SelectedIndex = 3; await Shot(w, "9-reglages"); vm.HideSettingsCommand.Execute(null);
        sq.Place(Per("").Member, "SQUAD SOL"); await L("chef d'escouade SOL"); osprey.Say(Z + "3;;;1;" + T.Id); await Task.Delay(600); sq.Place(Per("").Member, "SUNRAY"); await L("je suis SUNRAY"); vm.ShowList = true; await Shot(w, "7-sunray");
        await Task.Delay(1500); _log.WriteLine($"* garde {vm.Settings.Place} on {vm.Settings.SquadOn} parle {vm.Settings.SquadTalksOn} libre {vm.Settings.ArmedChannels}; relu version {Autre().Version} code {Autre().CanEdit} ROUGE {Autre().Current.Channels[2].Name}");
        sq.LeaveCommand.Execute(null); await L("sans place"); osprey.Close(); swift.Close(); merlin.Close(); await Task.Delay(800); vm.FreeModeCommand.Execute(null); vm.Channels[4].ToggleMuteCommand.Execute(null); await L("libre, comme au debut"); _log.WriteLine("  voix apres leur depart seul " + vm.Voices.IsAlone + " " + vm.Voices.People.Count);
    }

    private static async Task Depart(SofcomWindow w, SofcomViewModel vm)
    {
        const string Z = "EAM;S2;"; var P = SofcomProfiles.Instance; var T = SofcomTable.Instance; var V = vm.Live; var op = vm.Options; var sq = vm.Squad;
        void Dit(string t, bool ok) => _log.WriteLine((ok ? "OK   " : "RATE ") + t);
        SofcomTable Autre() => (SofcomTable)Activator.CreateInstance(typeof(SofcomTable), true);
        string Prof() => P.Current.Name + ": " + string.Join(" ", P.Current.Channels.Where(c => c.Name != "").Select(c => c.Name + "=" + c.Frequency));
        SofcomChannelViewModel C(string n) => V.Channels.First(c => c.Name == n);
        _log.WriteLine("depart profils " + string.Join(", ", P.Profiles.Select(p => p.Name)) + " | " + Prof());
        Dit("profil Base au depart, deux canaux nommes, dix places", P.Current.Name == "Base" && P.Current.Channels.Count(c => c.Name != "") == 2 && P.Current.Channels.Count == 10);
        Dit("anciens canaux SRS gardes a part", P.Profiles.Any(p => p.Name == "Mes canaux SRS"));
        // la table de l'unite, faite par quelqu'un d'autre
        var cle = SofcomTable.GetPrivateKey("code de l'essai"); var lire = SofcomTable.GetReadKey("mot de passe essai");
        var e = Autre(); e.SetCode("code de l'essai", cle, true); var d = e.Current.Copy("x"); var k = 0; foreach (var c in d.Channels.Where(c => c.Name != "")) c.Frequency = 250 + k++;
        e.Publish(d); var clair = e.Payload; var idClair = e.Id; e.SetPassword(lire); var cache = e.Payload; var idCache = e.Id; Dit("celui qui a le code voit tout", !e.IsLocked && e.IsProtected && e.CanEdit && e.Current.Channels[2].Frequency == 252);
        byte[] Ouvre(string x) { x = x.Split('.')[0].Replace('-', '+').Replace('_', '/'); using var z = new System.IO.Compression.DeflateStream(new MemoryStream(Convert.FromBase64String(x.PadRight(x.Length + (4 - x.Length % 4) % 4, '='))), System.IO.Compression.CompressionMode.Decompress); var m = new MemoryStream(); z.CopyTo(m); return m.ToArray(); }
        var texte = System.Text.Encoding.UTF8.GetString(Ouvre(cache)); Dit("RED absent du texte envoye, SUNRAY dedans", texte.Contains("RED\t?") && !texte.Contains("\t252\t") && texte.Contains("SUNRAY\t250\t"));
        File.Delete(Path.Combine(SofcomSettings.Folder, "escouade.json")); T.Reset();
        vm.SelectedServer.Address = "127.0.0.1:5002"; vm.SelectedServer.Password = "essai"; vm.ConnectCommand.Execute(null); for (var i = 0; i < 160 && !vm.IsOnline; i++) await Task.Delay(200); await Task.Delay(1000); _log.WriteLine("en ligne " + vm.IsOnline + " " + vm.Error); await Shot(w, "0-base-seul");
        var osprey = await Faux.New("Osprey", Z + "0;;;1;" + idCache + ";T=" + cache); await Task.Delay(1800);
        _log.WriteLine(Prof()); Dit("SUNRAY et GENERAL remplis tout seuls", P.Current.Name == "Base" && P.Current.Channels[0].Frequency == 250 && P.Current.Channels[1].Frequency == 262); await Shot(w, "0-base");
        var live = Singletons.ClientStateSingleton.Instance.DcsPlayerRadioInfo; string Radios() => string.Join(" ", live.radios.Skip(1).Where(r => r.modulation != Common.Models.Player.Modulation.DISABLED).Select(r => r.name + "=" + r.freq / 1e6)); Dit("radios " + Radios(), Radios() == "SUNRAY=250 GENERAL=262");
        string Vus() => string.Join(" ", vm.Channels.Where(c => c.IsInConsole).Select(c => c.IsAddButton ? "[+]" : c.ShortName));
        Dit("console: " + Vus(), Vus() == "SUNRAY GENERAL [+]"); w.Topmost = true; w.Activate(); await Task.Delay(400);
        FrameworkElement Plus() => Cherche<System.Windows.Controls.Button>(w, q => q.IsVisible && q.Command != null && q.Command == (q.DataContext as SofcomChannelViewModel)?.AddCommand);
        await Clic(Plus()); await Task.Delay(300); var foc = System.Windows.Input.Keyboard.FocusedElement as System.Windows.Controls.TextBox; Dit("clic sur le bouton: " + Vus() + ", curseur dans " + (foc == null ? "rien" : System.Windows.Automation.AutomationProperties.GetName(foc)), Vus() == "SUNRAY GENERAL Canal 3 [+]" && foc != null && foc.DataContext == vm.Channels[2]);
        vm.Channels[2].Frequency = "270.5"; vm.Channels[2].Name = "ESSAI"; await Task.Delay(500); Dit("canal ajoute " + Radios(), Radios().EndsWith("ESSAI=270.5")); await Shot(w, "0-ajouter");
        await Va(Cherche<System.Windows.Controls.TextBox>(w, q => q.IsVisible && q.DataContext == vm.Channels[2])); await Task.Delay(300); await Shot(w, "0-enlever"); await Clic(Cherche<System.Windows.Controls.Button>(w, q => (q.Content as string) == "Enlever" && q.DataContext == vm.Channels[2])); Dit("clic sur Enlever: " + Vus() + " " + Radios(), Vus() == "SUNRAY GENERAL [+]" && Radios() == "SUNRAY=250 GENERAL=262");
        P.SetLocked(true); await Task.Delay(300); Dit("profil verrouille: " + Vus(), Vus() == "SUNRAY GENERAL" && !vm.Channels[0].CanRemove); P.SetLocked(false); await Task.Delay(300); w.Topmost = false; SetCursorPos(5, 5);
        var dix = P.Current; P.Apply(P.Profiles.First(p => p.Name == "Mes canaux SRS")); await Task.Delay(300); _log.WriteLine("profil SRS: " + Vus()); P.Apply(dix); await Task.Delay(300); Dit("retour sur Base: " + Vus(), Vus() == "SUNRAY GENERAL [+]");
        vm.SquadModeCommand.Execute(null); vm.ShowList = true; await Task.Delay(800); sq.Place(sq.Unplaced.First(p => p.IsMe).Member, "RED 1"); await Task.Delay(800);
        Dit("RED 1 masque, rien ecoute dessus: " + C("RED 1").Frequency + " " + V.CountText + " radios " + Radios(), C("RED 1").Frequency == "Masqué" && V.OnMask == 0); await Shot(w, "0-masque");
        C("RED").ToggleMuteCommand.Execute(null); _log.WriteLine("avis " + vm.Notice); Dit("impossible d'allumer RED", V.OnMask == 0); C("SUNRAY").ToggleMuteCommand.Execute(null); Dit("SUNRAY s'allume", V.CountText == "1/10");
        async Task Mdp(string x) { op.SquadPassword = x; op.ApplyPasswordCommand.Execute(null); await Task.Delay(2000); _log.WriteLine($"  mot de passe '{x}': {op.PasswordStatus}"); }
        await Mdp("court"); await Mdp("mauvais mot de passe"); Dit("toujours masque", T.IsLocked);
        await Clic(Cherche<System.Windows.Controls.TextBox>(w, q => System.Windows.Automation.AutomationProperties.GetName(q) == "Mot de passe de l'escouade")); op.SquadPassword = "mot de passe essai"; w.Topmost = true; await Clic(Cherche<System.Windows.Controls.Button>(w, q => (q.Content as string) == "Valider")); w.Topmost = false; await Task.Delay(2000);
        Dit("ouvert avec un vrai clic: " + Radios() + " parle " + string.Join(",", V.Channels.Where(c => c.IsArmed).Select(c => c.Name)), !T.IsLocked && C("RED 1").Frequency == "253.000" && Radios().Contains("RED 1=253")); await Shot(w, "0-ouvert"); Dit("pas de droit de modifier", !T.CanEdit);
        Dit("relu apres redemarrage", !Autre().IsLocked && Autre().Version == T.Version); osprey.Seen.TryGetValue(Singletons.ClientStateSingleton.Instance.ShortGUID, out var vu); _log.WriteLine("ce que les autres recoivent de mes radios: " + string.Join(" ", vu?.RadioInfo.radios.Where(r => r.freq > 1).Select(r => (r.freq / 1e6).ToString()) ?? new[] { "rien" }));
        osprey.Say(Z + "0;;;1;" + idClair + ";T=" + clair); await Task.Delay(1200); Dit("ancienne version en clair refusee", T.Version == 3 && T.IsProtected);
        // le mot de passe change
        e = Autre(); e.SetCode("code de l'essai", cle, false); e.SetPassword(SofcomTable.GetReadKey("un autre mot de passe")); osprey.Say(Z + "0;;;1;" + e.Id + ";T=" + e.Payload); await Task.Delay(1500); Dit("nouveau mot de passe: masque de nouveau, " + V.CountText, T.IsLocked && T.Version == 4); await Mdp("mot de passe essai"); Dit("l'ancien ne marche plus", T.IsLocked);
        op.EditCode = "code de l'essai"; op.ApplyCodeCommand.Execute(null); await Task.Delay(2000); Dit("le code ouvre sans mot de passe " + op.CodeStatus, !T.IsLocked && T.CanEdit);
        vm.ShowSettingsCommand.Execute(null); await Task.Delay(300); Find<System.Windows.Controls.TabControl>(w).SelectedIndex = 3; await Shot(w, "0-reglages"); vm.HideSettingsCommand.Execute(null);
        op.RemovePasswordCommand.Execute(null); await Task.Delay(800); Dit("mot de passe enleve, version " + T.Version, !T.IsProtected && T.Payload.Length > 0 && !System.Text.Encoding.UTF8.GetString(Ouvre(T.Payload)).Contains("?")); vm.ShowTree = true; vm.Tree.EditCommand.Execute(null); C("RED").Frequency = "300"; vm.Tree.DoneCommand.Execute(null); Dit("modifier ne remet pas de mot de passe", !T.IsProtected && T.Current.Channels[2].Frequency == 300);
        await Mdp("encore un mot de passe"); vm.Tree.EditCommand.Execute(null); C("GENERAL").Frequency = "280"; vm.Tree.DoneCommand.Execute(null); await Task.Delay(500); Dit("modifier garde le mot de passe, GENERAL suit dans Base", T.IsProtected && !T.IsLocked && P.Current.Channels[1].Frequency == 280);
        vm.ShowList = true; sq.LeaveCommand.Execute(null); vm.FreeModeCommand.Execute(null); await Task.Delay(500); Dit("retour en Standard " + Radios(), Radios() == "SUNRAY=250 GENERAL=280"); P.SetFrequency(1, 299); P.FollowTable(T.Current, T.Current); Dit("frequence tapee gardee", P.Current.Channels[0].Frequency == 299);
        osprey.Close(); T.Reset(); op.ReloadCode(); vm.DisconnectCommand.Execute(null); await Task.Delay(2500);
    }

    private static async Task Orbat(SofcomWindow w, SofcomViewModel vm)
    {
        const string Z = "EAM;S2;"; var T = SofcomTable.Instance; var S = SofcomSquad.Instance; var sq = vm.Squad; var op = vm.Options; var me = Singletons.ClientStateSingleton.Instance.ShortGUID;
        void Dit(string t, bool ok) => _log.WriteLine((ok ? "OK   " : "RATE ") + "orbat " + t);
        string Refus(Action a) { try { a(); return ""; } catch (FormatException e) { return e.Message; } }
        SofcomPost Ou(string n) => sq.Rows.OfType<SofcomSquadPerson>().Concat(sq.Unplaced).Concat(sq.Free).First(p => p.Member.Name == n || (n == "" && p.IsMe)).Member.Post;
        string Arbre() => string.Join(" ", System.Linq.Enumerable.Range(1, 20).Where(n => T.Current.Channels[n - 1].Name != "").Select(n => T.Current.Channels[n - 1].Name + "<" + SofcomTree.ParentOf(T.Current, n) + "=" + T.Current.Channels[n - 1].Frequency));
        // une radio qui obeit comme une vraie : elle prend l'ordre, puis dit sa nouvelle place
        void Obeit(Faux f) { if (!f.Seen.TryGetValue(me, out var m) || SofcomSquad.Read(m.RadioInfo?.unit) is not { } n || !n.Orders.TryGetValue(f.Guid, out var o)) return; f.Say(Z + o.Version + ";" + o.Post.Place + ";" + o.Post.Leads + ";1;" + T.Id); }
        T.Reset(); op.ReloadCode(); T.SetCode("code orbat", SofcomTable.GetPrivateKey("code orbat"), true); var d = T.Current.Copy("x"); var k = 0; foreach (var c in d.Channels.Where(c => c.Name != "")) c.Frequency = 250 + k++; T.Publish(d);
        vm.SquadModeCommand.Execute(null); vm.ShowList = true; await Task.Delay(800); _log.WriteLine("orbat depart " + Arbre());
        Dit("fichier qui n'est pas un orbat: " + Refus(() => SofcomOrbat.Load(Path.Combine(_dir, "essai-canaux.json"))), Refus(() => SofcomOrbat.Load(Path.Combine(_dir, "essai-canaux.json"))) != "" && Refus(() => SofcomOrbat.Read("abc")) != "" && Refus(() => SofcomOrbat.Read("null")) != "" && Refus(() => SofcomOrbat.Read("{\"type\":\"sofcom-escouades\",\"version\":2,\"groupes\":[]}")).Contains("plus récente"));
        const string G = "{\"nom\":\"SUNRAY\",\"sous\":\"\"},{\"nom\":\"SQUAD SOL\",\"sous\":\"SUNRAY\"},{\"nom\":\"RED\",\"sous\":\"SQUAD SOL\"},{\"nom\":\"RED 1\",\"sous\":\"RED\"},{\"nom\":\"ALPHA\",\"sous\":\"SQUAD SOL\"},{\"nom\":\"SQUAD AIR\",\"sous\":\"SUNRAY\"},{\"nom\":\"AIR 1\",\"sous\":\"SQUAD AIR\"}";
        string F(string places) => "{\"type\":\"sofcom-escouades\",\"version\":1,\"nom\":\"Essai\",\"groupes\":[" + G + "],\"places\":[" + places + "]}";
        string Pl(string n, string g, string c = "") => "{\"nom\":\"" + n + "\",\"groupe\":\"" + g + "\",\"chef\":\"" + c + "\"}";
        var orb = SofcomOrbat.Read(F(string.Join(",", Pl("Kestrel", "SUNRAY"), Pl("OSPREY", "ALPHA", "ALPHA"), Pl("swift", "RED 1"), Pl("Mérlin-1", "RED 1", "RED"), Pl("Absent", "AIR 1"))));
        var osprey = await Faux.New("Osprey", Z + "0;;;1;0-"); var swift = await Faux.New("Swift", "EAM"); await Task.Delay(1200);
        var avant = T.Version; sq.StartOrbat(orb, true); await Task.Delay(300); _log.WriteLine("orbat apres " + Arbre()); await Task.Delay(1500);
        Dit("organigramme change une fois, version " + T.Version, T.Version == avant + 1); var red = T.Current.Channels[2]; Dit("RED garde sa frequence, ALPHA sans", red.Name == "RED" && red.Frequency == 252 && T.Current.Channels.First(c => c.Name == "ALPHA").Frequency == 0 && T.Current.Channels.Any(c => c.Name == "GENERAL" && c.Frequency != 0) && T.Current.Channels.All(c => c.Name != "BLUE"));
        Dit("je suis a SUNRAY " + S.MyPost, S.MyPost.Place == "SUNRAY"); Dit("Swift, sur SRS, dans RED 1 " + Ou("Swift"), Ou("Swift").Place == "RED 1"); Dit("Osprey attend le nouvel organigramme " + Ou("Osprey"), Ou("Osprey").Place == "" && sq.OrbatText.Contains("OSPREY")); _log.WriteLine(sq.OrbatText);
        osprey.Say(Z + "0;;;1;" + T.Id); await Task.Delay(1500); Obeit(osprey); await Task.Delay(1000); Dit("Osprey l'a recu: ALPHA LEAD " + osprey.Unit, osprey.Unit.Contains(";ALPHA;ALPHA;1;") && Ou("Osprey").Leads == "ALPHA");
        var merlin = await Faux.New("Merlin 1", Z + "0;;;1;" + T.Id); await Task.Delay(1500); Obeit(merlin); await Task.Delay(1000); Dit("Merlin arrive plus tard, ecrit autrement: RED LEAD " + merlin.Unit, merlin.Unit.Contains(";RED 1;RED;1;")); Dit("reste seulement Absent: " + sq.OrbatText.Replace("\n", " / "), sq.OrbatText.EndsWith("placés : Absent."));
        await Shot(w, "orbat-liste"); var bouton = Cherche<System.Windows.Controls.Button>(w, q => (q.Content as string) == "Ouvrir un ORBAT"); Dit("bouton visible, entier", bouton != null && bouton.ActualHeight >= 30 && bouton.TransformToAncestor(w).Transform(new Point(0, bouton.ActualHeight)).Y < w.ActualHeight);
        sq.Place(sq.Rows.OfType<SofcomSquadPerson>().First(p => p.Member.Name == "Merlin 1").Member, "SQUAD AIR"); await Task.Delay(800); Obeit(merlin); await Task.Delay(1200); Dit("deplace a la main ensuite, il y reste " + Ou("Merlin 1"), Ou("Merlin 1").Place == "SQUAD AIR");
        avant = T.Version; sq.StartOrbat(orb, true); await Task.Delay(1000); Dit("rouvert: organigramme inchange, version " + T.Version, T.Version == avant); Obeit(merlin); await Task.Delay(800); Dit("rouvert: Merlin revient " + Ou("Merlin 1"), Ou("Merlin 1").Place == "RED 1");
        // le vrai fichier du site, 19 groupes
        var site = SofcomOrbat.Load(Path.Combine(_dir, "essai-orbat.json")); sq.StartOrbat(site, true); await Task.Delay(1000); _log.WriteLine("orbat site " + Arbre()); Dit("fichier du site: " + site.Groups.Count + " groupes", site.Groups.All(g => SofcomTree.Find(T.Current, g.Name) != 0 && SofcomTree.ParentOf(T.Current, SofcomTree.Find(T.Current, g.Name)) == (g.Under == "" ? 0 : SofcomTree.Find(T.Current, g.Under)))); await Shot(w, "orbat-site");
        // sans le code
        op.ForgetCodeCommand.Execute(null); avant = T.Version; sq.LeaveCommand.Execute(null); await Task.Delay(600); sq.StartOrbat(SofcomOrbat.Read(F(string.Join(",", Pl("Kestrel", "RED"), Pl("Osprey", "RED")))), true); await Task.Delay(1000); Dit("sans le code ni LEAD: je suis place, pas Osprey: " + sq.OrbatText.Replace("\n", " / "), T.Version == avant && S.MyPost.Place == "RED" && sq.OrbatText.Contains("commandement"));
        var z = (FrameworkElement)Cherche<System.Windows.Controls.Border>(w, q => q.Name == "OutsideZone"); Dit("la zone Sans place reste visible: " + (int)z.ActualHeight, z.ActualHeight >= 70); Set(vm, "Notice", ""); await Shot(w, "orbat-sans-code"); osprey.Close(); swift.Close(); merlin.Close(); sq.LeaveCommand.Execute(null); vm.FreeModeCommand.Execute(null); T.Reset(); op.ReloadCode(); await Task.Delay(1000);
    }

    public static async Task RunAsync(SofcomWindow w, SofcomViewModel vm)
    {
        try
        {
            void Vue() { }
            string Levels() => string.Join(" ", vm.Channels.Take(7).Select(c => c.Volume + (c.IsMuted ? "coupe" : "") + (c.IsLeft ? "G" : c.IsRight ? "D" : ""))) + " parle " + SofcomTalk.ArmedMask;
            var mem = Environment.GetEnvironmentVariable("SOFCOM_MEM");
            if (mem == "1") { vm.Channels[0].Volume = 35; vm.Channels[1].ToggleMuteCommand.Execute(null); vm.Channels[2].IsLeft = true; vm.Channels[5].IsRight = true; SofcomTalk.SetArmedMask(12); await Task.Delay(2500); }
            if (mem != null)
            {
                vm.Channels[0].GetType(); Set(vm, "IsOnline", true); await Shot(w, "7-memoire" + mem);
                var radios = new System.Collections.Generic.List<string>(); void Walk(DependencyObject o) { for (var i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) { var c = VisualTreeHelper.GetChild(o, i); if (c is System.Windows.Controls.RadioButton { IsChecked: true, IsVisible: true } r) radios.Add((string)r.Content); Walk(c); } } Walk(w);
                var ov1 = Common.Audio.Utility.VoiceLevels.Get("Osprey"); _log.WriteLine($"voix Osprey {ov1.TrimDb} niveau {ov1.LevelDb} egaliseur {vm.Voices.IsOn}"); _log.WriteLine("niveaux " + Levels() + " affiche " + string.Join(" ", radios)); File.WriteAllText(Path.Combine(_dir, "mem" + mem + ".txt"), _log.ToString()); Environment.Exit(0);
            }
            if (Environment.GetEnvironmentVariable("SOFCOM_MAJ") != null)
            {
                vm.Update.Start(); for (var t = 0; t < 60 && !vm.Update.IsReady; t++) await Task.Delay(250);
                vm.SelectedServer.Address = "radio.exemple"; await Shot(w, "8-maj");
                vm.ShowSettingsCommand.Execute(null); await Task.Delay(300); Find<System.Windows.Controls.TabControl>(w).SelectedIndex = 4; await Shot(w, "9-maj");
                Environment.SetEnvironmentVariable("SOFCOM_MAJ", null); Environment.SetEnvironmentVariable("SOFCOM_CAPTURE", null);
                typeof(SofcomWindow).GetMethod("Update_Click", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(w, new object[] { w, null }); return;
            }
            ((DispatcherTimer)typeof(SofcomViewModel).GetField("_timer", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(vm)!).Stop();
            var P = SofcomProfiles.Instance;
            ((DispatcherTimer)typeof(SofcomViewModel).GetField("_timer", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(vm)!).Start();
            await Depart(w, vm);
            P.Import(System.IO.Path.Combine(_dir, "essai-canaux.json"));
            Vue(); _log.WriteLine("arbre " + vm.ShowTree);
            _log.WriteLine((vm.Channels.All(c => c.IsShown) ? "OK   " : "RATE ") + "profil SOFCOM: les dix canaux affiches");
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
            await Shot(w, "1-connecte");
            var tm = (DispatcherTimer)typeof(SofcomViewModel).GetField("_timer", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(vm)!; tm.Stop();
            Vue(); Set(vm.Channels[0], "IsReceiving", true); Set(vm.Channels[0], "Status", "Kestrel"); SofcomTalk.SetArmedMask(6); vm.Channels[4].ToggleMuteCommand.Execute(null); foreach (var c in vm.Channels) c.Refresh(); Set(vm.Channels[0], "IsReceiving", true); Set(vm.Channels[0], "Status", "Kestrel"); Set(vm.Channels[2], "IsTransmitting", true); await Shot(w, "2-console");
            
            var ov = new SofcomOverlay(vm, () => { }); ov.Show(); await Shot(ov, "4-reduit"); ov.Close(); vm.Channels[4].ToggleMuteCommand.Execute(null); Set(vm.Channels[0], "IsReceiving", false); Vue(); tm.Start();
            await Escouade(w, vm, live);
            await Orbat(w, vm);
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
