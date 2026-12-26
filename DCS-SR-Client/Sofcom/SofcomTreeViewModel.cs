using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Input;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Helpers;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.Sofcom;

/// <summary>"ALL RED": talk on a channel and the ones under it with one click.</summary>
public class SofcomGroup : PropertyChangedBaseClass
{
    private readonly int _mask;

    public SofcomGroup(string leader, IEnumerable<int> channels)
    {
        Text = $"ALL {leader}";
        _mask = channels.Aggregate(0, (mask, n) => mask | (1 << n));
        ToggleCommand = new DelegateCommand(() =>
        {
            SofcomTalk.SetArmedMask(IsOn ? 0 : _mask);
            Refresh();
        });
        Refresh();
    }

    public string Text { get; }
    public bool IsOn { get; private set; }
    public ICommand ToggleCommand { get; }

    public void Refresh()
    {
        // a player's group may close some of these channels
        var wanted = SofcomSquad.Instance.Filter(_mask);
        IsOn = wanted != 0 && SofcomTalk.ArmedMask == wanted;
    }
}

/// <summary>The organisation chart, and the mode to change it.</summary>
public class SofcomTreeViewModel : PropertyChangedBaseClass
{
    private readonly SofcomViewModel _parent;
    private SofcomProfile _before;
    private long _unlockUntil;

    public SofcomTreeViewModel(SofcomViewModel parent)
    {
        _parent = parent;
        Selected = parent.Channels[0];

        EditCommand = new DelegateCommand(StartEditing);
        DoneCommand = new DelegateCommand(() => IsEditing = false);
        CancelCommand = new DelegateCommand(Cancel);
        AddCommand = new DelegateCommand(Add);
        LockCommand = new DelegateCommand(ToggleLock);
        LockText = GetLockText();
        RemoveCommand = new DelegateCommand(p => Remove((SofcomChannelViewModel)p));
    }

    public SofcomChannelViewModel Selected { get; set; }
    public bool IsEditing { get; private set; }
    public bool IsNotEditing => !IsEditing;
    public bool CanEdit => !IsEditing && !IsLocked;
    public bool IsLocked { get; private set; } = Profile.PlacesLocked;
    public string LockText { get; private set; }

    public ICommand EditCommand { get; }
    public ICommand DoneCommand { get; }
    public ICommand CancelCommand { get; }
    public ICommand AddCommand { get; }
    public ICommand LockCommand { get; }
    public ICommand RemoveCommand { get; }

    public List<SofcomGroup> Groups { get; } = new();

    private static SofcomProfile Profile => SofcomProfiles.Instance.Current;

    /// <summary>The view must be drawn again.</summary>
    public event Action LayoutChanged;

    public void Refresh()
    {
        foreach (var group in Groups) group.Refresh();

        if (_unlockUntil == 0 || DateTime.Now.Ticks <= _unlockUntil) return;
        _unlockUntil = 0;
        LockText = GetLockText();
    }

    /// <summary>Another profile, or the same one changed from anywhere.</summary>
    public void OnProfileChanged()
    {
        if (IsEditing && (Profile.Locked || Profile.Name != _before.Name)) IsEditing = false;
        _unlockUntil = 0;
        IsLocked = Profile.PlacesLocked;
        LockText = GetLockText();
        if (!Selected.IsUsed) Selected = _parent.Channels.FirstOrDefault(c => c.IsUsed) ?? _parent.Channels[0];
        LayoutChanged?.Invoke();
    }

    public void Move(int channel, int parent, int? next)
    {
        if (!SofcomTree.Move(Profile, channel, parent, next))
        {
            _parent.ShowNotice("Un canal ne peut pas aller sous un canal qui dépend de lui.");
            return;
        }

        SofcomProfiles.Instance.SaveTree();
    }

    private static string GetLockText()
    {
        return Profile.PlacesLocked ? "Déverrouiller les places" : "Verrouiller les places";
    }

    private void ToggleLock()
    {
        if (Profile.Locked)
        {
            _parent.ShowNotice("Ce profil est verrouillé. Déverrouille-le dans le menu « Profil ».");
            return;
        }

        // two clicks to unlock, like the profile
        if (IsLocked && _unlockUntil == 0)
        {
            _unlockUntil = DateTime.Now.AddSeconds(4).Ticks;
            LockText = "Clique encore pour déverrouiller";
            return;
        }

        SofcomProfiles.Instance.SetPlacesLocked(!IsLocked);
    }

    private void StartEditing()
    {
        if (Profile.Locked)
        {
            _parent.ShowNotice("Ce profil est verrouillé. Déverrouille-le dans le menu « Profil ».");
            return;
        }

        _before = Profile.Copy(Profile.Name);
        IsEditing = true;
        LayoutChanged?.Invoke();
    }

    private void Cancel()
    {
        IsEditing = false;
        SofcomProfiles.Instance.Restore(_before);
    }

    private void Add()
    {
        var number = Profile.Channels.FindIndex(c => c.Frequency == 0) + 1;
        if (number == 0)
        {
            _parent.ShowNotice("Les 10 canaux sont déjà utilisés. Enlèves-en un d'abord.");
            return;
        }

        // a frequency nobody uses yet, to be changed in the box
        var frequency = 300.0;
        while (Profile.Channels.Any(c => Math.Abs(c.Frequency - frequency) < 0.0005)) frequency++;
        SofcomProfiles.Instance.SetChannel(number, $"Canal {number}", frequency);
        Move(number, SofcomTree.Aside, null);
    }

    private void Remove(SofcomChannelViewModel channel)
    {
        // aside first, so the channels under it stay in the chart
        Move(channel.Number, SofcomTree.Aside, null);
        SofcomProfiles.Instance.SetChannel(channel.Number, "", 0);
    }
}
