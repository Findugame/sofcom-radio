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

    private readonly SofcomSquadChannels _owner;

    public SofcomGroup(string leader, IEnumerable<int> channels, SofcomSquadChannels owner)
    {
        Text = $"ALL {leader}";
        _owner = owner;
        _mask = channels.Aggregate(0, (mask, n) => mask | (1 << n));
        ToggleCommand = new DelegateCommand(() =>
        {
            owner.ToggleAll(_mask);
            Refresh();
        });
        Refresh();
    }

    public string Text { get; }
    public bool IsOn { get; private set; }
    public ICommand ToggleCommand { get; }

    public void Refresh()
    {
        IsOn = _owner.ArmedMask == _mask;
    }
}

/// <summary>The organisation chart of the squad mode, and the way to change it for everyone with the edit code.</summary>
public class SofcomTreeViewModel : PropertyChangedBaseClass
{
    private readonly SofcomViewModel _parent;

    public SofcomTreeViewModel(SofcomViewModel parent)
    {
        _parent = parent;
        Selected = parent.Live.Channels[0];
        CanEdit = Table.CanEdit;

        EditCommand = new DelegateCommand(StartEditing);
        DoneCommand = new DelegateCommand(Publish);
        CancelCommand = new DelegateCommand(StopEditing);
        AddCommand = new DelegateCommand(Add);
        RemoveCommand = new DelegateCommand(p => Remove((SofcomChannelViewModel)p));
    }

    public SofcomChannelViewModel Selected { get; set; }
    public bool IsEditing { get; private set; }
    public bool IsNotEditing => !IsEditing;

    /// <summary>Only with the edit code, see the settings.</summary>
    public bool CanEdit { get; private set; }

    public bool CanStartEditing => CanEdit && !IsEditing;

    public ICommand EditCommand { get; }
    public ICommand DoneCommand { get; }
    public ICommand CancelCommand { get; }
    public ICommand AddCommand { get; }
    public ICommand RemoveCommand { get; }

    public List<SofcomGroup> Groups { get; } = new();

    private static SofcomTable Table => SofcomTable.Instance;

    /// <summary>The view must be drawn again.</summary>
    public event Action LayoutChanged;

    public void Refresh()
    {
        foreach (var group in Groups) group.Refresh();
    }

    /// <summary>Another version of the table, or the edit code was given or forgotten.</summary>
    public void OnTableChanged()
    {
        CanEdit = Table.CanEdit;
        if (Table.Draft == null) IsEditing = false;
        if (!IsUsed(Selected)) Selected = _parent.Live.Channels.FirstOrDefault(IsUsed) ?? _parent.Live.Channels[0];
        LayoutChanged?.Invoke();
    }

    private static bool IsUsed(SofcomChannelViewModel channel)
    {
        return Table.Shown.Channels[channel.Number - 1].Name.Length > 0;
    }

    public void Move(int channel, int parent, int? next)
    {
        if (Table.Draft == null) return;

        if (!SofcomTree.Move(Table.Draft, channel, parent, next))
            _parent.ShowNotice("Un canal ne peut pas aller sous un canal qui dépend de lui.");
        else
            LayoutChanged?.Invoke();
    }

    private void StartEditing()
    {
        if (!Table.CanEdit) return;
        Table.Draft = Table.Current.Copy(Table.Current.Name);
        IsEditing = true;
        LayoutChanged?.Invoke();
    }

    /// <summary>Forgets the changes.</summary>
    public void StopEditing()
    {
        if (!IsEditing) return;
        Table.Draft = null;
        IsEditing = false;
        foreach (var channel in _parent.Live.Channels) channel.ReloadProfile();
        LayoutChanged?.Invoke();
    }

    private void Publish()
    {
        if (Table.Draft != null) Table.Publish(Table.Draft);
    }

    private void Add()
    {
        var draft = Table.Draft;
        if (draft == null) return;

        var number = draft.Channels.FindIndex(c => c.Name.Length == 0) + 1;
        if (number == 0)
        {
            _parent.ShowNotice($"Les {SofcomTable.MaxChannels} canaux sont déjà utilisés. Enlèves-en un d'abord.");
            return;
        }

        var name = 1;
        while (draft.Channels.Any(c => c.Name == $"CANAL {name}")) name++;
        draft.Channels[number - 1] = new SofcomChannel { Name = $"CANAL {name}", Parent = SofcomTree.Aside };
        _parent.Live.Channels[number - 1].ReloadProfile();
        Move(number, SofcomTree.Aside, null);
    }

    private void Remove(SofcomChannelViewModel channel)
    {
        if (Table.Draft == null) return;

        // aside first, so the channels under it stay in the chart
        SofcomTree.Move(Table.Draft, channel.Number, SofcomTree.Aside);
        Table.Draft.Channels[channel.Number - 1] = new SofcomChannel { Parent = SofcomTree.Aside };
        channel.ReloadProfile();
        LayoutChanged?.Invoke();
    }
}
