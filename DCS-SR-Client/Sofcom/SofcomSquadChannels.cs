using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Audio.Providers;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Helpers;
using InputBinding = Ciribob.DCS.SimpleRadio.Standalone.Common.Settings.InputBinding;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.Sofcom;

/// <summary>A channel of the squad table. It is listened to when one of the ten SRS radios is on it.</summary>
public class SofcomSquadChannelViewModel : SofcomChannelViewModel
{
    private readonly SofcomSquadChannels _owner;

    public SofcomSquadChannelViewModel(int number, SofcomViewModel parent, SofcomSquadChannels owner)
        : base(number, parent)
    {
        _owner = owner;
    }

    protected override int Radio => _owner?.RadioOf(Number) ?? 0;
    protected override InputBinding Key => SofcomKeys.ForSquadChannel(Number);
    protected override SofcomChannel Channel => SofcomTable.Instance.Current.Channels[Number - 1];

    // the chart shows the new names while they are being typed, the radios wait for the end
    private static SofcomTable Table => SofcomTable.Instance;
    private SofcomChannel Shown => Table.Shown.Channels[Number - 1];

    public override string Name
    {
        get => Shown.Name;
        set
        {
            var name = SofcomTable.CleanName(value);

            if (name.Length == 0)
                _parent.ShowNotice("Un canal doit avoir un nom.");
            else if (Table.Shown.Channels.Any(c => c != Shown && c.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
                _parent.ShowNotice($"Il y a déjà un canal « {name} ».");
            else if (Table.Draft != null)
                Shown.Name = name;

            NotifyPropertyChanged(nameof(Name));
            NotifyPropertyChanged(nameof(ShortName));
        }
    }

    public override string Frequency
    {
        get => Shown.IsHidden ? "Masqué" : Shown.Frequency == 0 ? "" : Shown.Frequency.ToString("0.000", CultureInfo.InvariantCulture);
        set
        {
            var text = (value ?? "").Trim().Replace(',', '.');
            var isNumber = double.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture,
                out var frequency);

            if (text.Length > 0 && !(isNumber && SofcomProfiles.IsValid(frequency)))
                _parent.ShowNotice(
                    $"Fréquence refusée : tape un nombre de {SofcomProfiles.MinFrequency} à {SofcomProfiles.MaxFrequency}.");
            else if (Table.Draft != null)
                Shown.Frequency = text.Length == 0 ? 0 : Math.Round(frequency, 3);

            NotifyPropertyChanged(nameof(Frequency));
        }
    }

    protected override double Pan
    {
        get => _parent.Settings.SquadPans[Number - 1];
        set
        {
            _parent.Settings.SquadPans[Number - 1] = value;
            _parent.SaveSoon();
        }
    }

    protected override void LoadLevel()
    {
        _volume = Math.Clamp(_parent.Settings.SquadVolumes[Number - 1], 0, 100);
        IsMuted = true;
    }

    protected override void RememberLevel()
    {
        _parent.Settings.SquadVolumes[Number - 1] = _volume;
        _parent.SaveSoon();
    }

    protected override void OnVolumeRaised()
    {
        // the slider sets a level, it does not turn a channel on
    }

    public override void Refresh()
    {
        IsMuted = Radio == 0;
        base.Refresh();
        if (IsMuted) Status = "";
    }

    protected override void ToggleTalk()
    {
        if (Radio == 0 && !_owner.TurnOn(Number)) return;
        base.ToggleTalk();
    }

    protected override void ToggleMute()
    {
        if (Radio == 0) _owner.TurnOn(Number);
        else _owner.TurnOff(Number);
    }
}

/// <summary>
///     Gives the ten SRS radios to the channels of the squad table the player listens to.
///     A channel keeps its radio as long as it is on.
/// </summary>
public class SofcomSquadChannels : PropertyChangedBaseClass
{
    private readonly SofcomViewModel _parent;

    // the channel each radio is on, 0 for none. Also read by the keys and by the sound, on their own threads
    private volatile int[] _onRadio = new int[SofcomTalk.ChannelCount + 1];

    public SofcomSquadChannels(SofcomViewModel parent)
    {
        _parent = parent;
        Channels = Enumerable.Range(1, SofcomTable.MaxChannels)
            .Select(n => (SofcomChannelViewModel)new SofcomSquadChannelViewModel(n, parent, this)).ToList();
    }

    public List<SofcomChannelViewModel> Channels { get; }

    /// <summary>The channels that are on, for the small window.</summary>
    public List<SofcomChannelViewModel> On { get; private set; } = new();

    public bool IsActive { get; private set; }
    public string CountText { get; private set; } = "";

    /// <summary>What the player listens to and talks on, as bits of channels.</summary>
    public int OnMask => _onRadio.Where(n => n != 0).Aggregate(0, (mask, n) => mask | (1 << n));

    public int ArmedMask => Enumerable.Range(1, SofcomTalk.ChannelCount)
        .Where(r => _onRadio[r] != 0 && SofcomTalk.IsArmed(r)).Aggregate(0, (mask, r) => mask | (1 << _onRadio[r]));

    private static SofcomProfile Table => SofcomTable.Instance.Current;

