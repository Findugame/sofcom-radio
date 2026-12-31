using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.Sofcom;

/// <summary>
///     The squads prepared on the SOFCOM website before an operation: the groups, and who goes where.
///     The file never has a frequency in it.
/// </summary>
public class SofcomOrbat
{
    private const string FileType = "sofcom-escouades";
    private const int MaxFileSize = 200_000;
    private const int MaxPlaces = 200;

    /// <param name="Under">the name of the group above, "" at the top</param>
    public record Group(string Name, string Under);

    /// <param name="Leads">the team he leads, "" for none</param>
    public record Seat(string Name, string Place, string Leads);

    public string Name { get; private init; }
    public List<Group> Groups { get; private init; }
    public List<Seat> Seats { get; private init; }

    /// <exception cref="FormatException">with a message for the player</exception>
    public static SofcomOrbat Load(string path)
    {
        if (new FileInfo(path).Length > MaxFileSize) throw new FormatException("Ce fichier est trop gros pour un ORBAT.");
        return Read(File.ReadAllText(path));
    }

    /// <exception cref="FormatException">with a message for the player</exception>
    public static SofcomOrbat Read(string text)
    {
        SavedOrbat saved;
        try
        {
            saved = JsonSerializer.Deserialize<SavedOrbat>(text,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        }
        catch (JsonException)
        {
            throw new FormatException("Ce fichier n'est pas un ORBAT.");
        }

        if (saved?.Type != FileType || saved.Groupes == null) throw new FormatException("Ce fichier n'est pas un ORBAT.");
        if (saved.Version != 1) throw new FormatException("Cet ORBAT demande une radio plus récente.");

        var groups = saved.Groupes.Where(g => g != null)
            .Select(g => new Group(SofcomTable.CleanName(g.Nom), SofcomTable.CleanName(g.Sous)))
            .Where(g => g.Name.Length > 0).ToList();
        if (groups.Count == 0) throw new FormatException("Cet ORBAT est vide.");
        if (groups.GroupBy(g => g.Name, StringComparer.OrdinalIgnoreCase).Any(g => g.Count() > 1))
            throw new FormatException("Deux groupes de cet ORBAT ont le même nom.");

        return new SofcomOrbat
        {
            Name = (saved.Nom ?? "").Trim(),
            Groups = groups,
            Seats = (saved.Places ?? new List<SavedSeat>()).Where(p => !string.IsNullOrWhiteSpace(p?.Nom)).Take(MaxPlaces)
                .Select(p => new Seat(p.Nom.Trim(), SofcomTable.CleanName(p.Groupe), SofcomTable.CleanName(p.Chef)))
                .Where(p => groups.Any(g => IsSame(g.Name, p.Place))).ToList()
        };
    }

    /// <summary>
    ///     The squad table with the groups of the file. A group that already exists keeps its channel and its frequency,
    ///     the channels that are aside stay there, and the other groups go away.
    /// </summary>
    /// <returns>null when there is nothing to change</returns>
    /// <exception cref="FormatException">there are too many groups</exception>
    public SofcomProfile Apply(SofcomProfile current)
    {
        var table = current.Copy(current.Name);
        table.IsTable = true;
        var count = table.Channels.Count;

        int FindAny(string name) =>
            Enumerable.Range(1, count).FirstOrDefault(n => IsSame(current.Channels[n - 1].Name, name));

        var numbers = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in Groups)
            if (FindAny(group.Name) is var known and > 0)
                numbers[group.Name] = known;

        var aside = SofcomTree.Children(current, SofcomTree.Aside).Except(numbers.Values).ToList();
        // the empty channels first: people follow the number of their channel when it gets another name
        var free = new Queue<int>(Enumerable.Range(1, count).Except(numbers.Values).Except(aside)
            .OrderBy(n => current.Channels[n - 1].Name.Length > 0).ThenBy(n => n));

        foreach (var group in Groups.Where(g => !numbers.ContainsKey(g.Name)))
        {
            if (free.Count == 0) throw new FormatException($"Cet ORBAT a trop de groupes : la radio a {count} canaux.");
            var number = free.Dequeue();
            numbers[group.Name] = number;
            table.Channels[number - 1] = new SofcomChannel { Name = group.Name };
        }

        foreach (var number in free) table.Channels[number - 1] = new SofcomChannel { Parent = SofcomTree.Aside };

        for (var i = 0; i < Groups.Count; i++)
        {
            var channel = table.Channels[numbers[Groups[i].Name] - 1];
            channel.Parent = numbers.GetValueOrDefault(Groups[i].Under, SofcomTree.Top);
            channel.Rank = i;
        }

        return HasSameChart(current, table) ? null : table;
    }

    private static bool HasSameChart(SofcomProfile a, SofcomProfile b)
    {
        return Enumerable.Range(1, a.Channels.Count).All(n => a.Channels[n - 1].Name == b.Channels[n - 1].Name) &&
               Enumerable.Range(SofcomTree.Aside, a.Channels.Count + 2)
                   .All(n => SofcomTree.Children(a, n).SequenceEqual(SofcomTree.Children(b, n)));
    }

    /// <summary>The seat of a player. The same callsign, even if it is not written exactly the same way.</summary>
    public static Seat Find(IReadOnlyCollection<Seat> seats, string callsign)
    {
        return seats.FirstOrDefault(s => IsSame(s.Name, callsign)) ??
               seats.FirstOrDefault(s => Simplify(s.Name).Length > 0 && Simplify(s.Name) == Simplify(callsign));
    }

    /// <summary>"Éric-2" is "ERIC2".</summary>
    private static string Simplify(string name)
    {
        return new string((name ?? "").Normalize(NormalizationForm.FormD).Where(char.IsLetterOrDigit).ToArray())
            .ToUpperInvariant();
    }

    private static bool IsSame(string a, string b)
    {
        return (a ?? "").Trim().Equals((b ?? "").Trim(), StringComparison.OrdinalIgnoreCase);
    }

    private class SavedOrbat
    {
        public string Type { get; set; }
        public int Version { get; set; }
        public string Nom { get; set; }
        public List<SavedGroup> Groupes { get; set; }
        public List<SavedSeat> Places { get; set; }
    }

    private class SavedGroup
    {
        public string Nom { get; set; }
        public string Sous { get; set; }
    }

    private class SavedSeat
    {
        public string Nom { get; set; }
        public string Groupe { get; set; }
        public string Chef { get; set; }
    }
}
