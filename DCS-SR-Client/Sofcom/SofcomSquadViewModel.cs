using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Helpers;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.Sofcom;

/// <summary>A channel in the squad list.</summary>
public class SofcomSquadRow : PropertyChangedBaseClass
{
    public SofcomChannelViewModel Channel { get; init; }
    public Thickness Indent { get; init; }
    public string CountText { get; init; }

    /// <summary>false for a channel that is aside: nobody can be placed there</summary>
    public bool IsGroup { get; init; }

    public bool CanFold { get; init; }
    public bool IsFolded { get; init; }
    public bool IsMine { get; init; }
    public bool CanJoin => IsGroup && !IsMine;
    public string FoldIcon => IsFolded ? "\uE76C" : "\uE70D";
    public ICommand FoldCommand { get; init; }
    public ICommand JoinCommand { get; init; }

    /// <summary>Somebody is being dragged over it.</summary>
    public bool IsTarget { get; set; }
}

/// <summary>A player in the squad list.</summary>
public class SofcomSquadPerson : PropertyChangedBaseClass
{
    public SofcomMember Member { get; init; }
    public SofcomSquadRow Row { get; init; }
    public Thickness Indent { get; init; }
    public bool CanMove { get; init; }
    public string Name => Member.IsMe ? $"{Member.Name} (toi)" : Member.Name;
    public bool IsMe => Member.IsMe;
    public string Note => Member.IsSofcom ? "" : "SRS";
    public string Help => Member.IsSofcom ? null : "Il est sur SRS : il règle ses canaux lui-même.";
    public bool IsTalking { get; set; }
}

/// <summary>The squad tab: the channels as a list, with the players in their group.</summary>
public class SofcomSquadViewModel : PropertyChangedBaseClass
{
    private readonly HashSet<string> _folded = new();
    private readonly SofcomViewModel _parent;
    private string _drawn;
    private List<SofcomMember> _members = new();
    private int _tick;

    public SofcomSquadViewModel(SofcomViewModel parent)
    {
        _parent = parent;
        LeaveCommand = new DelegateCommand(() => PlaceMe(""));
        SofcomSquad.Instance.MyPlaceChanged += OnMyPlaceChanged;
    }

    /// <summary>SofcomSquadRow and SofcomSquadPerson, in display order.</summary>
    public List<object> Rows { get; private set; } = new();

    public List<SofcomSquadPerson> Unplaced { get; private set; } = new();
    public bool HasUnplaced => Unplaced.Count > 0;
    public string MyPlaceText { get; private set; } = "Aucune";
    public string MyChannelsText { get; private set; } = "";
    public string RightsText { get; private set; } = "";
    public bool HasPlace { get; private set; }
    public bool IsTargetOutside { get; set; }
    public ICommand LeaveCommand { get; }

    private static SofcomProfile Profile => SofcomProfiles.Instance.Current;
    private static SofcomSquad Squad => SofcomSquad.Instance;

    public void OnConnected()
    {
        var settings = _parent.Settings;
        var isRecent = DateTime.UtcNow - settings.PlaceTime < TimeSpan.FromHours(6);
        if (Squad.MyPlace.Length == 0 && isRecent && !string.IsNullOrEmpty(settings.Place))
            Squad.Restore(Profile, settings.Place);
        _tick = 0;
        Refresh();
    }

    public void Refresh()
    {
        // three times a second is enough for the groups, the voices are followed at every call
        if (_tick++ % 3 == 0)
        {
            var me = _parent.Srs.ClientState.ShortGUID;
            _members = Squad.Follow(Profile, me, _parent.Callsign, GetOthers(me));
            Draw();
        }

        var talking = _parent.Channels.Where(c => c.IsReceiving).Select(c => c.Status).ToHashSet();
        var isMicOpen = _parent.Channels.Any(c => c.IsTransmitting);
        foreach (var person in Rows.OfType<SofcomSquadPerson>().Concat(Unplaced))
            person.IsTalking = person.IsMe ? isMicOpen : talking.Contains(person.Member.Name);
    }

