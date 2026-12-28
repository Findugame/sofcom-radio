using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Settings;
using Microsoft.Win32;
using NLog;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.Sofcom;

/// <summary>
///     Settings live in the user's folder. The first time, they are copied from the SRS already installed,
///     so a player finds their keys, server and channels. SRS itself is only read, never changed.
/// </summary>
public static class SofcomImport
{
    // Where our installer puts SRS away when it replaces it, see sofcom-radio.iss
    private const string ReplacedFolder = "Client-remplace-par-SOFCOM";
    private const string RadiosFile = "awacs-radios.json";
    private static readonly Logger Logger = LogManager.GetCurrentClassLogger();

    private static readonly Lazy<string> SrsClientFolder = new(FindSrsClientFolder);

    /// <summary>Must run before anything reads a setting.</summary>
    public static void PrepareSettings()
    {
        // someone who starts the program with their own settings folder keeps it
        if (Environment.GetCommandLineArgs().Any(a => a.Trim().StartsWith("-cfg="))) return;

        try
        {
            Directory.CreateDirectory(SofcomSettings.Folder);

            if (!File.Exists(Path.Combine(SofcomSettings.Folder, "global.cfg")) && SrsClientFolder.Value != null)
                foreach (var file in Directory.GetFiles(SrsClientFolder.Value, "*.cfg"))
                    File.Copy(file, Path.Combine(SofcomSettings.Folder, Path.GetFileName(file)), false);
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Unable to copy the SRS settings, starting with new ones");
        }

        GlobalSettingsStore.Path = SofcomSettings.Folder + Path.DirectorySeparatorChar;
    }

    public static ObservableCollection<SofcomServer> FindServers()
    {
        var servers = new ObservableCollection<SofcomServer>();

        try
        {
            var file = SrsClientFolder.Value == null
                ? null
                : Path.Combine(SrsClientFolder.Value, "FavouriteServers.csv");

            if (file != null && File.Exists(file))
                // name, address, default, EAM password
                foreach (var parts in File.ReadAllLines(file).Select(l => l.Split(',')).Where(p => p.Length >= 3)
                             .OrderByDescending(p => p[2].Trim().Equals("true", StringComparison.OrdinalIgnoreCase)))
                    servers.Add(new SofcomServer
                    {
                        Name = parts[0].Trim(),
                        Address = parts[1].Trim(),
                        Password = parts.Length > 3 ? parts[3].Trim() : ""
                    });
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Unable to read the SRS favourite servers");
        }

        // never saved as a favourite, but used the last time
        if (servers.Count == 0)
        {
            var last = GlobalSettingsStore.Instance.GetClientSetting(GlobalSettingsKeys.LastServer).RawValue;
            if (!string.IsNullOrWhiteSpace(last) && !last.StartsWith("127.0.0.1"))
                servers.Add(new SofcomServer { Name = "SOFCOM", Address = last });
        }

        return servers;
    }

    /// <summary>The channels the player had in SRS, or null when they are the ones SRS comes with.</summary>
    public static SofcomProfile FindProfile()
    {
        if (SrsClientFolder.Value == null) return null;

        foreach (var name in new[] { "awacs-radios-custom.json", RadiosFile })
            try
            {
                var file = Path.Combine(SrsClientFolder.Value, name);
                if (!File.Exists(file)) continue;

                var profile = SofcomProfiles.Parse(File.ReadAllText(file), "Mes canaux SRS");
                var original = SofcomProfiles.Parse(
                    File.ReadAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, RadiosFile)), "SRS");

                if (!IsSame(profile, original)) return profile;
            }
            catch (Exception ex)
            {
                Logger.Error(ex, $"Unable to read the SRS channels in {name}");
            }

        return null;
    }

    private static bool IsSame(SofcomProfile a, SofcomProfile b)
    {
        return a.Channels.Zip(b.Channels).All(p =>
            p.First.Name == p.Second.Name && Math.Abs(p.First.Frequency - p.Second.Frequency) < 0.0005);
    }

    private static string FindSrsClientFolder()
    {
        var installed = Registry.GetValue(@"HKEY_CURRENT_USER\SOFTWARE\DCS-SR-Standalone", "SRPathStandalone", null)
            as string;

        return new[]
            {
                installed,
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                    "DCS-SimpleRadio-Standalone")
            }
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .SelectMany(p => new[] { Path.Combine(p, "Client"), Path.Combine(p, ReplacedFolder) })
            .FirstOrDefault(Directory.Exists);
    }
}
