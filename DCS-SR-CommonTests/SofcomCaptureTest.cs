using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;

[TestClass]
public class SofcomCaptureTest
{
    [TestMethod]
    public void Capture()
    {
        var summary = Environment.GetEnvironmentVariable("GITHUB_STEP_SUMMARY");
        if (summary == null) return;
        var root = Environment.GetEnvironmentVariable("GITHUB_WORKSPACE");
        var bin = Path.Combine(root, "DCS-SR-Client", "bin");
        string exe = null;
        for (var i = 0; i < 60 && exe == null; i++)
        {
            Thread.Sleep(5000);
            if (Directory.Exists(bin)) exe = Directory.GetFiles(bin, "SR-ClientRadio.exe", SearchOption.AllDirectories).FirstOrDefault();
        }
        var text = new StringWriter();
        if (exe == null) text.WriteLine("exe introuvable");
        else
        {
            Thread.Sleep(20000);
            var dir = Directory.CreateTempSubdirectory().FullName;
            var info = new ProcessStartInfo(exe) { WorkingDirectory = Path.GetDirectoryName(exe), UseShellExecute = false, RedirectStandardError = true };
            info.Environment["SOFCOM_CAPTURE"] = dir;
            var p = Process.Start(info);
            var err = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(90000)) { text.WriteLine("BLOQUÉ"); p.Kill(true); }
            else text.WriteLine("sortie " + p.ExitCode);
            text.WriteLine(err.Wait(3000) ? err.Result : "");
            var log = Path.Combine(dir, "log.txt");
            if (File.Exists(log)) text.WriteLine(File.ReadAllText(log));
            foreach (var png in Directory.GetFiles(dir, "*.png").OrderBy(x => x))
                text.WriteLine("IMG " + Path.GetFileName(png) + " " + Convert.ToBase64String(File.ReadAllBytes(png)) + " FIN");
        }
        File.AppendAllText(summary, "```\n" + text + "\n```\n");
    }
}
