using System;
using System.Collections.ObjectModel;
using System.IO;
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
    private static readonly Logger Logger = LogManager.GetCurrentClassLogger();

    // Outside the program folder, so a new version keeps the server list and the profiles
    public static string Folder { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SOFCOM Radio");

    private static string FilePath => Path.Combine(Folder, "reglages.json");

    public ObservableCollection<SofcomServer> Servers { get; set; } = new();
    public int SelectedServer { get; set; }
    public bool AutoConnect { get; set; }
    public bool HasConnected { get; set; }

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

        settings ??= new SofcomSettings { Servers = SofcomImport.FindServers() };
        settings.Servers ??= new ObservableCollection<SofcomServer>();
        if (settings.Servers.Count == 0) settings.Servers.Add(new SofcomServer { Name = "SOFCOM" });
        settings.SelectedServer = Math.Clamp(settings.SelectedServer, 0, settings.Servers.Count - 1);
        return settings;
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
