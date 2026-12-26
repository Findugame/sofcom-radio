using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Helpers;
using NLog;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.Sofcom;

public class SofcomServer : PropertyChangedBaseClass
{
    public string Name { get; set; } = "Serveur";
    public string Address { get; set; } = "";

    /// <summary>Encrypted by Windows for this user, never written in clear.</summary>
    public string ProtectedPassword { get; set; } = "";

    [JsonIgnore]
    public string Password
    {
        get
        {
            if (string.IsNullOrEmpty(ProtectedPassword)) return "";
            try
            {
                return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(ProtectedPassword),
                    null, DataProtectionScope.CurrentUser));
            }
            catch (Exception)
            {
                // copied from another computer: ask again
                return "";
            }
        }
        set => ProtectedPassword = string.IsNullOrEmpty(value)
            ? ""
            : Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(value), null,
                DataProtectionScope.CurrentUser));
    }
}

public class SofcomSettings
{
    // The address is public on purpose. The password is not: never write it here.
    private const string HomeName = "Gardiens du Lys";
    private const string HomeAddress = "srs.gardiensdulys.com";

    private static readonly Logger Logger = LogManager.GetCurrentClassLogger();

    // Outside the program folder, so a new version keeps the server list and the profiles
    public static string Folder { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SOFCOM Radio");

    private static string FilePath => Path.Combine(Folder, "reglages.json");

    public ObservableCollection<SofcomServer> Servers { get; set; } = new();
    public int SelectedServer { get; set; }
    public bool AutoConnect { get; set; }
    public bool HasConnected { get; set; }
    public bool ShowTree { get; set; }

    // the player's own levels, for channels 1 to 10
    public double[] Volumes { get; set; }
    public bool[] Muted { get; set; }
    public int ArmedChannels { get; set; } = 1 << 1;
    public bool KeysChooseChannel { get; set; }

    /// <summary>In the free mode: 0 console, 1 chart. Null in the files of older versions.</summary>
    public int? View { get; set; }

    // the group, to come back to it after a crash in the middle of an operation
    // the squad mode has its own listening and talking choices, the free mode finds its own back untouched
    public bool[] SquadMuted { get; set; }
    public int SquadArmed { get; set; } = 1 << 1;

    /// <summary>Every connection starts in the free mode.</summary>
    [JsonIgnore] public bool IsSquadMode { get; set; }
    [JsonIgnore] public bool[] MutedNow => IsSquadMode ? SquadMuted : Muted;

    [JsonIgnore]
    public int ArmedNow
    {
        get => IsSquadMode ? SquadArmed : ArmedChannels;
        set
        {
            if (IsSquadMode) SquadArmed = value;
            else ArmedChannels = value;
        }
    }

    public string Place { get; set; } = "";
    public string Leads { get; set; } = "";
    public DateTime PlaceTime { get; set; }

    public static SofcomSettings Load()
    {
        SofcomSettings settings = null;

        try
        {
            if (File.Exists(FilePath))
                settings = JsonSerializer.Deserialize<SofcomSettings>(File.ReadAllText(FilePath));
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Unable to read the SOFCOM settings");
        }

        if (settings == null)
        {
            settings = new SofcomSettings { Servers = SofcomImport.FindServers() };
            AddHomeServer(settings.Servers);
            settings.Save();
        }

        settings.Servers ??= new ObservableCollection<SofcomServer>();
        if (settings.Servers.All(s => string.IsNullOrWhiteSpace(s.Address)))
        {
            settings.Servers.Clear();
            AddHomeServer(settings.Servers);
        }

        if (settings.Volumes?.Length != SofcomTalk.ChannelCount)
            settings.Volumes = Enumerable.Repeat(100.0, SofcomTalk.ChannelCount).ToArray();
        if (settings.Muted?.Length != SofcomTalk.ChannelCount) settings.Muted = new bool[SofcomTalk.ChannelCount];
        if (settings.SquadMuted?.Length != SofcomTalk.ChannelCount)
            settings.SquadMuted = new bool[SofcomTalk.ChannelCount];

        settings.SelectedServer = Math.Clamp(settings.SelectedServer, 0, settings.Servers.Count - 1);
        return settings;
    }

    /// <summary>The unit's server comes first, with the password if SRS already knew it.</summary>
    private static void AddHomeServer(ObservableCollection<SofcomServer> servers)
    {
        var known = servers.FirstOrDefault(s =>
            s.Address.Split(':')[0].Equals(HomeAddress, StringComparison.OrdinalIgnoreCase));

        if (known == null) servers.Insert(0, new SofcomServer { Name = HomeName, Address = HomeAddress });
        else servers.Move(servers.IndexOf(known), 0);
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllText(FilePath,
                JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Unable to save the SOFCOM settings");
        }
    }
}
