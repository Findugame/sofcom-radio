using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Helpers;
using NLog;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.Sofcom;

/// <summary>
///     Looks for a new version on the public download page, and gets it in the background.
///     It is installed when the player asks for it, or when they close the radio: never in the middle of an operation.
/// </summary>
public class SofcomUpdate : PropertyChangedBaseClass
{
    // Written by .github/workflows/sofcom-release.yml
    private const string PageUrl = "https://github.com/Findugame/sofcom-radio/releases/latest/download/";
    private const string InfoFile = "version.json";
    private const string InstallerFile = "SOFCOM-Radio-Installation.exe";

    private static readonly Logger Logger = LogManager.GetCurrentClassLogger();
    private static readonly TimeSpan CheckEvery = TimeSpan.FromMinutes(30);

    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromMinutes(30) };
    private readonly Timer _timer;
    private int _isBusy;
    private string _installer;

    public SofcomUpdate()
    {
        _http.DefaultRequestHeaders.UserAgent.ParseAdd($"SOFCOM-Radio/{SofcomInfo.Version}");
        _timer = new Timer(_ => _ = CheckAsync(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    private static string Folder => Path.Combine(SofcomSettings.Folder, "mise-a-jour");

    /// <summary>Only a copy put there by the installer can be replaced by it.</summary>
    public static bool IsAvailable => File.Exists(SofcomInfo.UninstallerPath);

    public bool IsReady { get; private set; }
    public string NewVersion { get; private set; } = "";
    public string ReadyText => $"La version {NewVersion} est prête. Elle s'installera quand tu fermeras la radio.";
    public string StatusText { get; private set; } = "";

    public void Start()
    {
        if (IsAvailable) _timer.Change(TimeSpan.Zero, CheckEvery);
        else StatusText = "Les mises à jour marchent seulement avec la version installée.";
    }

    public async Task CheckAsync()
    {
        if (!IsAvailable || IsReady || Interlocked.Exchange(ref _isBusy, 1) == 1) return;

        try
        {
            StatusText = "Je cherche une nouvelle version…";
            var info = JsonSerializer.Deserialize<Info>(await _http.GetStringAsync(PageUrl + InfoFile));

            if (!Version.TryParse(info?.Version, out var version) || version <= Version.Parse(SofcomInfo.Version))
            {
                StatusText = "Tu as la dernière version.";
                CleanUp();
                return;
            }

            StatusText = $"Je télécharge la version {version}…";
            _installer = await DownloadAsync(version, info.Sha256);
            NewVersion = version.ToString();
            StatusText = $"La version {version} est prête.";
            IsReady = true;
        }
        catch (Exception ex)
        {
            // no internet, page not published yet, wrong file: try again later
            Logger.Warn(ex, "Unable to get the new version");
            StatusText = "Impossible de vérifier pour l'instant.";
        }
        finally
        {
            Interlocked.Exchange(ref _isBusy, 0);
        }
    }

    private async Task<string> DownloadAsync(Version version, string sha256)
    {
        Directory.CreateDirectory(Folder);
        var file = Path.Combine(Folder, $"SOFCOM-Radio-{version}.exe");

        // already there from the last time
        if (File.Exists(file) && await HasHashAsync(file, sha256)) return file;

        CleanUp();
        var partial = file + ".part";
        await using (var target = File.Create(partial))
        await using (var source = await _http.GetStreamAsync(PageUrl + InstallerFile))
        {
            await source.CopyToAsync(target);
        }

        if (!await HasHashAsync(partial, sha256))
        {
            File.Delete(partial);
            throw new InvalidDataException("The downloaded installer is not the published one");
        }

        File.Move(partial, file, true);
        return file;
    }

    private static async Task<bool> HasHashAsync(string file, string sha256)
    {
        await using var stream = File.OpenRead(file);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream))
            .Equals(sha256?.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    /// <param name="reopen">open the radio again when it is done</param>
    public void Install(bool reopen)
    {
        if (!IsReady) return;
        IsReady = false;

        try
        {
            Process.Start(new ProcessStartInfo(_installer,
                $"/{(reopen ? "SILENT" : "VERYSILENT")} /SUPPRESSMSGBOXES /NORESTART /MAJ={(reopen ? "ouvrir" : "fermer")}")
            {
                UseShellExecute = false
            });
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Unable to start the installer");
        }
    }

    private static void CleanUp()
    {
        if (!Directory.Exists(Folder)) return;

        foreach (var file in Directory.GetFiles(Folder))
            try
            {
                File.Delete(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Logger.Warn(ex, "Unable to remove an old installer");
            }
    }

    private class Info
    {
        [JsonPropertyName("version")] public string Version { get; set; }
        [JsonPropertyName("sha256")] public string Sha256 { get; set; }
    }
}
