using System;
using System.Globalization;
using System.Windows.Input;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Singletons;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Helpers;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Settings;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.Sofcom;

/// <summary>One of the ten channels, shown in the console and in the small window.</summary>
public class SofcomChannelViewModel : PropertyChangedBaseClass
{
    private readonly SofcomViewModel _parent;
    private double _volume;

    public SofcomChannelViewModel(int number, SofcomViewModel parent)
    {
        Number = number;
        _parent = parent;
        _volume = Math.Clamp(parent.Settings.Volumes[number - 1], 0, 100);
        IsMuted = parent.Settings.MutedNow[number - 1];

        ToggleTalkCommand = new DelegateCommand(ToggleTalk);
        ToggleMuteCommand = new DelegateCommand(ToggleMute);
        KeyCommand = new DelegateCommand(CaptureKey);
        ReloadKey();
    }

    public int Number { get; }

    public ICommand ToggleTalkCommand { get; }
    public ICommand ToggleMuteCommand { get; }
    public ICommand KeyCommand { get; }

    public bool IsUsed { get; private set; }
    public bool IsSelected { get; private set; }
    public bool IsArmed { get; private set; }
    public bool IsMuted { get; private set; }
    public bool IsTransmitting { get; private set; }
    public bool IsReceiving { get; private set; }
    public string Status { get; private set; } = "";
    public string Talker => IsReceiving ? Status : "";
    public string KeyText { get; private set; }
    public string KeyLabel { get; private set; }
    public string KeyHelp { get; private set; }

    public string TalkText => IsTransmitting ? "HOT MIC" : IsArmed ? "ARMED" : "SAFE";
    public string MuteText => IsMuted ? "SILENT" : "LISTEN";

    // Segoe MDL2 Assets, a font that comes with Windows: tower, microphone, crossed microphone, crossed speaker, headphones
    public string TalkIcon => IsTransmitting ? "\uEC05" : IsArmed ? "\uE720" : "\uEC54";
    public string MuteIcon => IsMuted ? "\uE74F" : "\uE7F6";

    public string TalkHelp => IsTransmitting ? "Ta voix part sur ce canal."
        : IsArmed ? "Ta touche parle sur ce canal. Clique pour ne plus y parler."
        : "Clique pour parler sur ce canal avec ta touche.";

    public string MuteHelp => IsMuted ? "Canal coupé. Clique pour l'écouter." : "Tu écoutes ce canal. Clique pour le couper.";

    private SofcomChannel Channel => SofcomProfiles.Instance.Current.Channels[Number - 1];

    public string Name
    {
        get => Channel.Name;
        set
        {
            var name = (value ?? "").Trim();
            SofcomProfiles.Instance.SetName(Number, name.Length > 20 ? name[..20] : name);
            NotifyPropertyChanged(nameof(Name));
            NotifyPropertyChanged(nameof(ShortName));
        }
    }

    public string ShortName => string.IsNullOrEmpty(Name) ? $"Canal {Number}" : Name;

