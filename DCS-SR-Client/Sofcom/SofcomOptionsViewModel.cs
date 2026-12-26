using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Helpers;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Settings;
using InputBinding = Ciribob.DCS.SimpleRadio.Standalone.Common.Settings.InputBinding;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.Sofcom;

/// <summary>One line of the keys page.</summary>
public class SofcomKeyRow : PropertyChangedBaseClass
{
    private readonly InputBinding _binding;
    private readonly Func<string> _label;

    public SofcomKeyRow(Func<string> label, InputBinding binding, SofcomViewModel parent)
    {
        _label = label;
        _binding = binding;
        CaptureCommand = new DelegateCommand(() =>
        {
            if (SofcomKeys.IsCapturing) return;
            KeyText = "Appuie sur une touche…";
            SofcomKeys.Capture(binding, parent.ReloadKeys);
        });
        ClearCommand = new DelegateCommand(() =>
        {
            if (SofcomKeys.IsCapturing) return;
            SofcomKeys.Clear(binding);
            parent.ReloadKeys();
        });
        Reload();
    }

    public string Label { get; private set; }
    public string KeyText { get; private set; }
    public bool HasKey { get; private set; }
    public ICommand CaptureCommand { get; }
    public ICommand ClearCommand { get; }

    public void Reload()
    {
        Label = _label();
        var key = SofcomKeys.Describe(_binding);
        HasKey = key != null;
        KeyText = key ?? "Choisir une touche";
    }
}

/// <summary>The settings page. Every option is a setting SRS already had.</summary>
public class SofcomOptionsViewModel : PropertyChangedBaseClass
{
    private readonly GlobalSettingsStore _global = GlobalSettingsStore.Instance;
    private readonly SofcomViewModel _parent;

    public SofcomOptionsViewModel(SofcomViewModel parent)
    {
        _parent = parent;

        Keys = new List<SofcomKeyRow>
        {
            new(() => "Parler sur les canaux choisis", InputBinding.Ptt, parent),
            new(() => "Passer au canal suivant", InputBinding.NextRadio, parent),
            new(() => "Passer au canal précédent", InputBinding.PreviousRadio, parent),
            new(() => "Montrer ou cacher la fenêtre réduite", InputBinding.AwacsOverlayToggle, parent)
        };
        ChannelKeys = Enumerable.Range(1, SofcomTalk.ChannelCount).Select(i =>
            new SofcomKeyRow(() => ChannelLabel(i), SofcomKeys.ForChannel(i), parent)).ToList();

        SrsWindowCommand = new DelegateCommand(() => OpenSrsWindow?.Invoke());
        UninstallCommand = new DelegateCommand(() => Uninstall?.Invoke());
        CheckUpdateCommand = new DelegateCommand(async () => await parent.Update.CheckAsync());
        OpenFolderCommand = new DelegateCommand(() => Open(SofcomSettings.Folder));
        SourceCommand = new DelegateCommand(() => Open("https://github.com/Findugame/sofcom-radio"));
    }

    // done by the window
    public Action OpenSrsWindow { get; set; }
    public Action Uninstall { get; set; }

    public List<SofcomKeyRow> Keys { get; }
    public List<SofcomKeyRow> ChannelKeys { get; }
    public ICommand SrsWindowCommand { get; }
    public ICommand UninstallCommand { get; }
    public ICommand OpenFolderCommand { get; }
    public ICommand SourceCommand { get; }
    public ICommand CheckUpdateCommand { get; }

    public string VersionText => SofcomInfo.Text;
    public bool CanUninstall => File.Exists(SofcomInfo.UninstallerPath);

    // ---- sound ----

    public double SpeakerVolume
    {
        get => _parent.Srs.SpeakerBoost * 100;
        set
        {
            _parent.Srs.SpeakerBoost = value / 100;
            NotifyPropertyChanged(nameof(SpeakerVolumeText));
        }
    }

    public string SpeakerVolumeText => _parent.Srs.SpeakerBoostText.Replace("-0 dB", "0 dB");

    public bool CleanMyMic
    {
        get => _global.GetClientSettingBool(GlobalSettingsKeys.Denoise);
        set => _global.SetClientSetting(GlobalSettingsKeys.Denoise, value);
    }

    public bool CleanOthers
    {
        get => _global.GetClientSettingBool(GlobalSettingsKeys.IncomingAudioDenoise);
        set => _global.SetClientSetting(GlobalSettingsKeys.IncomingAudioDenoise, value);
    }

    public bool LevelOthers
    {
        get => _global.GetClientSettingBool(GlobalSettingsKeys.IncomingAudioAGC);
        set => _global.SetClientSetting(GlobalSettingsKeys.IncomingAudioAGC, value);
    }

    // ---- keys ----

    public bool KeysChoose
    {
        get => SofcomTalk.KeysChoose;
        set => SetKeysChoose(value);
    }

    public bool KeysTalk
    {
        get => !SofcomTalk.KeysChoose;
        set => SetKeysChoose(!value);
    }

