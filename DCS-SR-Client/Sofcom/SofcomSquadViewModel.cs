using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Helpers;
using Microsoft.Win32;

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

    /// <summary>I have no group yet: the button to take this one does not wait for the mouse.</summary>
    public bool IsOffered { get; init; }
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
    public string LeadsText => SofcomTree.Title(Member.Post.Leads);
    public bool IsLeader => Member.Post.Leads.Length > 0;

    /// <summary>The team this player would lead from his group.</summary>
    public string Team { get; init; } = "";
    public string LeaderButtonText => IsLeader ? "Retirer" : SofcomTree.Title(Team);
    public bool CanBeLeader { get; init; }
    public ICommand LeaderCommand { get; init; }
    public string Help => Member.IsSofcom ? null : "Il est sur SRS : il règle ses canaux lui-même.";
    public bool IsTalking { get; set; }
}

/// <summary>The squad tab: the channels as a list, with the players in their group.</summary>
public class SofcomSquadViewModel : PropertyChangedBaseClass
{
    private readonly HashSet<string> _folded = new();
    private readonly SofcomViewModel _parent;
    private string _drawn;
    private bool _hasDeclined;
    private string _inviter;
    private string _successor; // who takes my team, until his radio says so
    private List<SofcomMember> _members = new();
    private int _tick;

    private readonly Dictionary<string, DateTime> _lateSince = new();
    private SofcomOrbat _orbat;
    private List<SofcomOrbat.Seat> _seatsLeft = new();

    public SofcomSquadViewModel(SofcomViewModel parent)
    {
        _parent = parent;
        LeaveCommand = new DelegateCommand(() => PlaceMe(""));
        DeclineCommand = new DelegateCommand(Decline);
        OpenOrbatCommand = new DelegateCommand(OpenOrbat);
        SofcomSquad.Instance.MyPostChanged += OnMyPostChanged;
        SofcomTable.Instance.Changed += OnTableChanged;
    }

    /// <summary>SofcomSquadRow and SofcomSquadPerson, in display order.</summary>
    public List<object> Rows { get; private set; } = new();

    /// <summary>In the squad mode, without a group yet.</summary>
    public List<SofcomSquadPerson> Unplaced { get; private set; } = new();

    /// <summary>In the free mode, or on the original SRS: not part of the squad.</summary>
    public List<SofcomSquadPerson> Free { get; private set; } = new();

    public bool HasFree => Free.Count > 0;
    public bool HasUnplaced => Unplaced.Count > 0;
    public string MyPlaceText { get; private set; } = "Aucune";
    public string MyLeadsText { get; private set; } = "";
    public bool IsLeading => MyLeadsText.Length > 0;
    public string MyChannelsText { get; private set; } = "";
    public string RightsText { get; private set; } = "";
    public bool HasPlace { get; private set; }
    public bool IsTargetOutside { get; set; }
    public ICommand LeaveCommand { get; }

    /// <summary>A leader is in the squad mode and I am not. Empty when there is nothing to say.</summary>
    public string InviteText { get; private set; } = "";

    public bool HasInvite => InviteText.Length > 0;
    public ICommand DeclineCommand { get; }

    public ICommand OpenOrbatCommand { get; }

    /// <summary>What is left to do with the squads prepared on the website. Empty without a file.</summary>
    public string OrbatText { get; private set; } = "";

    public bool HasOrbat => OrbatText.Length > 0;
    public bool HasNoOrbat => !HasOrbat;

    private static SofcomProfile Profile => SofcomTable.Instance.Current;
    private static SofcomSquad Squad => SofcomSquad.Instance;

    public void OnConnected()
    {
        // the file of another operation
        _orbat = null;
        OrbatText = "";

        var settings = _parent.Settings;
        var isRecent = DateTime.UtcNow - settings.PlaceTime < TimeSpan.FromHours(6);
        if (Squad.MyPost.Place.Length == 0 && isRecent && !string.IsNullOrEmpty(settings.Place))
            Squad.Restore(Profile, new SofcomPost(settings.Place, settings.Leads ?? ""));

        // the channels of another evening are not the ones of tonight
        if (Squad.MyPost.Place.Length == 0 || settings.SquadOn == 0)
        {
            settings.SquadOn = SofcomTree.ListensTo(Profile, Squad.MyPost);
            settings.SquadTalksOn = 0;
        }

        SofcomProfiles.Instance.FollowTable(Profile, Profile);
        FoldOthers();
        _hasDeclined = false;
        _tick = 0;
        Refresh();
    }