    public string Frequency
    {
        get => Channel.Frequency == 0 ? "" : Channel.Frequency.ToString("0.000", CultureInfo.InvariantCulture);
        set
        {
            var text = (value ?? "").Trim().Replace(',', '.');

            if (text.Length == 0)
                SofcomProfiles.Instance.SetFrequency(Number, 0);
            else if (double.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture,
                         out var frequency) && SofcomProfiles.IsValid(frequency))
                SofcomProfiles.Instance.SetFrequency(Number, Math.Round(frequency, 3));
            else
                _parent.ShowNotice(
                    $"Fréquence refusée : tape un nombre de {SofcomProfiles.MinFrequency} à {SofcomProfiles.MaxFrequency}.");

            NotifyPropertyChanged(nameof(Frequency));
            var wasUsed = IsUsed;
            Refresh();
            if (wasUsed != IsUsed) _parent.Tree.OnProfileChanged();
        }
    }

    // ---- which ear: -1 left, 0 both, 1 right. SRS keeps it with the player's other settings ----

    private ProfileSettingsKeys PanKey => ProfileSettingsKeys.Radio1Channel + (Number - 1);
    private double Pan => GlobalSettingsStore.Instance.ProfileSettingsStore.GetClientSettingFloat(PanKey);

    public bool IsLeft
    {
        get => Pan < -0.3;
        set => SetPan(value, -1);
    }

    public bool IsCenter
    {
        get => !IsLeft && !IsRight;
        set => SetPan(value, 0);
    }

    public bool IsRight
    {
        get => Pan > 0.3;
        set => SetPan(value, 1);
    }

    private void SetPan(bool isChosen, float pan)
    {
        // the two other buttons also report that they are no longer chosen
        if (!isChosen) return;
        GlobalSettingsStore.Instance.ProfileSettingsStore.SetClientSettingFloat(PanKey, pan);
        NotifyPropertyChanged(nameof(IsLeft));
        NotifyPropertyChanged(nameof(IsCenter));
        NotifyPropertyChanged(nameof(IsRight));
    }

    public double Volume
    {
        get => _volume;
        set
        {
            _volume = value;
            if (value > 0) IsMuted = false;
            NotifyPropertyChanged(nameof(Volume));
            PushVolume();
            RememberLevel();
        }
    }

    public void ReloadProfile()
    {
        NotifyPropertyChanged(nameof(Name));
        NotifyPropertyChanged(nameof(ShortName));
        NotifyPropertyChanged(nameof(Frequency));
        Refresh();
    }

    public void ReloadKey()
    {
        var key = SofcomKeys.Describe(SofcomKeys.ForChannel(Number));
        KeyText = key ?? "Touche";
        KeyLabel = key == null ? "Choisir une touche" : $"Touche : {key}";
        KeyHelp = SofcomTalk.KeysChoose
            ? "Touche pour passer sur ce canal. Tu parles ensuite avec ta touche pour parler."
            : "Touche pour parler sur ce canal seulement.";
    }

    private void RememberLevel()
    {
        _parent.Settings.Volumes[Number - 1] = _volume;
        _parent.Settings.MutedNow[Number - 1] = IsMuted;
        _parent.SaveSoon();
    }

    /// <summary>After going from the free mode to the squad mode, or to another group.</summary>
    public void ReloadMuted()
    {
        IsMuted = _parent.Settings.MutedNow[Number - 1];
        Refresh();
    }

    private void PushVolume()
    {
        // called often: SRS goes back to full volume at every connection
        var wanted = IsMuted ? 0 : (float)(_volume / 100);
        var radio = RadioHelper.GetRadio(Number);
        if (radio != null && Math.Abs(radio.volume - wanted) > 0.001) RadioHelper.SetRadioVolume(wanted, Number);
    }

    public void Refresh()
    {
        var state = ClientStateSingleton.Instance;

        IsUsed = Channel.Frequency != 0;
        if (!IsUsed && SofcomTalk.IsArmed(Number)) SofcomTalk.SetArmed(Number, false);

        PushVolume();
        IsSelected = _parent.Tree?.Selected == this;
        IsArmed = SofcomTalk.IsArmed(Number);
        IsTransmitting = IsUsed && state.RadioSendingState.IsSending && (SofcomTalk.Pressed & (1 << Number)) != 0;

        var receiving = state.RadioReceivingState[Number];
        IsReceiving = IsUsed && receiving is { IsReceiving: true };

        if (IsReceiving)
            Status = string.IsNullOrWhiteSpace(receiving.SentBy) ? "Quelqu'un parle" : receiving.SentBy;
        else if (!IsUsed)
            Status = "Vide";
        else if (IsMuted)
            Status = "SILENT";
        else
            Status = "";
    }

    private void ToggleTalk()
    {
        if (!IsUsed) return;

        if (!SofcomTalk.SetArmed(Number, !IsArmed))
            _parent.ShowNotice($"Tu peux parler sur {SofcomTalk.MaxChannels} canaux à la fois, pas plus.");

        Refresh();
    }

    private void ToggleMute()
    {
        IsMuted = !IsMuted;
        PushVolume();
        RememberLevel();
        Refresh();
    }

    private void CaptureKey()
    {
        if (SofcomKeys.IsCapturing) return;
        KeyText = "Appuie…";
        KeyLabel = "Appuie sur une touche…";
        _parent.ShowNotice("Appuie sur la touche ou le bouton voulu. Échap pour ne rien mettre.");
        SofcomKeys.Capture(SofcomKeys.ForChannel(Number), _parent.ReloadKeys);
    }
}