    private List<(string Guid, string Name, string Unit)> GetOthers(string me)
    {
        // only the players who gave the same password
        var side = _parent.Srs.ClientState.PlayerCoaltionLocationMetadata.side;
        return _parent.Srs.Clients.Clients.Values
            .Where(c => c.ClientGuid != null && c.ClientGuid != me && c.Coalition == side)
            .Select(c => (c.ClientGuid, string.IsNullOrWhiteSpace(c.Name) ? "Sans nom" : c.Name, c.RadioInfo?.unit))
            .OrderBy(c => c.Item2, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>Puts a player in a group, "" for none.</summary>
    public void Place(SofcomMember member, string place)
    {
        if (member.Place == place) return;

        var other = _parent.Srs.Clients.Clients.GetValueOrDefault(member.Guid);
        var version = SofcomSquad.Read(other?.RadioInfo?.unit)?.Version ?? 0;
        if (!Squad.Place(Profile, member, place, version)) ShowRights();

        _tick = 0;
        Refresh();
    }

    public void ShowRights()
    {
        _parent.ShowNotice($"Tu peux déplacer ton nom. Pour les autres, c'est {LeaderNames()}.");
    }

    private void PlaceMe(string place)
    {
        var me = _members.FirstOrDefault(m => m.IsMe);
        if (me != null) Place(me, place);
    }

    private void OnMyPlaceChanged(string by)
    {
        SofcomProfiles.Instance.ReloadRadios();

        var channel = SofcomTree.Find(Profile, Squad.MyPlace);
        if (channel != 0) SofcomTalk.SetArmedMask(1 << channel);
        foreach (var c in _parent.Channels) c.Refresh();
        _parent.Tree.OnProfileChanged();

        _parent.Settings.Place = Squad.MyPlace;
        _parent.Settings.PlaceTime = DateTime.UtcNow;
        _parent.SaveSoon();

        if (by.Length > 0)
            _parent.ShowNotice(channel == 0 ? $"{by} t'a retiré de ton groupe." : $"{by} t'a mis dans {Squad.MyPlace}.");
    }

    private static string LeaderNames()
    {
        return string.Join(" ou ", Profile.Channels.Select(c => c.Name)
            .Where(n => SofcomTree.IsLeader(Profile, n)).Distinct());
    }

    private void Draw()
    {
        // the list is only built again when something in it changed, or the mouse would lose its place
        var key = string.Join("|", _members) + "#" + string.Join("|", _folded) + "#" +
                  string.Join("|", Profile.Channels.Select(c => $"{c.Name},{c.Frequency != 0},{c.Parent},{c.Rank}"));
        if (key == _drawn) return;
        _drawn = key;
        if (_members.Count == 0) return;

        var rows = new List<object>();
        var isLeader = SofcomTree.IsLeader(Profile, Squad.MyPlace);

        foreach (var channel in SofcomTree.Children(Profile, SofcomTree.Top)) AddGroup(rows, channel, 0, isLeader);
        foreach (var channel in SofcomTree.Children(Profile, SofcomTree.Aside))
            rows.Add(new SofcomSquadRow { Channel = _parent.Channels[channel - 1], CountText = "" });

        Rows = rows;
        Unplaced = _members.Where(m => m.Place.Length == 0)
            .Select(m => new SofcomSquadPerson { Member = m, CanMove = m.IsMe || isLeader }).ToList();

        var mine = _members.First(m => m.IsMe).Place;
        HasPlace = mine.Length > 0;
        MyPlaceText = HasPlace ? mine : "Aucune";
        MyChannelsText = HasPlace
            ? "Tes canaux : " + string.Join(", ", _parent.Channels.Where(c => c.IsUsed).Select(c => c.ShortName)) + "."
            : "Tu as tous les canaux. Glisse ton nom dans un groupe pour n'avoir que les siens.";
        RightsText = isLeader
            ? "Tu peux glisser tout le monde."
            : $"{LeaderNames()} peut placer les autres.";
    }

    private int AddGroup(List<object> rows, int channel, int level, bool isLeader)
    {
        var name = Profile.Channels[channel - 1].Name;
        var here = _members.Where(m => m.Place == name && name.Length > 0).ToList();
        var children = SofcomTree.Children(Profile, channel);
        var isFolded = _folded.Contains(name);

        var inside = new List<object>();
        var count = here.Count;
        foreach (var child in children) count += AddGroup(inside, child, level + 1, isLeader);

        var row = new SofcomSquadRow
        {
            Channel = _parent.Channels[channel - 1],
            Indent = new Thickness(level * 22, 0, 0, 0),
            CountText = count == 0 ? "" : count.ToString(),
            IsGroup = name.Length > 0,
            CanFold = here.Count + children.Count > 0,
            IsFolded = isFolded,
            IsMine = name.Length > 0 && Squad.MyPlace == name,
            FoldCommand = new DelegateCommand(() =>
            {
                if (!_folded.Remove(name)) _folded.Add(name);
                Draw();
            }),
            JoinCommand = new DelegateCommand(() => PlaceMe(name))
        };

        rows.Add(row);
        if (isFolded) return count;

        rows.AddRange(here.Select(m => new SofcomSquadPerson
        {
            Member = m, Row = row, CanMove = m.IsMe || isLeader, Indent = new Thickness(level * 22 + 26, 0, 0, 0)
        }));
        rows.AddRange(inside);
        return count;
    }
}
