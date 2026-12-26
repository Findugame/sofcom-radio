using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.Sofcom;

/// <summary>
///     Where each channel sits in the organisation chart. Channels are numbered from 1.
///     The place is saved with the channels, so everyone sees the same chart.
/// </summary>
public static class SofcomTree
{
    public const int Top = 0;
    public const int Aside = -1;

    private static readonly string[] CommandNames = { "SUNRAY", "COMMAND", "COMMANDEMENT", "HQ", "CO" };
    private static readonly string[] SquadNames = { "SQUAD", "ESCOUADE" };
    private static readonly string[] AsideNames = { "GENERAL", "GÉNÉRAL", "GARDE", "GUARD", "LIBRE" };

    /// <summary>Used channels under a parent, in display order.</summary>
    public static List<int> Children(SofcomProfile profile, int parent)
    {
        return Enumerable.Range(1, profile.Channels.Count)
            .Where(n => IsUsed(profile, n) && ParentOf(profile, n) == parent)
            .OrderBy(n => profile.Channels[n - 1].Rank).ThenBy(n => n).ToList();
    }

    /// <summary>The parent to draw a channel under. Anything impossible in the file ends up aside.</summary>
    public static int ParentOf(SofcomProfile profile, int channel)
    {
        var parent = profile.Channels[channel - 1].Parent ?? Aside;
        if (parent == Top) return Top;
        if (parent < 0 || parent > profile.Channels.Count || !IsUsed(profile, parent)) return Aside;

        // a loop, or a branch hanging from a channel that is itself aside
        var seen = new HashSet<int> { channel };
        for (var n = parent; n != Top; n = profile.Channels[n - 1].Parent ?? Aside)
            if (n < 1 || n > profile.Channels.Count || !IsUsed(profile, n) || !seen.Add(n))
                return Aside;

        return parent;
    }

    public static bool IsUnder(SofcomProfile profile, int channel, int ancestor)
    {
        for (var n = channel; n > 0; n = ParentOf(profile, n))
            if (n == ancestor)
                return true;

        return false;
    }

    /// <summary>The channel of a group, or 0. A channel that is aside is not a group.</summary>
    public static int Find(SofcomProfile profile, string place)
    {
        if (string.IsNullOrWhiteSpace(place)) return 0;
        return Enumerable.Range(1, profile.Channels.Count).FirstOrDefault(n =>
            IsUsed(profile, n) && ParentOf(profile, n) != Aside && IsNamed(profile, n, place.Trim()));
    }

    // ---- who leads what, in the squad table ----

    /// <summary>The channel above the squads: everything under it is at least two levels deep.</summary>
    public static bool IsCommand(SofcomProfile table, int channel)
    {
        return channel > 0 && ParentOf(table, channel) == Top &&
               Children(table, channel).Any(c => Children(table, c).Count > 0);
    }

    /// <summary>The channels of the squads: under the command, with people under them.</summary>
    public static List<int> Squads(SofcomProfile table)
    {
        return Children(table, Top).Where(n => IsCommand(table, n)).SelectMany(n => Children(table, n))
            .Where(n => Children(table, n).Count > 0).ToList();
    }

    /// <summary>Everyone in the command or in the channel of a squad leads it.</summary>
    public static bool IsLeader(SofcomProfile table, string place)
    {
        var channel = Find(table, place);
        return channel != 0 && (ParentOf(table, channel) == Top || Squads(table).Contains(channel));
    }

    /// <summary>The branch just under the command somebody is in, 0 in the command itself.</summary>
    public static int SquadOf(SofcomProfile table, string place)
    {
        var channel = Find(table, place);
        if (channel == 0 || IsCommand(table, channel)) return 0;
        while (ParentOf(table, channel) > 0 && !IsCommand(table, ParentOf(table, channel)))
            channel = ParentOf(table, channel);
        return channel;
    }

    /// <summary>
    ///     What somebody listens to at first, as bits. Everyone hears his group and the ones above it, up to his squad.
    ///     The leaders also share the channel of the command, and the one for the outside. The command hears the squads.
    /// </summary>
    public static int ListensTo(SofcomProfile table, SofcomPost post)
    {
        var place = Find(table, post.Place);
        if (place == 0) return ToMask(Children(table, Aside));

        var heard = new List<int>();
        for (var n = place; n > 0; n = ParentOf(table, n))
            if (n == place || !IsCommand(table, n)) heard.Add(n);

        if (IsBoss(table, post))
            heard.AddRange(Children(table, Top).Where(n => IsCommand(table, n)).Concat(Children(table, Aside)));
        if (IsCommand(table, place)) heard.AddRange(Children(table, place));

        // SRS has ten radios
        return ToMask(heard.Distinct().Take(SofcomTalk.ChannelCount));
    }

    private static int ToMask(IEnumerable<int> channels)
    {
        return channels.Aggregate(0, (bits, n) => bits | (1 << n));
    }

