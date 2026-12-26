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

public record SofcomSquadChoice(string Text, ICommand Command);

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
    public string LeadsText => Member.Post.Leads.Length == 0 ? "" : $"chef de {Member.Post.Leads}";
    public bool IsLeader => Member.Post.Leads.Length > 0;

    /// <summary>What he can be made the leader of. Empty when it is not for me to say.</summary>
    public List<SofcomSquadChoice> Choices { get; init; } = new();

    public bool HasChoices => Choices.Count > 0;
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
        SofcomSquad.Instance.MyPostChanged += OnMyPostChanged;
    }

    /// <summary>SofcomSquadRow and SofcomSquadPerson, in display order.</summary>
    public List<object> Rows { get; private set; } = new();

    public List<SofcomSquadPerson> Unplaced { get; private set; } = new();
    public bool HasUnplaced => Unplaced.Count > 0;
    public string MyPlaceText { get; private set; } = "Aucune";
    public string MyLeadsText { get; private set; } = "";
    public bool IsLeading => MyLeadsText.Length > 0;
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
        if (Squad.MyPost.Place.Length == 0 && isRecent && !string.IsNullOrEmpty(settings.Place))
            Squad.Restore(Profile, new SofcomPost(settings.Place, settings.Leads ?? ""));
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
        // a leader who only changes group stays a leader, if that is possible from there
        if (member.Post.Place != place) Assign(member, member.Post with { Place = place });
    }

    /// <summary>Makes a player the leader of a group, "" for none. The one before him gives his place.</summary>
    private void MakeLeader(SofcomMember member, string leads)
    {
        foreach (var old in _members.Where(m => m.Guid != member.Guid && leads.Length > 0 && m.Post.Leads == leads).ToList())
            if (SofcomTree.CanAssign(Profile, Squad.MyPost, old.Post, old.Post))
                Assign(old, old.Post with { Leads = "" });

        Assign(member, member.Post with { Leads = leads });
    }

    private void Assign(SofcomMember member, SofcomPost post)
    {
        var other = _parent.Srs.Clients.Clients.GetValueOrDefault(member.Guid);
        var version = SofcomSquad.Read(other?.RadioInfo?.unit)?.Version ?? 0;
        if (!Squad.Assign(Profile, member, post, version)) ShowRights();

        _tick = 0;
        Refresh();
    }

    public void ShowRights()
    {
        _parent.ShowNotice(Squad.MyPost.Leads.Length > 0
            ? $"Tu peux placer les gens de {Squad.MyPost.Leads}, dans {Squad.MyPost.Leads} seulement."
            : "Tu peux déplacer ton nom. Pour les autres, il faut être chef.");
    }

    private void PlaceMe(string place)
    {
        var me = _members.FirstOrDefault(m => m.IsMe);
        if (me != null) Place(me, place);
    }

    private void OnMyPostChanged(SofcomPost before, string by)
    {
        SofcomProfiles.Instance.ReloadRadios();

        var post = Squad.MyPost;
        var hasMoved = post.Place != before.Place;
        var channel = SofcomTree.Find(Profile, post.Place);
        if (channel != 0 && hasMoved) SofcomTalk.SetArmedMask(1 << channel);
        foreach (var c in _parent.Channels) c.Refresh();
        _parent.Tree.OnProfileChanged();

        _parent.Settings.Place = post.Place;
        _parent.Settings.Leads = post.Leads;
        _parent.Settings.PlaceTime = DateTime.UtcNow;
        _parent.SaveSoon();

        if (by.Length == 0) return;
        if (hasMoved)
            _parent.ShowNotice(channel == 0 ? $"{by} t'a retiré de ton groupe." : $"{by} t'a mis dans {post.Place}.");
        else if (post.Leads != before.Leads)
            _parent.ShowNotice(post.Leads.Length == 0
                ? $"{by} a nommé un autre chef de {before.Leads}."
                : $"{by} t'a nommé chef de {post.Leads}.");
    }

    private static string LeaderNames()
    {
        return string.Join(", ", Profile.Channels.Select(c => c.Name)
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

        foreach (var channel in SofcomTree.Children(Profile, SofcomTree.Top)) AddGroup(rows, channel, 0);
        foreach (var channel in SofcomTree.Children(Profile, SofcomTree.Aside))
            rows.Add(new SofcomSquadRow { Channel = _parent.Channels[channel - 1], CountText = "" });

        Rows = rows;
        Unplaced = _members.Where(m => m.Post.Place.Length == 0)
            .Select(m => new SofcomSquadPerson { Member = m, CanMove = CanMove(m) }).ToList();

        var mine = _members.First(m => m.IsMe).Post;
        HasPlace = mine.Place.Length > 0;
        MyPlaceText = HasPlace ? mine.Place : "Aucune";
        MyLeadsText = mine.Leads.Length > 0 ? $"Chef de {mine.Leads}" : "";
        MyChannelsText = HasPlace
            ? "Tes canaux : " + string.Join(", ", _parent.Channels.Where(c => c.IsUsed).Select(c => c.ShortName)) + "."
            : "Tu as tous les canaux. Glisse ton nom dans un groupe pour n'avoir que les siens.";
        RightsText = SofcomTree.IsLeader(Profile, mine.Place) || SofcomTree.IsLeader(Profile, mine.Leads)
            ? "Tu peux glisser tout le monde et nommer les chefs."
            : mine.Leads.Length > 0
                ? $"Tu peux placer les gens de {mine.Leads}."
                : $"{LeaderNames()} et les chefs placent les autres.";
    }

    private static bool CanMove(SofcomMember member)
    {
        return member.IsMe || SofcomTree.CanAssign(Profile, Squad.MyPost, member.Post, member.Post);
    }

    private List<SofcomSquadChoice> GetChoices(SofcomMember member)
    {
        // a radio on the original SRS cannot follow, the title would mean nothing
        if (!CanMove(member) || !member.IsSofcom) return new List<SofcomSquadChoice>();

        var choices = SofcomTree.CanLead(Profile, member.Post.Place)
            .Where(n => n != member.Post.Leads)
            .Where(n => member.IsMe || SofcomTree.CanAssign(Profile, Squad.MyPost, member.Post, member.Post with { Leads = n }))
            .Select(n => new SofcomSquadChoice($"Chef de {n}", new DelegateCommand(() => MakeLeader(member, n)))).ToList();

        if (member.Post.Leads.Length > 0)
            choices.Add(new SofcomSquadChoice("N'est plus chef", new DelegateCommand(() => MakeLeader(member, ""))));
        return choices;
    }

    private int AddGroup(List<object> rows, int channel, int level)
    {
        var name = Profile.Channels[channel - 1].Name;
        var here = _members.Where(m => m.Post.Place == name && name.Length > 0)
            .OrderByDescending(m => m.Post.Leads.Length > 0).ToList();
        var children = SofcomTree.Children(Profile, channel);
        var isFolded = _folded.Contains(name);

        var inside = new List<object>();
        var count = here.Count;
        foreach (var child in children) count += AddGroup(inside, child, level + 1);

        var row = new SofcomSquadRow
        {
            Channel = _parent.Channels[channel - 1],
            Indent = new Thickness(level * 22, 0, 0, 0),
            CountText = count == 0 ? "" : count.ToString(),
            IsGroup = name.Length > 0,
            CanFold = here.Count + children.Count > 0,
            IsFolded = isFolded,
            IsMine = here.Any(m => m.IsMe),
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
            Member = m, Row = row, CanMove = CanMove(m), Choices = GetChoices(m), Indent = new Thickness(level * 22 + 26, 0, 0, 0)
        }));
        rows.AddRange(inside);
        return count;
    }
}