    /// <summary>The mode changed: the list must not wait.</summary>
    public void Reload()
    {
        _tick = 0;
        if (_parent.IsOnline) Refresh();
    }

    public void Refresh()
    {
        // three times a second is enough for the groups, the voices are followed at every call
        if (_tick++ % 3 == 0)
        {
            var me = _parent.Srs.ClientState.ShortGUID;
            var others = GetOthers();
            var notes = others.Select(o => (o.Guid, Note: SofcomSquad.Read(o.Unit))).Where(o => o.Note != null).ToList();
            foreach (var table in notes.Select(o => o.Note.Table).Where(t => t != null)) SofcomTable.Instance.Receive(table);
            Squad.ShareTable(me, notes);
            _members = Squad.Follow(Profile, me, _parent.Callsign, others);
            FollowSuccessor();
            FollowInvite();
            FollowOrbat();
            Draw();
        }

        var channels = _parent.Live.Channels;
        var talking = channels.Where(c => c.IsReceiving).Select(c => c.Status).ToHashSet();
        var isMicOpen = channels.Any(c => c.IsTransmitting);
        foreach (var person in Rows.OfType<SofcomSquadPerson>().Concat(Unplaced).Concat(Free))
            person.IsTalking = person.IsMe ? isMicOpen : talking.Contains(person.Member.Name);
    }

