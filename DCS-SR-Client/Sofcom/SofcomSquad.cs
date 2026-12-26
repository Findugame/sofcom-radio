using System;
using System.Collections.Generic;
using System.Linq;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.Sofcom;

/// <summary>
///     Where a player is, and what he leads if he is a leader. Both are names of channels, "" for none.
///     A leader stays with his men: he is in "RED 1" and leads "RED".
/// </summary>
public record SofcomPost(string Place, string Leads)
{
    public static readonly SofcomPost None = new("", "");
}

/// <summary>Somebody on the server.</summary>
/// <param name="IsSofcom">false for a player on the original SRS, whose radio does not follow the groups</param>
/// <param name="IsActive">false in the free mode, where nobody has a group</param>
public record SofcomMember(string Guid, string Name, SofcomPost Post, bool IsMe, bool IsSofcom,
    bool IsActive);

/// <summary>What another radio says about itself.</summary>
public record SofcomNote(int Version, SofcomPost Post, bool IsActive,
    IReadOnlyDictionary<string, SofcomOrder> Orders);

public record SofcomOrder(int Version, SofcomPost Post);

/// <summary>
///     Who is in which group. The SRS server repeats the "unit" text of every radio to all the others without
///     changing it, so each radio writes its own post there, and a leader adds the players he wants to move.
///     A moved radio takes its new post and says so with the same version number, which ends the order.
/// </summary>
public class SofcomSquad
{
    private const string Header = "EAM;S1;";
    private const int MaxOrders = 100;

    private readonly Dictionary<string, SofcomOrder> _orders = new();
    private volatile string _announcement = "EAM";
    private bool _isActive;
    private int _version;

    private SofcomSquad()
    {
        Announce();
    }

    public static SofcomSquad Instance { get; } = new();

    /// <summary>Read by the SRS loop, on its own thread.</summary>
    public string Announcement => _announcement;

    public SofcomPost MyPost { get; private set; } = SofcomPost.None;

    public void SetActive(bool isActive)
    {
        _isActive = isActive;
        if (!isActive) _orders.Clear();
        Announce();
    }

    /// <summary>My post changed: the old one, and who did it, "" when it was me.</summary>
    public event Action<SofcomPost, string> MyPostChanged;

    /// <summary>Anyone can move himself, a leader can also move the others.</summary>
    /// <param name="knownVersion">the version his radio last gave</param>
    public bool Assign(SofcomProfile profile, SofcomMember member, SofcomPost post, int knownVersion)
    {
        post = SofcomTree.Clean(profile, post);

        if (member.IsMe)
        {
            SetMyPost(profile, post, _version + 1, "");
            return true;
        }

        if (!SofcomTree.IsBoss(profile, MyPost)) return false;

        if (_orders.TryGetValue(member.Guid, out var order)) knownVersion = Math.Max(order.Version, knownVersion);
        _orders[member.Guid] = new SofcomOrder(knownVersion + 1, post);
        Announce();
        return true;
    }

    /// <summary>After a crash or a new start, in the middle of an operation.</summary>
    public void Restore(SofcomProfile profile, SofcomPost post)
    {
        // the listening choices of last time are still there, so nobody is told
        _version++;
        MyPost = SofcomTree.Clean(profile, post);
        Announce();
    }

    /// <summary>Forgets the orders of the last connection.</summary>
    public void Leave()
    {
        _orders.Clear();
        Announce();
    }

