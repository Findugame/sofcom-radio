using System;
using System.Globalization;
using System.Windows.Input;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Singletons;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Helpers;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Settings;
using InputBinding = Ciribob.DCS.SimpleRadio.Standalone.Common.Settings.InputBinding;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.Sofcom;

/// <summary>
///     One of the ten channels of the free mode, shown in the console and in the small window.
///     See SofcomSquadChannelViewModel for the ones of the squad mode.
/// </summary>
public class SofcomChannelViewModel : PropertyChangedBaseClass
{
    protected readonly SofcomViewModel _parent;
    protected double _volume;

    public SofcomChannelViewModel(int number, SofcomViewModel parent)
    {
        Number = number;
        _parent = parent;
        LoadLevel();

        ToggleTalkCommand = new DelegateCommand(ToggleTalk);
        ToggleMuteCommand = new DelegateCommand(ToggleMute);
        KeyCommand = new DelegateCommand(CaptureKey);
        AddCommand = new DelegateCommand(Add);
        RemoveCommand = new DelegateCommand(Remove);
        ReloadKey();
    }

    public int Number { get; }

    /// <summary>The SRS radio it is on, or 0 when it is off.</summary>
    protected virtual int Radio => Number;

    protected virtual InputBinding Key => SofcomKeys.ForChannel(Number);

    public ICommand ToggleTalkCommand { get; }
    public ICommand ToggleMuteCommand { get; }
    public ICommand KeyCommand { get; }

    public ICommand AddCommand { get; }
    public ICommand RemoveCommand { get; }

    // ---- the console only shows the channels in use, and a button in the first free place ----

    private bool _isOpen; // stays there while it is being filled in, or emptied

    /// <summary>The player just opened this place: the cursor goes to the frequency.</summary>
    public bool WantsFocus { get; set; }

    public bool IsShown { get; private set; }
    public bool IsAddButton { get; private set; }
    public bool IsInConsole => IsShown || IsAddButton;
    public bool CanRemove { get; private set; }

    public void ClosePlace()
    {
        _isOpen = false;
    }

    /// <param name="canAdd">the button is not in a place before this one, and the profile is not locked</param>
    /// <returns>true when this place has the button</returns>
    public bool PlaceInConsole(bool isLocked, bool canAdd)
    {
        var hasContent = Channel.Frequency != 0 || !string.IsNullOrEmpty(Channel.Name);
        if (hasContent) _isOpen = true;
        IsShown = hasContent || (_isOpen && !isLocked);
        IsAddButton = !IsShown && canAdd;
        CanRemove = !isLocked;
        return IsAddButton;
    }

    private void Add()
    {
        _isOpen = true;
        WantsFocus = true;
        _parent.PlaceChannels();
    }

    private void Remove()
    {
        if (!CanRemove) return;
        SofcomProfiles.Instance.SetFrequency(Number, 0);
        SofcomProfiles.Instance.SetName(Number, "");
        _isOpen = false;
        ReloadProfile();
        _parent.PlaceChannels();
    }

    public bool IsUsed { get; private set; }
    public bool IsSelected { get; private set; }
    public bool IsArmed { get; private set; }
    public bool IsMuted { get; protected set; }
    public bool IsTransmitting { get; private set; }
    public bool IsReceiving { get; private set; }
    public string Status { get; protected set; } = "";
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

    protected virtual SofcomChannel Channel => SofcomProfiles.Instance.Current.Channels[Number - 1];

    public virtual string Name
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

    public virtual string Frequency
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
            Refresh();
        }
    }

    // ---- which ear: -1 left, 0 both, 1 right. SRS keeps it with the player's other settings ----

    private ProfileSettingsKeys PanKey => ProfileSettingsKeys.Radio1Channel + (Number - 1);

    protected virtual double Pan
    {
        get => GlobalSettingsStore.Instance.ProfileSettingsStore.GetClientSettingFloat(PanKey);
        set => GlobalSettingsStore.Instance.ProfileSettingsStore.SetClientSettingFloat(PanKey, (float)value);
    }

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

    private void SetPan(bool isChosen, double pan)
    {
        // the two other buttons also report that they are no longer chosen
        if (!isChosen) return;
        Pan = pan;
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
            if (value > 0) OnVolumeRaised();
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
        var key = SofcomKeys.Describe(Key);
        KeyText = key ?? "Touche";
        KeyLabel = key == null ? "Choisir une touche" : $"Touche : {key}";
        KeyHelp = SofcomTalk.KeysChoose
            ? "Touche pour passer sur ce canal. Tu parles ensuite avec ta touche pour parler."
            : "Touche pour parler sur ce canal seulement.";
    }

    protected virtual void OnVolumeRaised()
    {
        IsMuted = false;
    }

    protected virtual void LoadLevel()
    {
        _volume = Math.Clamp(_parent.Settings.Volumes[Number - 1], 0, 100);
        IsMuted = _parent.Settings.Muted[Number - 1];
    }

    protected virtual void RememberLevel()
    {
        _parent.Settings.Volumes[Number - 1] = _volume;
        _parent.Settings.Muted[Number - 1] = IsMuted;
        _parent.SaveSoon();
    }

    private void PushVolume()
    {
        if (Radio == 0) return;

        // called often: SRS goes back to full volume at every connection
        var wanted = IsMuted ? 0 : (float)(_volume / 100);
        var radio = RadioHelper.GetRadio(Radio);
        if (radio != null && Math.Abs(radio.volume - wanted) > 0.001) RadioHelper.SetRadioVolume(wanted, Radio);
    }

    public virtual void Refresh()
    {
        var state = ClientStateSingleton.Instance;
        var radio = Radio;

        IsUsed = Channel.Frequency != 0;
        if (!IsUsed && radio != 0 && SofcomTalk.IsArmed(radio)) SofcomTalk.SetArmed(radio, false);

        PushVolume();
        IsSelected = _parent.Tree?.Selected == this;
        IsArmed = radio != 0 && SofcomTalk.IsArmed(radio);
        IsTransmitting = IsUsed && radio != 0 && state.RadioSendingState.IsSending &&
                         (SofcomTalk.Pressed & (1 << radio)) != 0;

        var receiving = radio == 0 ? null : state.RadioReceivingState[radio];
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

    protected virtual void ToggleTalk()
    {
        if (!IsUsed) return;

        if (!SofcomTalk.SetArmed(Radio, !IsArmed))
            _parent.ShowNotice($"Tu peux parler sur {SofcomTalk.MaxChannels} canaux à la fois, pas plus.");

        Refresh();
    }

    protected virtual void ToggleMute()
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
        SofcomKeys.Capture(Key, _parent.ReloadKeys);
    }
}
