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
            var P = SofcomProfiles.Instance; var ch = vm.Channels;
            P.Import(System.IO.Path.Combine(_dir, "essai-canaux.json"));
            string Dump() { string D(int n, string t) => string.Concat(SofcomTree.Children(P.Current, n).Select(c => t + ch[c - 1].Name + "\n" + D(c, t + "  "))); return D(0, "") + "A PART " + string.Join(",", SofcomTree.Children(P.Current, -1).Select(c => ch[c - 1].Name)); }
            _log.WriteLine(Dump());
            Set(vm, "IsOnline", true); Set(vm, "IsVoiceReady", true); Set(vm, "OnlineText", "6 en ligne"); Set(vm, "TalkCountText", "Tu parles sur 3/3"); Set(vm, "MicLevel", 62.0); Set(vm, "MicAdvice", "Bon niveau");
            vm.SwitchViewCommand.Execute(null);
            void R() { foreach (var c in ch) c.Refresh(); vm.Tree.Refresh(); }
            R(); vm.Tree.Groups[0].ToggleCommand.Execute(null); _log.WriteLine("groupe " + vm.Tree.Groups[0].Text + " " + vm.Tree.Groups[0].IsOn + " " + SofcomTalk.ArmedCount + " groupes " + vm.Tree.Groups.Count);
            vm.Tree.Selected = ch[2]; R();
            Set(ch[2], "IsReceiving", true); Set(ch[2], "Status", "Kestrel"); Set(ch[8], "IsMuted", true); Set(ch[8], "Status", "Coupé");
            await Shot(w, "1-arbre");
            Set(ch[8], "IsMuted", false);
            vm.Tree.EditCommand.Execute(null); await Task.Delay(400);
            var view = Find<SofcomTreeView>(w); var F = BindingFlags.NonPublic | BindingFlags.Instance;
            var boxes = (System.Collections.Generic.Dictionary<int, FrameworkElement>)typeof(SofcomTreeView).GetField("_boxes", F)!.GetValue(view)!;
            void Drag(int from, int to, double fx, double fy)
            {
                var b = (Rect)typeof(SofcomTreeView).GetMethod("Bounds", F)!.Invoke(view, new object[] { boxes[to] })!;
                typeof(SofcomTreeView).GetField("_dragged", F)!.SetValue(view, from);
                typeof(SofcomTreeView).GetField("_isDragging", F)!.SetValue(view, true);
                typeof(SofcomTreeView).GetMethod("ShowDrag", F)!.Invoke(view, new object[] { new Point(b.Left + b.Width * fx, b.Top + b.Height * fy) });
            }
            async Task Drop(string t) { typeof(SofcomTreeView).GetMethod("Stage_PreviewMouseLeftButtonUp", F)!.Invoke(view, new object[] { view, null }); await Task.Delay(300); _log.WriteLine("--- " + t + "\n" + Dump()); }
            Drag(5, 1, .5, .5); await Shot(w, "2-modifier"); await Drop("SUPPORT sous SUNRAY");
            Drag(5, 2, .1, .5); await Drop("SUPPORT a gauche de SQUAD");
            Drag(7, 6, .5, .1); await Drop("RED 2 avant RED 1");
            Drag(3, 6, .5, .5); await Drop("RED sous RED 1 (refuse)"); _log.WriteLine(vm.Notice);
            Drag(4, 10, .5, .9); await Drop("BLUE a part (BLUE 1 et 2 remontent)");
            vm.Tree.RemoveCommand.Execute(ch[9]); await Task.Delay(200); _log.WriteLine("--- GENERAL enleve\n" + Dump());
            vm.Tree.AddCommand.Execute(null); await Task.Delay(200); _log.WriteLine("--- ajoute\n" + Dump() + " " + ch[9].Frequency);
            vm.Tree.DoneCommand.Execute(null); await Shot(w, "3-apres");
            var file = System.IO.Path.Combine(_dir, "x.json"); P.SetPlacesLocked(true); P.Export(file); _log.WriteLine(File.ReadAllText(file)[..330]);
            _log.WriteLine("places verrouillees: modifier visible " + vm.Tree.CanEdit + " " + vm.Tree.LockText);
            vm.Tree.LockCommand.Execute(null); _log.WriteLine(vm.Tree.LockText); vm.Tree.LockCommand.Execute(null); _log.WriteLine("ouvert " + vm.Tree.CanEdit);
            var avant = Dump(); vm.Tree.EditCommand.Execute(null); vm.Tree.Move(1, -1, null); vm.Tree.CancelCommand.Execute(null); await Task.Delay(200); _log.WriteLine("annuler remet tout: " + (avant == Dump()) + " edition " + vm.Tree.IsEditing);
            P.Import(file); _log.WriteLine("import garde l'arbre: " + (avant == Dump()) + " verrou " + P.Current.PlacesLocked);
            var srs = SofcomProfiles.Parse("[{\"name\":\"I\",\"freq\":1,\"modulation\":2},{\"name\":\"A\",\"freq\":251000000,\"modulation\":0,\"sous\":0},{\"name\":\"B\",\"freq\":252000000,\"modulation\":0,\"sous\":1}" + string.Concat(Enumerable.Repeat(",{\"name\":\"\",\"freq\":1,\"modulation\":3}", 8)) + "]", "s"); _log.WriteLine("fichier SRS avec places: B sous " + SofcomTree.ParentOf(srs, 2));
            var boucle = SofcomProfiles.Parse("{\"canaux\":[{\"nom\":\"A\",\"frequence\":251,\"sous\":2},{\"nom\":\"B\",\"frequence\":252,\"sous\":1},{\"nom\":\"C\",\"frequence\":253,\"sous\":99}]}", "b"); _log.WriteLine("fichier abime, a part: " + SofcomTree.Children(boucle, -1).Count);
            P.Apply(P.Profiles.First(x => x.Name == "SOFCOM")); vm.Tree.LockCommand.Execute(null); w.Width = 900; w.Height = 620; await Shot(w, "4-petit");
            vm.SwitchViewCommand.Execute(null); await Shot(w, "5-console");
        }
        catch (Exception e) { _log.WriteLine("CRASH " + e); }
        End();
    }
}