    /// <summary>Obeys the leaders, and tells where everyone is.</summary>
    public List<SofcomMember> Follow(SofcomProfile profile, string myGuid, string myName,
        IReadOnlyCollection<(string Guid, string Name, string Unit)> others)
    {
        var notes = others.Select(o => (o.Guid, o.Name, Note: Read(o.Unit))).ToList();
        var leaders = notes.Where(o => o.Note is { IsActive: true } && SofcomTree.IsBoss(profile, o.Note.Post)).ToList();

        // two leaders at the same moment: every radio must pick the same one
        var forMe = leaders.Where(l => l.Note.Orders.ContainsKey(myGuid))
            .Select(l => (l.Name, l.Guid, Order: l.Note.Orders[myGuid]))
            .OrderByDescending(o => o.Order.Version).ThenBy(o => o.Guid, StringComparer.Ordinal).FirstOrDefault();

        if (_isActive && forMe.Order != null && forMe.Order.Version > _version && forMe.Order.Version <= _version + 1000)
            SetMyPost(profile, SofcomTree.Clean(profile, forMe.Order.Post), forMe.Order.Version, forMe.Name);

        CleanOrders(profile, notes);

        var mine = _isActive ? SofcomTree.Clean(profile, MyPost) : SofcomPost.None;
        var members = new List<SofcomMember> { new(myGuid, myName, mine, true, true, _isActive) };
        foreach (var (guid, name, note) in notes)
        {
            // his radio remembers his group in the free mode, but he is not in it any more
            var post = note is { IsActive: true } ? note.Post : SofcomPost.None;

            // shown at once where I put him, or where a leader put a player on the original SRS
            if (note is not { IsActive: false } && _orders.TryGetValue(guid, out var order))
                post = order.Post;
            else if (note == null)
                post = leaders.Where(l => l.Note.Orders.ContainsKey(guid))
                    .Select(l => (l.Guid, Order: l.Note.Orders[guid]))
                    .OrderByDescending(o => o.Order.Version).ThenBy(o => o.Guid, StringComparer.Ordinal)
                    .Select(o => o.Order.Post).FirstOrDefault() ?? SofcomPost.None;

            members.Add(new SofcomMember(guid, name, SofcomTree.Clean(profile, post), false, note != null,
                note is { IsActive: true }));
        }

        return members;
    }

    private void CleanOrders(SofcomProfile profile, List<(string Guid, string Name, SofcomNote Note)> notes)
    {
        var changed = false;

        if (!_isActive || !SofcomTree.IsBoss(profile, MyPost))
        {
            changed = _orders.Count > 0;
            _orders.Clear();
        }
        else
        {
            foreach (var (guid, order) in _orders.ToList())
            {
                var index = notes.FindIndex(n => n.Guid == guid);
                if (index >= 0 && (notes[index].Note == null || notes[index].Note.Version < order.Version)) continue;
                _orders.Remove(guid);
                changed = true;
            }

            // a player on the original SRS has no memory: the leaders share theirs, so one of them can go away
            foreach (var guid in notes.Where(n => n.Note == null).Select(n => n.Guid))
            foreach (var other in notes.Where(n => n.Note is { IsActive: true } && SofcomTree.IsBoss(profile, n.Note.Post)))
            {
                if (!other.Note.Orders.TryGetValue(guid, out var theirs)) continue;
                if (_orders.TryGetValue(guid, out var mine) && mine.Version >= theirs.Version) continue;
                _orders[guid] = theirs;
                changed = true;
            }
        }

        if (changed) Announce();
    }

    private void SetMyPost(SofcomProfile profile, SofcomPost post, int version, string by)
    {
        var before = MyPost;
        _version = version;
        MyPost = post;
        if (!SofcomTree.IsBoss(profile, MyPost)) _orders.Clear();
        Announce();
        MyPostChanged?.Invoke(before, by);
    }

    // ---- the text: EAM;S1;version;group;leads;active;player=version=group=leads;player=version=group=leads ----

    private void Announce()
    {
        _announcement = Header + string.Join(";",
            new[] { _version.ToString(), Escape(MyPost.Place), Escape(MyPost.Leads), _isActive ? "1" : "0" }.Concat(_orders.Take(MaxOrders)
                .Select(o => $"{o.Key}={o.Value.Version}={Escape(o.Value.Post.Place)}={Escape(o.Value.Post.Leads)}")));
    }

    /// <returns>null for a radio that is not this one</returns>
    public static SofcomNote Read(string unit)
    {
        if (unit == null || !unit.StartsWith(Header, StringComparison.Ordinal) || unit.Length > 20000) return null;

        var parts = unit[Header.Length..].Split(';');
        if (parts.Length < 4 || !int.TryParse(parts[0], out var version) || version < 0) return null;

        var orders = new Dictionary<string, SofcomOrder>();
        foreach (var part in parts.Skip(4).Take(MaxOrders))
        {
            var order = part.Split('=');
            if (order.Length == 4 && int.TryParse(order[1], out var number) && number > 0)
                orders[order[0]] = new SofcomOrder(number, new SofcomPost(order[2], order[3]));
        }

        return new SofcomNote(version, new SofcomPost(parts[1], parts[2]), parts[3] == "1", orders);
    }

    private static string Escape(string text)
    {
        return text.Replace(';', ' ').Replace('=', ' ');
    }
}