    public List<(string Guid, string Name, string Unit)> GetOthers()
    {
        var me = _parent.Srs.ClientState.ShortGUID;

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

    /// <summary>Makes a player the leader of his team, or not any more. The one before him gives his place.</summary>
    private void ToggleLeader(SofcomMember member)
    {
        var team = member.Post.Leads.Length > 0 ? "" : SofcomTree.TeamOf(Profile, member.Post.Place);

        if (SofcomTree.IsBoss(Profile, Squad.MyPost))
            foreach (var old in _members.Where(m => m != member && team.Length > 0 && m.Post.Leads == team).ToList())
            {
                // I stay the leader until he has the order, or I would no longer be allowed to give it
                if (old.IsMe) _successor = member.Guid;
                else Assign(old, old.Post with { Leads = "" });
            }

        Assign(member, member.Post with { Leads = team });
    }

    // ---- the squads prepared on the website ----

    private void OpenOrbat()
    {
        var dialog = new OpenFileDialog { Filter = "ORBAT du site (*.json)|*.json", Title = "Ouvrir un ORBAT" };
        if (dialog.ShowDialog() != true) return;

        try
        {
            var orbat = SofcomOrbat.Load(dialog.FileName);
            StartOrbat(orbat, ConfirmChart(orbat));
        }
        catch (Exception ex) when (ex is FormatException or IOException or UnauthorizedAccessException)
        {
            _parent.ShowNotice(ex is FormatException ? ex.Message : "Impossible de lire ce fichier.");
        }
    }

    /// <summary>The frequency of a group that goes away is lost for everyone: that is asked first.</summary>
    private static bool ConfirmChart(SofcomOrbat orbat)
    {
        var table = SofcomTable.Instance.CanEdit ? orbat.Apply(Profile) : null;
        if (table == null) return true;

        var lost = Profile.Channels.Where(c => c.Name.Length > 0 && c.Frequency != 0 &&
                                               table.Channels.All(t => t.Name != c.Name)).Select(c => c.Name).ToList();
        return lost.Count == 0 || MessageBox.Show(
            "Ces groupes ne sont pas dans l'ORBAT. Ils seront enlevés de l'organigramme pour tout le monde, avec leur fréquence :\n\n" +
            string.Join(", ", lost) + "\n\nSi tu réponds Non, l'organigramme ne change pas et les gens sont placés quand même.",
            "Changer l'organigramme ?", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
    }

    /// <summary>Changes the chart when I may, then places everyone, also those who connect later.</summary>
    /// <exception cref="FormatException">there are too many groups</exception>
    public void StartOrbat(SofcomOrbat orbat, bool changeChart)
    {
        if (_parent.Tree.IsEditing)
        {
            _parent.ShowNotice("Termine ou annule d'abord ta modification.");
            return;
        }

        if (changeChart && SofcomTable.Instance.CanEdit && orbat.Apply(Profile) is { } table)
            SofcomTable.Instance.Publish(table);

        _orbat = orbat;
        _seatsLeft = orbat.Seats.ToList();
        _lateSince.Clear();
        SeatMe();
        Reload();
    }

    /// <summary>First, because my place says who I can move. But whoever commands does not lose that by opening the file.</summary>
    private void SeatMe()
    {
        var me = _members.FirstOrDefault(m => m.IsMe);
        var seat = me == null ? null : SofcomOrbat.Find(_seatsLeft, me.Name);
        if (seat == null || SofcomTree.Find(Profile, seat.Place) == 0) return;

        _seatsLeft.Remove(seat);
        var isCommand = SofcomTree.IsCommand(Profile, SofcomTree.Find(Profile, Squad.MyPost.Place));
        if (!isCommand) Squad.Assign(Profile, me, new SofcomPost(seat.Place, seat.Leads), 0);
        else if (SofcomTree.Find(Profile, seat.Place) != SofcomTree.Find(Profile, Squad.MyPost.Place))
            _parent.ShowNotice($"Tu restes dans {Squad.MyPost.Place} pour placer les autres. Ta place est dans {seat.Place}.");
    }

    private void FollowOrbat()
    {
        if (_orbat == null || !_parent.IsSquadMode) return;

        var isBoss = SofcomTree.IsBoss(Profile, Squad.MyPost);
        var seated = new HashSet<string>();
        foreach (var member in _members.Where(m => !m.IsMe && (m.IsActive || !m.IsSofcom)).ToList())
        {
            var seat = SofcomOrbat.Find(_seatsLeft, member.Name);
            if (seat == null || SofcomTree.Find(Profile, seat.Place) == 0) continue;

            var post = SofcomTree.Clean(Profile, new SofcomPost(seat.Place, seat.Leads));
            if (member.Post != post && (!isBoss || !HasMyTable(member) || !Seat(member, post, seated))) continue;
            _seatsLeft.Remove(seat);
            seated.Add(member.Guid);
        }

        OrbatText = GetOrbatText(isBoss);
    }

    /// <param name="seated">who already got his seat in this turn: the list still shows the old one</param>
    private bool Seat(SofcomMember member, SofcomPost post, HashSet<string> seated)
    {
        if (!Squad.Assign(Profile, member, post, GetVersion(member))) return false;

        // one leader for each team. I give mine away when his radio has the order, see FollowSuccessor
        foreach (var old in _members.Where(m => m.Guid != member.Guid && post.Leads.Length > 0 &&
                                                m.Post.Leads == post.Leads && !seated.Contains(m.Guid)))
            if (old.IsMe) _successor = member.Guid;
            else Squad.Assign(Profile, old, old.Post with { Leads = "" }, GetVersion(old));
        return true;
    }

    /// <summary>
    ///     A radio that does not know the group yet would put him nowhere. It gets the new chart in a second or two,
    ///     and one that never takes it is not waited for.
    /// </summary>
    private bool HasMyTable(SofcomMember member)
    {
        var note = SofcomSquad.Read(_parent.Srs.Clients.Clients.GetValueOrDefault(member.Guid)?.RadioInfo?.unit);
        if (note == null || note.TableId == SofcomTable.Instance.Id) return true;
        if (_lateSince.TryAdd(member.Guid, DateTime.UtcNow)) return false;
        return DateTime.UtcNow - _lateSince[member.Guid] > TimeSpan.FromSeconds(10);
    }

    private string GetOrbatText(bool isBoss)
    {
        var missing = _orbat.Groups.Where(g => SofcomTree.Find(Profile, g.Name) == 0).Select(g => g.Name).ToList();
        var silent = _orbat.Groups.Where(g => SofcomTree.Find(Profile, g.Name) is var n and > 0 &&
                                              Profile.Channels[n - 1] is { Frequency: 0, IsHidden: false })
            .Select(g => g.Name).ToList();
        var lines = new List<string> { _orbat.Name.Length == 0 ? "ORBAT ouvert" : $"ORBAT : {_orbat.Name}" };

        if (missing.Count > 0) lines.Add($"Pas dans l'organigramme : {Join(missing)}.");
        if (silent.Count > 0) lines.Add($"Sans fréquence : {Join(silent)}.");
        if (_seatsLeft.Count == 0)
        {
            lines.Add("Tout le monde est à sa place.");
        }
        else
        {
            if (!isBoss) lines.Add("Il faut être LEAD ou au commandement pour placer les autres.");
            lines.Add($"Pas encore placés : {Join(_seatsLeft.Select(s => s.Name).ToList())}.");
        }

        return string.Join("\n", lines);

        static string Join(List<string> names)
        {
            return string.Join(", ", names.Take(8)) + (names.Count > 8 ? $" et {names.Count - 8} de plus" : "");
        }
    }

    private void FollowInvite()
    {
        var leaders = _members.Where(m => !m.IsMe && m.IsActive && SofcomTree.IsBoss(Profile, m.Post)).ToList();

        // the next operation asks again
        if (leaders.Count == 0) _hasDeclined = false;

        // whoever is in the squad mode has answered, and going back to the free mode is a choice too
        if (_parent.IsSquadMode) _hasDeclined = true;

        if (leaders.Count == 0 || _hasDeclined)
        {
            InviteText = "";
            _inviter = null;
            return;
        }

        // the same name as long as he is there, so the text does not jump
        var leader = leaders.FirstOrDefault(m => m.Guid == _inviter) ?? leaders[0];
        _inviter = leader.Guid;
        InviteText = $"{leader.Name} a lancé le mode Escouade";
    }

    private void Decline()
    {
        _hasDeclined = true;
        InviteText = "";
    }

    private void FollowSuccessor()
    {
        if (_successor == null) return;
        var other = _parent.Srs.Clients.Clients.GetValueOrDefault(_successor);
        if (other != null && SofcomSquad.Read(other.RadioInfo?.unit)?.Post.Leads != Squad.MyPost.Leads) return;

        _successor = null;
        if (other != null) Squad.Assign(Profile, _members.First(m => m.IsMe), Squad.MyPost with { Leads = "" }, 0);
    }

    private void Assign(SofcomMember member, SofcomPost post)
    {
        if (!Squad.Assign(Profile, member, post, GetVersion(member))) ShowRights();

        _tick = 0;
        Refresh();
    }

    /// <summary>The version his radio last gave.</summary>
    private int GetVersion(SofcomMember member)
    {
        return SofcomSquad.Read(_parent.Srs.Clients.Clients.GetValueOrDefault(member.Guid)?.RadioInfo?.unit)?.Version ?? 0;
    }

    public void ShowRights()
    {
        _parent.ShowNotice(SofcomTree.IsBoss(Profile, Squad.MyPost)
            ? "Tu peux placer les gens de ton escouade, dans ton escouade."
            : "Tu peux déplacer ton nom. Pour les autres, il faut être LEAD.");
    }

    private void PlaceMe(string place)
    {
        var me = _members.FirstOrDefault(m => m.IsMe);
        if (me != null) Place(me, place);
    }

    private void OnMyPostChanged(SofcomPost before, string by)
    {
        var post = Squad.MyPost;
        var hasMoved = post.Place != before.Place;
        var channel = SofcomTree.Find(Profile, post.Place);

        // the group picks what is heard. A new title alone does not change where the voice goes
        var isOn = SofcomTree.ListensTo(Profile, post);
        var talksOn = hasMoved ? (channel == 0 ? 0 : 1 << channel) : _parent.Live.ArmedMask;
        _parent.Live.Set(isOn, talksOn);
        if (hasMoved) FoldOthers();
        if (hasMoved && channel != 0) _parent.Tree.Selected = _parent.Live.Channels[channel - 1];

        _parent.Settings.SquadOn = isOn;
        _parent.Settings.SquadTalksOn = talksOn;
        _parent.Settings.Place = post.Place;
        _parent.Settings.Leads = post.Leads;
        _parent.Settings.PlaceTime = DateTime.UtcNow;
        _parent.SaveSoon();

        if (by.Length == 0) return;
        if (hasMoved)
            _parent.ShowNotice(channel == 0 ? $"{by} t'a retiré de ton groupe." : $"{by} t'a mis dans {post.Place}.");
        else if (post.Leads != before.Leads)
            _parent.ShowNotice(post.Leads.Length == 0
                ? $"{by} a nommé un autre {SofcomTree.Title(before.Leads)}."
                : $"{by} t'a nommé {SofcomTree.Title(post.Leads)}.");
    }

    private void OnTableChanged(SofcomProfile before)
    {
        Squad.OnTableChanged(before, Profile);
        _parent.Settings.Place = Squad.MyPost.Place;
        _parent.Settings.Leads = Squad.MyPost.Leads;
        _parent.Live.Reload();
        if (before.Channels.Any(c => c.IsHidden) && !SofcomTable.Instance.IsLocked) ListenAgain();
        SofcomProfiles.Instance.FollowTable(before, Profile);
        _parent.Tree.OnTableChanged();
        _parent.Options.ReloadCode();
        FoldOthers();
        _drawn = null;
        if (_members.Count > 0) Draw();
        if (_parent.IsSquadMode) _parent.ShowNotice("L'organigramme a été mis à jour.");
    }

    /// <summary>The frequencies are there at last: the channels of my group that were hidden go on.</summary>
    private void ListenAgain()
    {
        var channel = SofcomTree.Find(Profile, Squad.MyPost.Place);
        _parent.Settings.SquadOn = SofcomTree.ListensTo(Profile, Squad.MyPost);
        _parent.Settings.SquadTalksOn = channel == 0 ? 0 : 1 << channel;
        _parent.Live.Set(_parent.Settings.SquadOn, _parent.Settings.SquadTalksOn);
        _parent.SaveSoon();
    }

    /// <summary>With several squads, only mine is open. The command sees them all.</summary>
    private void FoldOthers()
    {
        _folded.Clear();
        var mine = SofcomTree.SquadOf(Profile, Squad.MyPost.Place);
        if (mine == 0) return;
        foreach (var squad in SofcomTree.Squads(Profile).Where(n => n != mine))
            _folded.Add(Profile.Channels[squad - 1].Name);
    }

    private static bool CanMove(SofcomMember member)
    {
        return member.IsMe || SofcomTree.CanAssign(Profile, Squad.MyPost, member.Post, member.Post);
    }

    private void Draw()
    {
        // the list is only built again when something in it changed, or the mouse would lose its place
        var key = string.Join("|", _members) + "#" + string.Join("|", _folded) + "#" +
                  string.Join("|", Profile.Channels.Select(c => $"{c.Name},{c.Parent},{c.Rank}"));
        if (key == _drawn) return;
        _drawn = key;
        if (_members.Count == 0) return;

        var rows = new List<object>();

        foreach (var channel in SofcomTree.Children(Profile, SofcomTree.Top)) AddGroup(rows, channel, 0);
        foreach (var channel in SofcomTree.Children(Profile, SofcomTree.Aside))
            rows.Add(new SofcomSquadRow { Channel = _parent.Live.Channels[channel - 1], CountText = "" });

        Rows = rows;
        Unplaced = _members.Where(m => m.Post.Place.Length == 0 && m.IsActive)
            .Select(m => new SofcomSquadPerson { Member = m, CanMove = CanMove(m) }).ToList();
        Free = _members.Where(m => m.Post.Place.Length == 0 && !m.IsActive)
            .Select(m => new SofcomSquadPerson { Member = m, CanMove = !m.IsSofcom && CanMove(m) }).ToList();

        var mine = _members.First(m => m.IsMe).Post;
        HasPlace = mine.Place.Length > 0;
        MyPlaceText = HasPlace ? mine.Place : "Aucune";
        MyLeadsText = SofcomTree.Title(mine.Leads);
        MyChannelsText = HasPlace
            ? "Ta place choisit ce que tu écoutes. Clique sur un casque pour écouter ou couper un canal."
            : "Clique sur « M'y mettre » à côté d'un groupe, ou glisse ton nom dessus. Tu écouteras les canaux de ce groupe.";
        var squad = SofcomTree.SquadOf(Profile, mine.Place);
        RightsText = !SofcomTree.IsBoss(Profile, mine) ? "Tu peux te placer toi-même où tu veux, et te nommer LEAD. Pour déplacer quelqu'un d'autre, il faut être LEAD."
            : squad == 0 ? "Tu peux placer tout le monde et nommer les LEAD."
            : $"Tu peux placer les gens de {Profile.Channels[squad - 1].Name} et nommer les LEAD.";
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
            Channel = _parent.Live.Channels[channel - 1],
            Indent = new Thickness(level * 22, 0, 0, 0),
            CountText = count == 0 ? "" : count.ToString(),
            IsGroup = name.Length > 0,
            CanFold = here.Count + children.Count > 0,
            IsFolded = isFolded,
            IsMine = here.Any(m => m.IsMe),
            IsOffered = name.Length > 0 && _members.Any(m => m.IsMe && m.IsActive && m.Post.Place.Length == 0),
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
            Member = m, Row = row, CanMove = CanMove(m), Team = SofcomTree.TeamOf(Profile, name), Indent = new Thickness(level * 22 + 26, 0, 0, 0),
            // a radio on the original SRS cannot follow, the title would mean nothing
            CanBeLeader = CanMove(m) && m.IsSofcom && SofcomTree.TeamOf(Profile, name).Length > 0,
            LeaderCommand = new DelegateCommand(() => ToggleLeader(m))
        }));
        rows.AddRange(inside);
        return count;
    }
}
