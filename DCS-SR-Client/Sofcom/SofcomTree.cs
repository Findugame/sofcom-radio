using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.Sofcom;

/// <summary>
///     Where each channel sits in the organisation chart. Channels are numbered from 1 to 10.
///     The place is saved in the profile, so everyone who imports it sees the same chart.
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

    /// <summary>The top of the chart, and the squad just under the command.</summary>
    public static bool IsLeader(SofcomProfile profile, string place)
    {
        var channel = Find(profile, place);
        if (channel == 0) return false;
        var parent = ParentOf(profile, channel);
        return parent == Top || (IsCommand(profile, parent) && Children(profile, channel).Count > 0);
    }

    /// <summary>
    ///     Channels a group talks and listens on, as bits. The command only reaches the squad leaders, the squad
    ///     leaders reach the command and their squad, the others reach everyone above them up to the squad.
    /// </summary>
    /// <returns>0 for all of them</returns>
    public static int ChannelsFor(SofcomProfile profile, int channel)
    {
        if (channel == 0) return 0;

        var mask = 1 << channel;
        if (IsCommand(profile, channel)) return mask;

        for (var n = ParentOf(profile, channel); n > 0; n = ParentOf(profile, n))
            if (!IsCommand(profile, n)) mask |= 1 << n;

        if (!IsLeader(profile, profile.Channels[channel - 1].Name)) return mask;

        // a squad leader also talks to the command and to the outside
        if (ParentOf(profile, channel) > 0) mask |= 1 << ParentOf(profile, channel);
        return Children(profile, Aside).Aggregate(mask, (bits, n) => bits | (1 << n));
    }

    /// <summary>The channels of a player: those of his group, and those of what he leads.</summary>
    public static int ChannelsFor(SofcomProfile profile, SofcomPost post)
    {
        var mask = ChannelsFor(profile, Find(profile, post.Place));
        return mask == 0 ? 0 : mask | ChannelsFor(profile, Find(profile, post.Leads));
    }

    /// <summary>What somebody in a group can lead: his group and the ones above it.</summary>
    public static List<string> CanLead(SofcomProfile profile, string place)
    {
        var names = new List<string>();
        for (var n = Find(profile, place); n > 0; n = ParentOf(profile, n)) names.Add(profile.Channels[n - 1].Name);

        // everyone in the command or in the squad channel already leads it
        if (IsLeader(profile, place)) names.RemoveAt(0);
        return names;
    }

    /// <summary>Without the groups that do not exist, and what cannot be led from there.</summary>
    public static SofcomPost Clean(SofcomProfile profile, SofcomPost post)
    {
        var channel = Find(profile, post.Place);
        if (channel == 0) return SofcomPost.None;
        var leads = CanLead(profile, post.Place)
            .FirstOrDefault(n => n.Equals(post.Leads, StringComparison.OrdinalIgnoreCase));
        return new SofcomPost(profile.Channels[channel - 1].Name, leads ?? "");
    }

    /// <summary>Can move somebody else.</summary>
    public static bool IsBoss(SofcomProfile profile, SofcomPost post)
    {
        post = Clean(profile, post);
        return post.Leads.Length > 0 || IsLeader(profile, post.Place);
    }

    /// <summary>The squad leaders and the command move everyone, a team leader only moves his team.</summary>
    public static bool CanAssign(SofcomProfile profile, SofcomPost boss, SofcomPost from, SofcomPost to)
    {
        boss = Clean(profile, boss);
        if (IsLeader(profile, boss.Place) || IsLeader(profile, boss.Leads)) return true;

        var team = Find(profile, boss.Leads);
        if (team == 0) return false;

        return new[] { from.Place, to.Place, from.Leads, to.Leads }.Select(name => Find(profile, name))
            .All(n => n == 0 || IsUnder(profile, n, team));
    }

    private static bool IsCommand(SofcomProfile profile, int channel)
    {
        return channel > 0 && ParentOf(profile, channel) == Top && IsNamed(profile, channel, CommandNames);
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
        return profile.Channels[channel - 1].Frequency != 0;
    }

    private static bool IsNamed(SofcomProfile profile, int channel, params string[] names)
    {
        return names.Contains(profile.Channels[channel - 1].Name.Trim(), StringComparer.OrdinalIgnoreCase);
    }
}
