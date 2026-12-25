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
