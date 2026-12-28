using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Input;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Audio.Utility;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Helpers;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Settings;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.Sofcom;

/// <summary>What is kept about a voice from one evening to the next.</summary>
public class SofcomVoice
{
    public float Trim { get; set; }
    public float? Level { get; set; }
    public DateTime LastHeard { get; set; }
}

/// <summary>A player in the "Voix" menu.</summary>
public class SofcomVoiceRow : PropertyChangedBaseClass
{
    private readonly Action _changed;
    private readonly Voice _voice;

    public SofcomVoiceRow(string name, Action changed)
    {
        Name = name;
        _voice = VoiceLevels.Get(name);
        _changed = changed;
    }

    public string Name { get; }
    public string SliderName => $"Volume de {Name}";
    public bool IsTalking { get; set; }

    public double Trim
    {
        get => _voice.TrimDb;
        set
        {
            _voice.TrimDb = (float)Math.Clamp(Math.Round(value), -10, 10);
            NotifyPropertyChanged(nameof(Trim));
            NotifyPropertyChanged(nameof(TrimText));
            _changed();
        }
    }

    public string TrimText => _voice.TrimDb == 0 ? "0" : $"{(_voice.TrimDb > 0 ? "+" : "")}{_voice.TrimDb:0} dB";
}

/// <summary>The equaliser: every voice at the same level, plus a volume for each player.</summary>
public class SofcomVoices : PropertyChangedBaseClass
{
    private const int MaxKept = 300;
    private readonly GlobalSettingsStore _global = GlobalSettingsStore.Instance;
    private readonly SofcomViewModel _parent;

    public SofcomVoices(SofcomViewModel parent)
    {
        _parent = parent;
        ToggleCommand = new DelegateCommand(() => IsOn = !IsOn);
        ResetCommand = new DelegateCommand(Reset);

        foreach (var (name, kept) in parent.Settings.Voices)
        {
            var voice = VoiceLevels.Get(name);
            voice.TrimDb = Math.Clamp(kept.Trim, -10, 10);
            voice.LevelDb = kept.Level;
            voice.LastHeard = kept.LastHeard;
        }

        VoiceLevels.IsEnabled = true;

        // on for everyone the first time, even if the settings copied from SRS had the old gain off
        if (parent.Settings.HasEqualiser) return;
        IsOn = true;
        parent.Settings.HasEqualiser = true;
        parent.Settings.Save();
    }

    public List<SofcomVoiceRow> People { get; private set; } = new();
    public bool IsAlone => People.Count == 0;
    public ICommand ToggleCommand { get; }
    public ICommand ResetCommand { get; }

    public bool IsOn
    {
        get => _global.GetClientSettingBool(GlobalSettingsKeys.IncomingAudioAGC);
        set
        {
            _global.SetClientSetting(GlobalSettingsKeys.IncomingAudioAGC, value);
            NotifyPropertyChanged(nameof(IsOn));
            NotifyPropertyChanged(nameof(OnText));
        }
    }

    public string OnText => IsOn ? "ON" : "OFF";

    public void Refresh()
    {
        var names = _parent.Squad.GetOthers().Select(o => o.Name).Distinct().ToList();

        // the same rows as long as nobody comes or goes, a slider may be in use
        if (!names.SequenceEqual(People.Select(p => p.Name)))
        {
            People = names.Select(n => new SofcomVoiceRow(n, OnTrimChanged)).ToList();
            NotifyPropertyChanged(nameof(IsAlone));
        }

        var channels = _parent.IsSquadMode ? _parent.Live.Channels : _parent.Channels;
        var talking = channels.Where(c => c.IsReceiving).Select(c => c.Status).ToHashSet();
        foreach (var person in People) person.IsTalking = talking.Contains(person.Name);

        ShareHeadroom();
    }

    public void Remember()
    {
        _parent.Settings.Voices = VoiceLevels.Voices
            .Where(v => v.Value.TrimDb != 0 || v.Value.LevelDb != null)
            .OrderByDescending(v => v.Value.LastHeard).Take(MaxKept)
            .ToDictionary(v => v.Key, v => new SofcomVoice
            {
                Trim = v.Value.TrimDb, Level = v.Value.LevelDb, LastHeard = v.Value.LastHeard
            });
    }

    private void OnTrimChanged()
    {
        ShareHeadroom();
        _parent.SaveSoon();
    }

    private void ShareHeadroom()
    {
        var loudest = People.Select(p => p.Trim).DefaultIfEmpty(0).Max();
        VoiceLevels.HeadroomDb = (float)(Math.Max(0, loudest) * _parent.Options.RadioEffect / 100);
    }

    private void Reset()
    {
        foreach (var person in People) person.Trim = 0;
    }
}