    /// <summary>The team somebody can lead: "RED" from "RED 1". Empty in the command and in the channel of a squad.</summary>
    public static string TeamOf(SofcomProfile table, string place)
    {
        var channel = Find(table, place);
        if (channel == 0 || IsLeader(table, place)) return "";

        while (ParentOf(table, channel) > 0 &&
               !IsLeader(table, table.Channels[ParentOf(table, channel) - 1].Name))
            channel = ParentOf(table, channel);
        return table.Channels[channel - 1].Name;
    }

    /// <summary>What the leader of a team is called: RED LEAD. It follows the name of the team.</summary>
    public static string Title(string team) => team.Length == 0 ? "" : $"{team} LEAD";

    /// <summary>Without the groups that do not exist, and without a team that is not the one of the group.</summary>
    public static SofcomPost Clean(SofcomProfile table, SofcomPost post)
    {
        var channel = Find(table, post.Place);
        if (channel == 0) return SofcomPost.None;
        var team = TeamOf(table, post.Place);
        return new SofcomPost(table.Channels[channel - 1].Name,
            team.Equals(post.Leads, StringComparison.OrdinalIgnoreCase) ? team : "");
    }

    /// <summary>The same post after the table changed: a group that got another name keeps its people.</summary>
    public static SofcomPost Follow(SofcomProfile before, SofcomProfile after, SofcomPost post)
    {
        return Clean(after, new SofcomPost(Rename(post.Place), Rename(post.Leads)));

        string Rename(string name)
        {
            var channel = Find(before, name);
            return channel == 0 || channel > after.Channels.Count ? "" : after.Channels[channel - 1].Name;
        }
    }

    /// <summary>A leader: the command, a squad channel, or the leader of a team.</summary>
    public static bool IsBoss(SofcomProfile table, SofcomPost post)
    {
        post = Clean(table, post);
        return post.Leads.Length > 0 || IsLeader(table, post.Place);
    }

    /// <summary>The command moves everyone. The other leaders only move people without a group, or of their squad.</summary>
    public static bool CanAssign(SofcomProfile table, SofcomPost boss, SofcomPost from, SofcomPost to)
    {
        if (!IsBoss(table, boss)) return false;
        if (IsCommand(table, Find(table, boss.Place))) return true;

        var squad = SquadOf(table, boss.Place);
        return IsMine(from.Place) && IsMine(to.Place);

        bool IsMine(string place)
        {
            return Find(table, place) == 0 || SquadOf(table, place) == squad;
        }
    }

    /// <param name="next">place just before this channel, or at the end when null</param>
    /// <returns>false when a channel would end up under itself</returns>
    public static bool Move(SofcomProfile profile, int channel, int parent, int? next = null)
    {
        if (next == channel) return true;
        if (parent > 0 && IsUnder(profile, parent, channel)) return false;

        // nothing can hang from a channel that is aside: its branch moves up to where it was
        if (parent == Aside)
        {
            var oldParent = ParentOf(profile, channel);
            foreach (var child in Children(profile, channel)) profile.Channels[child - 1].Parent = oldParent;
        }

        var siblings = Children(profile, parent).Where(n => n != channel).ToList();
        var index = next == null ? -1 : siblings.IndexOf(next.Value);
        siblings.Insert(index < 0 ? siblings.Count : index, channel);

        profile.Channels[channel - 1].Parent = parent;
        for (var i = 0; i < siblings.Count; i++) profile.Channels[siblings[i] - 1].Rank = i;
        return true;
    }

    /// <summary>Lays out a profile that has no chart yet, from the names of its channels.</summary>
    public static void Guess(SofcomProfile profile)
    {
        if (profile.Channels.Any(c => c.Parent != null)) return;

        var used = Enumerable.Range(1, profile.Channels.Count).Where(n => IsUsed(profile, n)).ToList();
        var aside = used.Where(n => IsNamed(profile, n, AsideNames)).ToList();
        var placed = used.Except(aside).ToList();
        if (placed.Count == 0) return;

        var command = placed.FirstOrDefault(n => IsNamed(profile, n, CommandNames));
        var squad = placed.FirstOrDefault(n => IsNamed(profile, n, SquadNames));
        var root = command != 0 ? command : squad != 0 ? squad : Top;

        foreach (var n in used)
        {
            var channel = profile.Channels[n - 1];
            channel.Rank = n;

            // "RED 1" goes under "RED"
            var group = Regex.Match(channel.Name, @"^(.+?)\s*\d+$");
            var leader = group.Success
                ? placed.FirstOrDefault(p => p != n && IsNamed(profile, p, group.Groups[1].Value))
                : 0;

            if (aside.Contains(n)) channel.Parent = Aside;
            else if (n == root) channel.Parent = Top;
            else if (leader != 0) channel.Parent = leader;
            else if (n == squad || squad == 0) channel.Parent = root;
            else channel.Parent = squad;
        }
    }

    private static bool IsUsed(SofcomProfile profile, int channel)
    {
        var c = profile.Channels[channel - 1];
        // a group of the squad table exists before it has a frequency
        return profile.IsTable ? c.Name.Length > 0 : c.Frequency != 0;
    }

    private static bool IsNamed(SofcomProfile profile, int channel, params string[] names)
    {
        return names.Contains(profile.Channels[channel - 1].Name.Trim(), StringComparer.OrdinalIgnoreCase);
    }
}
