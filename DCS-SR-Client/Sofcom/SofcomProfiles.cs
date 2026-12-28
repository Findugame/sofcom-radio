using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Network.DCS.Models.DCSState;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Singletons;
using Ciribob.DCS.SimpleRadio.Standalone.Common;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Helpers;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Models.Player;
using NLog;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.Sofcom;

public class SofcomChannel
{
    [JsonPropertyName("nom")] public string Name { get; set; } = "";

    /// <summary>MHz. 0 means the channel is not used.</summary>
    [JsonPropertyName("frequence")]
    public double Frequency { get; set; }

    /// <summary>"AM" or "FM". Two players only hear each other with the same one.</summary>
    [JsonPropertyName("modulation")]
    public string Modulation { get; set; } = "AM";

    /// <summary>In the chart: under this channel (1 to 10), 0 at the top, -1 aside. See SofcomTree.</summary>
    [JsonPropertyName("sous")]
    public int? Parent { get; set; }

    [JsonPropertyName("rang")] public int Rank { get; set; }

    /// <summary>In the squad table: there is a frequency, but this radio does not have the password. See SofcomTable.</summary>
    [JsonIgnore] public bool IsHidden { get; set; }

    [JsonIgnore] public bool IsFm => string.Equals(Modulation, "FM", StringComparison.OrdinalIgnoreCase);
}

public class SofcomProfile
{
    [JsonPropertyName("nom")] public string Name { get; set; } = "";
    [JsonPropertyName("verrouille")] public bool Locked { get; set; }

    /// <summary>The boxes of the chart cannot be moved, the frequencies still can be changed.</summary>
    [JsonPropertyName("places_verrouillees")]
    public bool PlacesLocked { get; set; }

    [JsonPropertyName("canaux")] public List<SofcomChannel> Channels { get; set; } = new();

    /// <summary>The squad table, see SofcomTable. It is not in the list of profiles.</summary>
    [JsonIgnore] public bool IsTable { get; init; }

    public SofcomProfile Copy(string name)
    {
        return new SofcomProfile
        {
            Name = name,
            IsTable = IsTable,
            PlacesLocked = PlacesLocked,
            Channels = Channels.Select(c => new SofcomChannel
                {
                    Name = c.Name, Frequency = c.Frequency, Modulation = c.Modulation, Parent = c.Parent,
                    Rank = c.Rank, IsHidden = c.IsHidden
                }).ToList()
        };
    }
}

/// <summary>
///     The list of channel profiles, and the bridge to the radios SRS uses.
/// </summary>
public class SofcomProfiles
{
    public const double MinFrequency = 1;
    public const double MaxFrequency = 400;

    private static readonly Logger Logger = LogManager.GetCurrentClassLogger();

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    // The array the SRS sync loop reads every 200 ms while connected
    private readonly DCSRadio[] _radios = new DCSRadio[Constants.MAX_RADIOS];

    private volatile IReadOnlyList<SofcomChannel> _live;

    private SofcomProfiles()
    {
        Load();
    }

    public static SofcomProfiles Instance { get; } = new();

    public ObservableCollection<SofcomProfile> Profiles { get; } = new();
    public SofcomProfile Current { get; private set; }

    public event Action Changed;

    private static string FilePath => Path.Combine(SofcomSettings.Folder, "profils.json");