    public int RadioOf(int channel)
    {
        return Math.Max(0, Array.IndexOf(_onRadio, channel, 1));
    }

    public void Start(int on, int armed)
    {
        IsActive = true;
        SofcomTalk.SquadRadio = RadioOf;
        SofcomTalk.SquadOrder = GetOrder;
        SofcomTalk.SquadKeyOnDark = n => SofcomViewModel.OnUi(() => OnKeyOnDark(n));
        RadioMixingProvider.BalanceOverride = GetBalance;
        Set(on, armed);
    }

    public void Stop()
    {
        IsActive = false;
        SofcomTalk.SquadRadio = null;
        SofcomTalk.SquadOrder = null;
        SofcomTalk.SquadKeyOnDark = null;
        RadioMixingProvider.BalanceOverride = null;
        _onRadio = new int[SofcomTalk.ChannelCount + 1];
        SofcomProfiles.Instance.SetLive(null);
        On = new List<SofcomChannelViewModel>();
        CountText = "";
    }

    /// <summary>Turns on these channels and no other, and talks on the armed ones.</summary>
    public void Set(int on, int armed)
    {
        if (!IsActive) return;

        var wanted = Enumerable.Range(1, SofcomTable.MaxChannels)
            .Where(n => (on & (1 << n)) != 0 && Table.Channels[n - 1].Name.Length > 0 && Table.Channels[n - 1].Frequency != 0)
            .Take(SofcomTalk.ChannelCount).ToList();

        // whoever already has a radio keeps it, so nothing is cut in the middle of a sentence
        var radios = _onRadio.Select(n => wanted.Contains(n) ? n : 0).ToArray();
        foreach (var n in wanted.Except(radios).ToList()) radios[Array.IndexOf(radios, 0, 1)] = n;

        // nothing may go out on a radio while it changes channel
        for (var r = 1; r < radios.Length; r++)
            if (radios[r] != _onRadio[r]) SofcomTalk.SetArmed(r, false);
        _onRadio = radios;
        SofcomProfiles.Instance.SetLive(radios.Skip(1)
            .Select(n => n == 0 ? new SofcomChannel() : Table.Channels[n - 1]).ToList());

        var armedRadios = wanted.Where(n => (armed & (1 << n)) != 0).Take(SofcomTalk.MaxChannels)
            .Aggregate(0, (mask, n) => mask | (1 << RadioOf(n)));
        SofcomTalk.SetArmedMask(armedRadios);

        CountText = $"{wanted.Count}/{SofcomTalk.ChannelCount}";
        On = GetInOrder().Where(n => RadioOf(n) != 0).Select(n => Channels[n - 1]).ToList();
        _parent.OnLiveChanged();
        foreach (var channel in Channels) channel.Refresh();
    }

    /// <summary>The table changed: new frequencies, or channels that are gone.</summary>
    public void Reload()
    {
        foreach (var channel in Channels) channel.ReloadProfile();
        Set(OnMask, ArmedMask);
    }

    public bool TurnOn(int channel)
    {
        if (RadioOf(channel) != 0) return true;

        if (Table.Channels[channel - 1].Frequency == 0)
        {
            _parent.ShowNotice(Table.Channels[channel - 1].IsHidden
                ? "Canal masqué : il faut le mot de passe de l'escouade."
                : "Ce canal n'a pas encore de fréquence.");
            return false;
        }

        if (BitOperations.PopCount((uint)OnMask) >= SofcomTalk.ChannelCount)
        {
            _parent.ShowNotice($"Déjà {SofcomTalk.ChannelCount} canaux allumés. Coupes-en un d'abord.");
            return false;
        }

        Set(OnMask | (1 << channel), ArmedMask);
        return true;
    }

    public void TurnOff(int channel)
    {
        Set(OnMask & ~(1 << channel), ArmedMask);
    }

    /// <summary>"ALL RED": talks on a group of channels, or stops.</summary>
    public void ToggleAll(int channels)
    {
        if (ArmedMask == channels)
        {
            SofcomTalk.SetArmedMask(0);
            return;
        }

        foreach (var n in Enumerable.Range(1, SofcomTable.MaxChannels).Where(n => (channels & (1 << n)) != 0))
            if (!TurnOn(n)) return;
        Set(OnMask, channels);
    }

    private void OnKeyOnDark(int channel)
    {
        if (IsActive && TurnOn(channel) && SofcomTalk.KeysChoose) SofcomTalk.SetArmedMask(1 << RadioOf(channel));
    }

    private float? GetBalance(int radio)
    {
        var channel = radio > 0 && radio < _onRadio.Length ? _onRadio[radio] : 0;
        return channel == 0 ? null : (float)_parent.Settings.SquadPans[channel - 1];
    }

    /// <summary>The radios that are on, from the top of the list to the bottom.</summary>
    private List<int> GetOrder()
    {
        return GetInOrder().Select(RadioOf).Where(r => r != 0).ToList();
    }

    private static IEnumerable<int> GetInOrder()
    {
        return Under(SofcomTree.Top).Concat(SofcomTree.Children(Table, SofcomTree.Aside));

        static IEnumerable<int> Under(int parent)
        {
            return SofcomTree.Children(Table, parent).SelectMany(n => Under(n).Prepend(n));
        }
    }
}