    public string ChannelKeysHelp => SofcomTalk.KeysChoose
        ? "La touche te met sur ce canal, et sur lui seul. Tu parles ensuite avec ta touche pour parler."
        : "Tu parles sur ce canal tant que tu tiens la touche.";

    private void SetKeysChoose(bool choose)
    {
        if (SofcomTalk.KeysChoose == choose) return;
        SofcomTalk.KeysChoose = choose;
        _parent.Settings.KeysChooseChannel = choose;
        _parent.Settings.Save();
        NotifyPropertyChanged(nameof(KeysChoose));
        NotifyPropertyChanged(nameof(KeysTalk));
        NotifyPropertyChanged(nameof(ChannelKeysHelp));
        _parent.ReloadKeys();
    }

    public double ReleaseDelay
    {
        get => _global.ProfileSettingsStore.GetClientSettingFloat(ProfileSettingsKeys.PTTReleaseDelay);
        set
        {
            _global.ProfileSettingsStore.SetClientSettingFloat(ProfileSettingsKeys.PTTReleaseDelay,
                (float)Math.Round(value / 50) * 50);
            NotifyPropertyChanged(nameof(ReleaseDelay));
            NotifyPropertyChanged(nameof(ReleaseDelayText));
        }
    }

    public string ReleaseDelayText => ReleaseDelay == 0 ? "Coupe tout de suite" : $"{ReleaseDelay:0} ms de plus";

    // ---- radio sounds ----

    public bool BeepMyStart
    {
        get => GetSound(ProfileSettingsKeys.RadioTxEffects_Start);
        set => SetSound(ProfileSettingsKeys.RadioTxEffects_Start, value);
    }

    public bool BeepMyEnd
    {
        get => GetSound(ProfileSettingsKeys.RadioTxEffects_End);
        set => SetSound(ProfileSettingsKeys.RadioTxEffects_End, value);
    }

    public bool BeepOthersStart
    {
        get => GetSound(ProfileSettingsKeys.RadioRxEffects_Start);
        set => SetSound(ProfileSettingsKeys.RadioRxEffects_Start, value);
    }

    public bool BeepOthersEnd
    {
        get => GetSound(ProfileSettingsKeys.RadioRxEffects_End);
        set => SetSound(ProfileSettingsKeys.RadioRxEffects_End, value);
    }

    public bool BackgroundNoise
    {
        get => GetSound(ProfileSettingsKeys.RadioBackgroundNoiseEffect);
        set => SetSound(ProfileSettingsKeys.RadioBackgroundNoiseEffect, value);
    }

    public bool NatoTone
    {
        get => GetSound(ProfileSettingsKeys.NATOTone);
        set => SetSound(ProfileSettingsKeys.NATOTone, value);
    }

    public bool ConnectionSound
    {
        get => _global.GetClientSettingBool(GlobalSettingsKeys.PlayConnectionSounds);
        set => _global.SetClientSetting(GlobalSettingsKeys.PlayConnectionSounds, value);
    }

    public double RadioEffect
    {
        get => Math.Round(_global.ProfileSettingsStore.GetClientSettingFloat(ProfileSettingsKeys.RadioEffectsRatio) *
                          100);
        set
        {
            _global.ProfileSettingsStore.SetClientSettingFloat(ProfileSettingsKeys.RadioEffectsRatio,
                (float)(Math.Round(value) / 100));
            NotifyPropertyChanged(nameof(RadioEffect));
            NotifyPropertyChanged(nameof(RadioEffectText));
        }
    }

    public string RadioEffectText => RadioEffect == 0 ? "Voix claire" : $"{RadioEffect:0} %";

    // ---- program ----

    public bool AutoConnect
    {
        get => _parent.Settings.AutoConnect;
        set
        {
            _parent.Settings.AutoConnect = value;
            _parent.Settings.Save();
        }
    }

    public bool RunAsAdmin
    {
        get => _global.GetClientSettingBool(GlobalSettingsKeys.RequireAdmin);
        set => _global.SetClientSetting(GlobalSettingsKeys.RequireAdmin, value);
    }

    public void ReloadKeys()
    {
        foreach (var key in Keys.Concat(ChannelKeys)) key.Reload();
    }

    private string ChannelLabel(int number)
    {
        var name = SofcomProfiles.Instance.Current.Channels[number - 1].Name;
        return string.IsNullOrEmpty(name) ? $"Canal {number}" : $"Canal {number}, {name}";
    }

    private bool GetSound(ProfileSettingsKeys key)
    {
        return _global.ProfileSettingsStore.GetClientSettingBool(key);
    }

    private void SetSound(ProfileSettingsKeys key, bool value, [CallerMemberName] string property = "")
    {
        _global.ProfileSettingsStore.SetClientSettingBool(key, value);
        NotifyPropertyChanged(property);
    }

    private static void Open(string target)
    {
        Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
    }
}
