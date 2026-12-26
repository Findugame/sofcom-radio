using System;
using System.Collections.Generic;
using System.Linq;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.Sofcom;

/// <summary>Somebody on the server, and the group he is in.</summary>
/// <param name="Place">name of a channel, or "" when he has no group</param>
/// <param name="IsSofcom">false for a player on the original SRS, whose radio does not follow the groups</param>
public record SofcomMember(string Guid, string Name, string Place, bool IsMe, bool IsSofcom);

/// <summary>What another radio says about itself.</summary>
public record SofcomNote(int Version, string Place, IReadOnlyDictionary<string, (string Place, int Version)> Orders);

/// <summary>
///     Who is in which group. The SRS server repeats the "unit" text of every radio to all the others without
///     changing it, so each radio writes its own group there, and a leader adds the players he wants to move.
///     A moved radio takes its new group and says so with the same version number, which ends the order.
/// </summary>
public class SofcomSquad
{
    private const string Header = "EAM;S1;";
    private const int MaxOrders = 100;

    private readonly Dictionary<string, (string Place, int Version)> _orders = new();
    private volatile string _announcement = "EAM";
    private volatile int _open;
    private int _version;

    private SofcomSquad()
    {
        Announce();
    }

    public static SofcomSquad Instance { get; } = new();

    /// <summary>Read by the SRS loop, on its own thread.</summary>
    public string Announcement => _announcement;

    public string MyPlace { get; private set; } = "";

    /// <summary>My group changed. The text says who did it, "" when it was me.</summary>
    public event Action<string> MyPlaceChanged;

    /// <summary>Without a group every channel is open, like before.</summary>
    public bool IsOpen(int channel)
    {
        return _open == 0 || (_open & (1 << channel)) != 0;
    }

    public int Filter(int mask)
    {
        return _open == 0 ? mask : mask & _open;
    }

    /// <summary>The channels changed. A group that no longer exists closes nothing.</summary>
    /// <returns>true when other channels are open than before</returns>
    public bool Reload(SofcomProfile profile)
    {
        var before = _open;
        _open = SofcomTree.ChannelsFor(profile, SofcomTree.Find(profile, MyPlace));
        return before != _open;
    }

    /// <summary>Puts a player in a group. Anyone can move himself, only a leader can move the others.</summary>
    public bool Place(SofcomProfile profile, SofcomMember member, string place, int knownVersion)
    {
        if (member.IsMe)
        {
            SetMyPlace(profile, place, _version + 1, "");
            return true;
        }

        if (!SofcomTree.IsLeader(profile, MyPlace)) return false;

        var version = _orders.TryGetValue(member.Guid, out var order) ? Math.Max(order.Version, knownVersion) : knownVersion;
        _orders[member.Guid] = (Clean(place), version + 1);
        Announce();
        return true;
    }

    /// <summary>After a crash or a new start, in the middle of an operation.</summary>
    public void Restore(SofcomProfile profile, string place)
    {
        SetMyPlace(profile, place, _version + 1, "");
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
        var leaders = notes.Where(o => o.Note != null && SofcomTree.IsLeader(profile, o.Note.Place)).ToList();

        // two leaders at the same moment: every radio must pick the same one
        var forMe = leaders.Where(l => l.Note.Orders.ContainsKey(myGuid))
            .Select(l => (l.Name, l.Guid, Order: l.Note.Orders[myGuid]))
            .OrderByDescending(o => o.Order.Version).ThenBy(o => o.Guid, StringComparer.Ordinal).FirstOrDefault();

        if (forMe.Guid != null && forMe.Order.Version > _version && forMe.Order.Version <= _version + 1000)
            SetMyPlace(profile, forMe.Order.Place, forMe.Order.Version, forMe.Name);

        CleanOrders(profile, notes);

        var members = new List<SofcomMember> { new(myGuid, myName, Known(profile, MyPlace), true, true) };
        foreach (var (guid, name, note) in notes)
        {
            var place = note?.Place ?? "";

            // shown at once where I put him, or where a leader put a player on the original SRS
            if (_orders.TryGetValue(guid, out var order)) place = order.Place;
            else if (note == null)
                place = leaders.Where(l => l.Note.Orders.ContainsKey(guid)).Select(l => (l.Guid, Order: l.Note.Orders[guid]))
                    .OrderByDescending(o => o.Order.Version).ThenBy(o => o.Guid, StringComparer.Ordinal)
                    .Select(o => o.Order.Place).FirstOrDefault() ?? "";

            members.Add(new SofcomMember(guid, name, Known(profile, place), false, note != null));
        }

        return members;
    }

    private void CleanOrders(SofcomProfile profile, List<(string Guid, string Name, SofcomNote Note)> notes)
    {
        var changed = false;

        if (!SofcomTree.IsLeader(profile, MyPlace))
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
            foreach (var other in notes.Where(n => n.Note != null && SofcomTree.IsLeader(profile, n.Note.Place)))
            {
                if (!other.Note.Orders.TryGetValue(guid, out var theirs)) continue;
                if (_orders.TryGetValue(guid, out var mine) && mine.Version >= theirs.Version) continue;
                _orders[guid] = theirs;
                changed = true;
            }
        }

        if (changed) Announce();
    }

    private void SetMyPlace(SofcomProfile profile, string place, int version, string by)
    {
        _version = version;
        MyPlace = Known(profile, place);
        Reload(profile);
        if (!SofcomTree.IsLeader(profile, MyPlace)) _orders.Clear();
        Announce();
        MyPlaceChanged?.Invoke(by);
    }

    private static string Known(SofcomProfile profile, string place)
    {
        var channel = SofcomTree.Find(profile, place);
        return channel == 0 ? "" : profile.Channels[channel - 1].Name;
    }

    // ---- the text: EAM;S1;version;group;player=version=group;player=version=group ----

    private void Announce()
    {
        _announcement = Header + string.Join(";", new[] { _version.ToString(), Clean(MyPlace) }.Concat(
            _orders.Take(MaxOrders).Select(o => $"{o.Key}={o.Value.Version}={o.Value.Place}")));
    }

    /// <returns>null for a radio that is not this one</returns>
    public static SofcomNote Read(string unit)
    {
        if (unit == null || !unit.StartsWith(Header, StringComparison.Ordinal) || unit.Length > 20000) return null;

        var parts = unit[Header.Length..].Split(';');
        if (parts.Length < 2 || !int.TryParse(parts[0], out var version) || version < 0) return null;

        var orders = new Dictionary<string, (string, int)>();
        foreach (var part in parts.Skip(2).Take(MaxOrders))
        {
            var order = part.Split('=');
            if (order.Length == 3 && int.TryParse(order[1], out var number) && number > 0)
                orders[order[0]] = (order[2], number);
        }

        return new SofcomNote(version, parts[1], orders);
    }

    private static string Clean(string text)
    {
        return (text ?? "").Replace(';', ' ').Replace('=', ' ');
    }
}