    private void Load()
    {
        string currentName = null;

        try
        {
            if (File.Exists(FilePath))
            {
                var saved = JsonSerializer.Deserialize<SavedProfiles>(File.ReadAllText(FilePath), JsonOptions);
                foreach (var profile in saved?.Profiles ?? new List<SofcomProfile>())
                {
                    Normalise(profile);
                    Profiles.Add(profile);
                }

                currentName = saved?.Current;
            }
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Unable to read the SOFCOM profiles, starting from the example");
            Profiles.Clear();
        }

        var isFirstTime = Profiles.Count == 0;
        if (isFirstTime)
        {
            // the channels of SRS stay one click away, they are not the ones a new player starts with
            var fromSrs = SofcomImport.FindProfile();
            Profiles.Add(CreateStart(fromSrs));
            if (fromSrs != null) Profiles.Add(fromSrs);
        }

        Current = Profiles.FirstOrDefault(p => p.Name == currentName) ?? Profiles[0];
        SofcomTree.Guess(Current);
        if (isFirstTime) Save();
        BuildRadios();
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(SofcomSettings.Folder);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(new SavedProfiles
            {
                Current = Current.Name,
                // the profile sent by the server comes back at every connection
                Profiles = Profiles.Where(p => p.Name != ServerProfileName).ToList()
            }, JsonOptions));
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Unable to save the SOFCOM profiles");
        }
    }

    /// <summary>The profile of a new player.</summary>
    public const string StartProfileName = "Base";

    /// <summary>The channels everyone may have. The other ones of the squad table can be behind a password.</summary>
    public static readonly string[] PublicChannels = { "SUNRAY", "GENERAL" };

    public const string ServerProfileName = "Profil du serveur";

    /// <summary>
    ///     Radios to use for a new connection. If the server sends a common set of radios, it wins.
    /// </summary>
    public DCSRadio[] GetRadiosForConnection(DCSRadio[] serverRadios)
    {
        if (serverRadios != null)
        {
            var profile = new SofcomProfile { Name = ServerProfileName, Locked = true };

            foreach (var radio in serverRadios.Skip(1).Take(SofcomTalk.ChannelCount))
                profile.Channels.Add(FromSrsRadio(radio.name, radio.freq, radio.modulation));

            Normalise(profile);
            AddOrReplace(profile);
            Current = profile;
        }

        BuildRadios();
        Changed?.Invoke();
        return _radios;
    }

    public void Apply(SofcomProfile profile)
    {
        Current = profile;
        BuildRadios();
        for (var i = 1; i <= SofcomTalk.ChannelCount; i++) PushToSrs(i);
        Save();
        Changed?.Invoke();
    }

    /// <summary>
    ///     The code is public, so the start profile has no frequency in it: they come with the squad table.
    ///     A frequency the player typed himself is kept.
    /// </summary>
    public void FollowTable(SofcomProfile before, SofcomProfile table)
    {
        var start = Profiles.FirstOrDefault(p => p.Name == StartProfileName && !p.Locked);
        if (start == null) return;

        var hasChanged = false;
        foreach (var name in PublicChannels)
        {
            var mine = Find(start, name);
            var theirs = Find(table, name);
            if (mine == null || theirs == null || theirs.Frequency == 0) continue;
            if (mine.Frequency != 0 && mine.Frequency != Find(before, name)?.Frequency) continue;
            if (mine.Frequency == theirs.Frequency && mine.IsFm == theirs.IsFm) continue;

            mine.Frequency = theirs.Frequency;
            mine.Modulation = theirs.Modulation;
            hasChanged = true;
        }

        if (!hasChanged) return;
        if (Current == start) Apply(start);
        else Save();
    }

    private static SofcomChannel Find(SofcomProfile profile, string name)
    {
        return profile?.Channels.FirstOrDefault(c => c.Name.Trim().Equals(name, StringComparison.OrdinalIgnoreCase));
    }

    public void SetFrequency(int channel, double frequency)
    {
        if (Current.Locked) return;
        Current.Channels[channel - 1].Frequency = frequency;
        _radios[channel] = CreateRadio(Current.Channels[channel - 1]);
        PushToSrs(channel);
        Save();
    }

    public void SetName(int channel, string name)
    {
        if (Current.Locked) return;
        Current.Channels[channel - 1].Name = name;
        _radios[channel].name = name;
        Save();
    }

    public void SetLocked(bool locked)
    {
        Current.Locked = locked;
        Save();
        Changed?.Invoke();
    }

    public void Rename(string name)
    {
        name = name?.Trim();
        if (Current.Locked || string.IsNullOrEmpty(name) || Current.Name == name) return;
        if (Profiles.Any(p => p.Name == name)) return;

        Current.Name = name;
        Save();
        Changed?.Invoke();
    }

    public void Duplicate()
    {
        var number = 2;
        while (Profiles.Any(p => p.Name == $"{Current.Name} {number}")) number++;

        var copy = Current.Copy($"{Current.Name} {number}");
        Profiles.Add(copy);
        Apply(copy);
    }

    public void DeleteCurrent()
    {
        if (Profiles.Count < 2 || Current.Locked) return;
        var old = Current;
        Profiles.Remove(old);
        Apply(Profiles[0]);
    }

    public void Export(string file)
    {
        File.WriteAllText(file, JsonSerializer.Serialize(Current, JsonOptions));
    }

    /// <summary>Reads a SOFCOM profile, or a radio file made for the original SRS.</summary>
    /// <exception cref="FormatException">with a message the player can read</exception>
    public void Import(string file)
    {
        var profile = Parse(File.ReadAllText(file), Path.GetFileNameWithoutExtension(file));
        AddOrReplace(profile);
        Apply(profile);
    }

    public static SofcomProfile Parse(string json, string defaultName)
    {
        SofcomProfile profile;

        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions
            {
                AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip
            });

            if (document.RootElement.ValueKind == JsonValueKind.Array)
            {
                profile = new SofcomProfile();
                var radios = document.RootElement.EnumerateArray().ToList();

                // SRS files have 11 radios, the first one is the intercom
                foreach (var radio in radios.Skip(radios.Count > SofcomTalk.ChannelCount ? 1 : 0)
                             .Take(SofcomTalk.ChannelCount))
                {
                    var channel = FromSrsRadio(
                        radio.TryGetProperty("name", out var name) ? name.GetString() : "",
                        radio.GetProperty("freq").GetDouble(),
                        radio.TryGetProperty("modulation", out var modulation)
                            ? (Modulation)modulation.GetInt32()
                            : Modulation.AM);

                    // SRS ignores these two, so one file can serve both programs
                    if (radio.TryGetProperty("sous", out var parent)) channel.Parent = parent.GetInt32();
                    if (radio.TryGetProperty("rang", out var rank)) channel.Rank = rank.GetInt32();
                    profile.Channels.Add(channel);
                }
            }
            else
            {
                profile = document.RootElement.Deserialize<SofcomProfile>(JsonOptions);
            }
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException
                                       or FormatException)
        {
            throw new FormatException("Ce fichier n'est pas un profil de radio.", ex);
        }

        if (profile?.Channels == null || profile.Channels.Count == 0)
            throw new FormatException("Ce fichier ne contient aucun canal.");

        if (profile.Channels.Count > SofcomTalk.ChannelCount)
            throw new FormatException("Ce fichier a plus de 10 canaux.");

        var wrong = profile.Channels.FirstOrDefault(c => c != null && c.Frequency != 0 && !IsValid(c.Frequency));
        if (wrong != null)
            throw new FormatException(
                $"Le canal « {wrong.Name} » a une fréquence hors limites (de {MinFrequency} à {MaxFrequency} MHz).");

        if (string.IsNullOrWhiteSpace(profile.Name)) profile.Name = defaultName;
        Normalise(profile);
        return profile;
    }

    public static bool IsValid(double frequency)
    {
        return frequency >= MinFrequency && frequency <= MaxFrequency;
    }

    private void AddOrReplace(SofcomProfile profile)
    {
        var index = Profiles.ToList().FindIndex(p => p.Name == profile.Name);
        if (index >= 0) Profiles[index] = profile;
        else Profiles.Add(profile);
    }

    private static void Normalise(SofcomProfile profile)
    {
        profile.Name = (profile.Name ?? "").Trim();
        if (profile.Name.Length == 0) profile.Name = "Sans nom";
        if (profile.Name.Length > 40) profile.Name = profile.Name[..40];

        profile.Channels ??= new List<SofcomChannel>();
        for (var i = 0; i < profile.Channels.Count; i++) profile.Channels[i] ??= new SofcomChannel();
        while (profile.Channels.Count < SofcomTalk.ChannelCount) profile.Channels.Add(new SofcomChannel());
        if (profile.Channels.Count > SofcomTalk.ChannelCount)
            profile.Channels.RemoveRange(SofcomTalk.ChannelCount, profile.Channels.Count - SofcomTalk.ChannelCount);

        foreach (var channel in profile.Channels)
        {
            channel.Name = (channel.Name ?? "").Trim();
            if (channel.Name.Length > 20) channel.Name = channel.Name[..20];
            channel.Modulation = channel.IsFm ? "FM" : "AM";
            channel.Frequency = IsValid(channel.Frequency) ? Math.Round(channel.Frequency, 3) : 0;
        }

        SofcomTree.Guess(profile);
    }

    private static SofcomChannel FromSrsRadio(string name, double frequencyHz, Modulation modulation)
    {
        // only plain radios have a frequency a player can type
        var usable = modulation is Modulation.AM or Modulation.FM && IsValid(frequencyHz / RadioCalculator.MHz);
        return new SofcomChannel
        {
            Name = usable ? name : "",
            Frequency = usable ? frequencyHz / RadioCalculator.MHz : 0,
            Modulation = modulation == Modulation.FM ? "FM" : "AM"
        };
    }

    private void BuildRadios()
    {
        // radio 0 is the aircraft intercom, not used here
        _radios[0] = CreateRadio(new SofcomChannel());
        for (var i = 1; i <= SofcomTalk.ChannelCount; i++) _radios[i] = CreateRadio((_live ?? Current.Channels)[i - 1]);
    }

    /// <summary>In the squad mode the ten radios follow the squad table. Null gives them back to the profile.</summary>
    public void SetLive(IReadOnlyList<SofcomChannel> channels)
    {
        _live = channels;
        BuildRadios();
        for (var i = 1; i <= SofcomTalk.ChannelCount; i++) PushToSrs(i);
    }

    public bool IsRadioOn(int radio)
    {
        return (_live ?? Current.Channels)[radio - 1].Frequency != 0;
    }

    private static DCSRadio CreateRadio(SofcomChannel channel)
    {
        if (!IsValid(channel.Frequency))
            return new DCSRadio
            {
                name = channel.Name,
                freq = 1,
                freqMin = 1,
                freqMax = 1,
                secFreq = 0,
                modulation = Modulation.DISABLED
            };

        return new DCSRadio
        {
            name = channel.Name,
            freq = Math.Round(channel.Frequency * RadioCalculator.MHz),
            freqMin = MinFrequency * RadioCalculator.MHz,
            freqMax = MaxFrequency * RadioCalculator.MHz,
            secFreq = 0,
            modulation = channel.IsFm ? Modulation.FM : Modulation.AM,
            freqMode = DCSRadio.FreqMode.OVERLAY,
            volMode = DCSRadio.VolumeMode.OVERLAY,
            encMode = DCSRadio.EncryptionMode.NO_ENCRYPTION,
            rtMode = DCSRadio.RetransmitMode.DISABLED,
            volume = 1.0f
        };
    }

    /// <summary>
    ///     SRS only takes the frequency from the array when connecting, so a change is copied to the live radio too.
    /// </summary>
    private void PushToSrs(int channel)
    {
        var state = ClientStateSingleton.Instance;
        if (!state.ExternalAWACSModeConnected) return;

        var source = _radios[channel];
        var live = state.DcsPlayerRadioInfo.radios[channel];
        var wasOff = live.modulation == Modulation.DISABLED;

        live.name = source.name;
        live.freqMin = source.freqMin;
        live.freqMax = source.freqMax;
        live.freq = source.freq;
        live.secFreq = source.secFreq;
        live.channel = -1;
        live.freqMode = source.freqMode;
        live.volMode = source.volMode;
        live.modulation = source.modulation;
        if (wasOff) live.volume = source.volume;

        // sends the change to the server right away
        state.LastSent = 0;
    }

    /// <summary>SUNRAY and GENERAL, and eight free channels.</summary>
    private static SofcomProfile CreateStart(SofcomProfile fromSrs)
    {
        var start = new SofcomProfile
        {
            Name = StartProfileName,
            Channels = PublicChannels.Select(name => new SofcomChannel
            {
                Name = name,
                Frequency = Find(fromSrs, name)?.Frequency ?? 0,
                Modulation = Find(fromSrs, name)?.Modulation ?? "AM"
            }).ToList()
        };
        Normalise(start);
        return start;
    }

    private class SavedProfiles
    {
        [JsonPropertyName("actuel")] public string Current { get; set; }
        [JsonPropertyName("profils")] public List<SofcomProfile> Profiles { get; set; }
    }
}
