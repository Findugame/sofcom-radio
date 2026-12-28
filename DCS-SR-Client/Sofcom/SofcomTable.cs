using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using NLog;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.Sofcom;

/// <summary>
///     The channels of the squad mode: up to 20, for several squads under one command. It is not a profile, there is
///     only one, the same for everyone. The players who know the edit code can change it, and the radios pass the
///     newest version on to each other, see SofcomSquad.
///     The edit code gives a pair of keys. A radio keeps the public one of the first table it receives, and then
///     refuses every table that was not signed with the same code.
///     With a squad password, the frequencies are encrypted, except SofcomProfiles.PublicChannels. Whoever has the edit
///     code can always read them: the key made from the password is in the table, encrypted for the edit code.
/// </summary>
public class SofcomTable
{
    public const int MaxChannels = 20;
    public const int MinCodeLength = 8;

    private const int MaxTextLength = 8000;
    private static readonly Logger Logger = LogManager.GetCurrentClassLogger();

    private readonly HashSet<string> _refused = new();
    private byte[] _privateKey;
    private byte[] _publicKey; // of _privateKey
    private byte[] _readKey; // from the squad password

    private SofcomTable()
    {
        Current = CreateDefault();
        Load();
    }

    public static SofcomTable Instance { get; } = new();

    public SofcomProfile Current { get; private set; }

    /// <summary>What the chart shows: the table being changed, or the current one.</summary>
    public SofcomProfile Shown => Draft ?? Current;

    public SofcomProfile Draft { get; set; }

    /// <summary>0 until a table is signed or received.</summary>
    public int Version { get; private set; }

    /// <summary>Tells two tables apart, even with the same version.</summary>
    public string Id => $"{Version}-{Payload.Split('.').ElementAtOrDefault(1)?[..6]}";

    /// <summary>The signed table, as the radios send it. Empty for version 0.</summary>
    public string Payload { get; private set; } = "";

    public bool HasCode => _privateKey != null;

    /// <summary>The table has a squad password.</summary>
    public bool IsProtected { get; private set; }

    /// <summary>And this radio does not have it.</summary>
    public bool IsLocked => Current.Channels.Any(c => c.IsHidden);

    public bool CanEdit => HasCode && !IsLocked && Version > 0 && Read(Payload).Key.SequenceEqual(_publicKey);

    /// <summary>The table was replaced. Gives the one before.</summary>
    public event Action<SofcomProfile> Changed;

    private static string FilePath => Path.Combine(SofcomSettings.Folder, "escouade.json");

    // ---- the structure everyone starts with. The code is public: never write a real frequency here ----

    private static SofcomProfile CreateDefault()
    {
        var channels = new (string Name, int Parent)[]
        {
            ("SUNRAY", SofcomTree.Top),
            ("SQUAD SOL", 1), ("RED", 2), ("RED 1", 3), ("RED 2", 3), ("BLUE", 2), ("BLUE 1", 6), ("BLUE 2", 6),
            ("SUPPORT", 2),
            ("SQUAD AIR", 1), ("AIR 1", 10), ("AIR 2", 10),
            ("GENERAL", SofcomTree.Aside)
        };

        var table = new SofcomProfile { Name = "Escouade", IsTable = true };
        for (var i = 0; i < MaxChannels; i++)
            table.Channels.Add(i < channels.Length
                ? new SofcomChannel { Name = channels[i].Name, Parent = channels[i].Parent, Rank = i }
                : new SofcomChannel { Parent = SofcomTree.Aside, Rank = i });

        // the frequencies of the player's own profile, for the channels it already has
        var known = SofcomProfiles.Instance.Current.Channels;
        foreach (var channel in table.Channels.Where(c => c.Name.Length > 0))
        {
            var same = known.FirstOrDefault(c => IsSame(c.Name, channel.Name)) ??
                       (channel.Name == "SQUAD SOL" ? known.FirstOrDefault(c => IsSame(c.Name, "SQUAD")) : null);
            if (same == null) continue;
            channel.Frequency = same.Frequency;
            channel.Modulation = same.Modulation;
        }

        return table;
    }

    private static bool IsSame(string a, string b)
    {
        return a.Trim().Equals(b, StringComparison.OrdinalIgnoreCase);
    }

    // ---- the edit code ----

    public enum CodeResult
    {
        TooShort,
        Wrong,
        Accepted,
        NoTableYet
    }

    /// <summary>Slow on purpose, so a code cannot be guessed by trying millions of them.</summary>
    public static byte[] GetPrivateKey(string code)
    {
        return Rfc2898DeriveBytes.Pbkdf2(code.Trim(), Encoding.UTF8.GetBytes("SOFCOM Radio, escouade"), 400_000,
            HashAlgorithmName.SHA256, 32);
    }

    public CodeResult SetCode(string code, byte[] privateKey, bool createTable)
    {
        if (code.Trim().Length < MinCodeLength) return CodeResult.TooShort;

        var publicKey = GetPublicKey(privateKey);
        if (Version > 0 && !Read(Payload).Key.SequenceEqual(publicKey)) return CodeResult.Wrong;
        if (Version == 0 && !createTable) return CodeResult.NoTableYet;

        _privateKey = privateKey;
        _publicKey = publicKey;
        if (Version == 0)
        {
            Publish(Current);
            return CodeResult.Accepted;
        }

        // the code also opens the frequencies
        var before = Current;
        var wasLocked = IsLocked;
        Adopt(Read(Payload), Payload);
        Save();
        if (wasLocked && !IsLocked) Changed?.Invoke(before);
        return CodeResult.Accepted;
    }

    // ---- the squad password ----

    /// <summary>Slow on purpose, like the edit code.</summary>
    public static byte[] GetReadKey(string password)
    {
        return Rfc2898DeriveBytes.Pbkdf2(password.Trim(), Encoding.UTF8.GetBytes("SOFCOM Radio, lecture"), 400_000,
            HashAlgorithmName.SHA256, 32);
    }

    /// <summary>Shows the frequencies on this radio.</summary>
    /// <returns>false when it is not the right password</returns>
    public bool Unlock(byte[] readKey)
    {
        if (!IsLocked) return true;

        var oldKey = _readKey;
        _readKey = readKey;
        var signed = Read(Payload);
        if (signed.Table.Channels.Any(c => c.IsHidden))
        {
            _readKey = oldKey;
            return false;
        }

        var before = Current;
        Adopt(signed, Payload);
        Save();
        Changed?.Invoke(before);
        return true;
    }

    /// <summary>Sends the table again with another password, or without one when the key is null.</summary>
    public void SetPassword(byte[] readKey)
    {
        if (!CanEdit) return;
        IsProtected = readKey != null;
        _readKey = readKey;
        Publish(Current);
    }

    private void Adopt(SignedTable signed, string payload)
    {
        Current = signed.Table;
        Version = signed.Version;
        IsProtected = signed.IsProtected;
        if (signed.ReadKey != null) _readKey = signed.ReadKey;
        Payload = payload;
    }

    public void ForgetCode()
    {
        Draft = null;
        _privateKey = null;
        _publicKey = null;
        Save();
    }

    /// <summary>Back to the start, for a radio that received the table of somebody else first.</summary>
    public void Reset()
    {
        var before = Current;
        Draft = null;
        _privateKey = null;
        _publicKey = null;
        _readKey = null;
        IsProtected = false;
        _refused.Clear();
        Version = 0;
        Payload = "";
        Current = CreateDefault();
        Save();
        Changed?.Invoke(before);
    }

    /// <summary>Until a table is received, the player's own profile gives the frequencies it knows.</summary>
    public void OnProfileChanged()
    {
        if (Version > 0) return;
        var before = Current;
        Current = CreateDefault();
        Changed?.Invoke(before);
    }

    // ---- versions ----

    /// <summary>Signs a table and makes it the current one.</summary>
    public void Publish(SofcomProfile table)
    {
        var before = Current;
        var version = Version + 1;
        var text = Encoding.UTF8.GetBytes(Write(table, version));

        using var key = OpenPrivateKey(_privateKey);
        var payload = string.Join(".", ToText(Compress(text)), ToText(key.SignData(text, HashAlgorithmName.SHA256)),
            ToText(_publicKey));

        // read back, so it is exactly what the others will have
        Adopt(Read(payload), payload);
        Draft = null;
        Save();
        Changed?.Invoke(before);
    }

    /// <summary>A table sent by another radio.</summary>
    /// <returns>true when it replaced mine</returns>
    public bool Receive(string payload)
    {
        if (payload == Payload || _refused.Contains(payload)) return false;

        try
        {
            var received = Read(payload);

            if (IsNewer(received.Version, payload) &&
                (Version == 0 || received.Key.SequenceEqual(Read(Payload).Key)) && received.IsSigned())
            {
                var before = Current;
                Adopt(received, payload);
                Save();
                Changed?.Invoke(before);
                return true;
            }
        }
        catch (Exception ex) when (ex is FormatException or InvalidDataException or CryptographicException
                                       or ArgumentException
                                       or OverflowException)
        {
            Logger.Warn(ex, "Refused a squad table");
        }

        // the same text comes back three times a second
        if (_refused.Count > 200) _refused.Clear();
        _refused.Add(payload);
        return false;
    }

    /// <summary>Two people may have finished at the same moment: every radio must keep the same one.</summary>
    private bool IsNewer(int version, string payload)
    {
        return version > Version || (version == Version && string.CompareOrdinal(payload, Payload) > 0);
    }

    // ---- the text ----

    /// <param name="ReadKey">what opened the frequencies, null without a password or when they stay hidden</param>
    private record SignedTable(int Version, SofcomProfile Table, byte[] Text, byte[] Signature, byte[] Key,
        bool IsProtected, byte[] ReadKey)
    {
        public bool IsSigned()
        {
            using var key = ECDsa.Create(new ECParameters
            {
                Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint { X = Key[..32], Y = Key[32..] }
            });
            return key.VerifyData(Text, Signature, HashAlgorithmName.SHA256);
        }
    }

    // First line: the version, and with a password the frequencies and the read key, both encrypted. Then one line for
    // each channel. A radio before 0.10.0 refuses a table with a password and keeps the one it has.
    private string Write(SofcomProfile table, int version)
    {
        var channels = table.Channels.Take(MaxChannels).ToList();
        var first = version.ToString(CultureInfo.InvariantCulture);

        if (IsProtected)
        {
            var secret = string.Join("\n", channels.Select(c => IsPublic(c) ? "" : WriteFrequency(c)));
            first = string.Join("\t", first, ToText(Encrypt(_readKey, Encoding.UTF8.GetBytes(secret))),
                ToText(Encrypt(GetWrapKey(_privateKey), _readKey)));
        }

        var lines = channels.Select(c => string.Join("\t", c.Name,
            IsProtected && !IsPublic(c) ? HiddenMark : WriteFrequency(c), c.IsFm ? "FM" : "AM",
            (c.Parent ?? SofcomTree.Aside).ToString(CultureInfo.InvariantCulture),
            c.Rank.ToString(CultureInfo.InvariantCulture)));
        return string.Join("\n", lines.Prepend(first));
    }

    private const string HiddenMark = "?";

    /// <summary>By name, so a channel that gets another name or place never becomes public by accident.</summary>
    private static bool IsPublic(SofcomChannel channel)
    {
        return channel.Name.Length == 0 || SofcomProfiles.PublicChannels.Any(n => IsSame(channel.Name, n));
    }

    private static string WriteFrequency(SofcomChannel channel)
    {
        return channel.Frequency.ToString("0.###", CultureInfo.InvariantCulture);
    }

    private static double ReadFrequency(string text)
    {
        var frequency = double.Parse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
        return SofcomProfiles.IsValid(frequency) ? frequency : 0;
    }

    private static byte[] GetWrapKey(byte[] privateKey)
    {
        return HKDF.DeriveKey(HashAlgorithmName.SHA256, privateKey, 32,
            info: Encoding.UTF8.GetBytes("SOFCOM Radio, lecture"));
    }

    private const int NonceLength = 12;
    private const int TagLength = 16;

    private static byte[] Encrypt(byte[] key, byte[] data)
    {
        var nonce = RandomNumberGenerator.GetBytes(NonceLength);
        var result = new byte[data.Length];
        var tag = new byte[TagLength];
        using var aes = new AesGcm(key, TagLength);
        aes.Encrypt(nonce, data, result, tag);
        return nonce.Concat(tag).Concat(result).ToArray();
    }

    /// <returns>null with another key</returns>
    private static byte[] Decrypt(byte[] key, byte[] data)
    {
        if (key == null || data.Length < NonceLength + TagLength) return null;

        try
        {
            var result = new byte[data.Length - NonceLength - TagLength];
            using var aes = new AesGcm(key, TagLength);
            aes.Decrypt(data[..NonceLength], data[(NonceLength + TagLength)..],
                data[NonceLength..(NonceLength + TagLength)], result);
            return result;
        }
        catch (AuthenticationTagMismatchException)
        {
            return null;
        }
    }

    /// <exception cref="FormatException">not a table</exception>
    private SignedTable Read(string payload)
    {
        var parts = payload.Split('.');
        if (parts.Length != 3) throw new FormatException("Not a squad table");

        var text = Decompress(FromText(parts[0]));
        var signature = FromText(parts[1]);
        var key = FromText(parts[2]);
        var lines = Encoding.UTF8.GetString(text).Split('\n');

        if (key.Length != 64 || lines.Length < 2 || lines.Length > MaxChannels + 1 ||
            !int.TryParse(lines[0].Split('\t')[0], NumberStyles.None, CultureInfo.InvariantCulture, out var version) ||
            version < 1)
            throw new FormatException("Not a squad table");

        var first = lines[0].Split('\t');
        var isProtected = first.Length == 3;
        if (!isProtected && first.Length != 1) throw new FormatException("Not a squad table");

        // the password, or the key kept in the table for the edit code
        byte[] readKey = null;
        string[] frequencies = null;
        if (isProtected)
        {
            var secret = FromText(first[1]);
            var fromCode = _privateKey == null ? null : Decrypt(GetWrapKey(_privateKey), FromText(first[2]));
            readKey = new[] { fromCode, _readKey }.FirstOrDefault(k => k is { Length: 32 } && Decrypt(k, secret) != null);
            if (readKey != null)
            {
                frequencies = Encoding.UTF8.GetString(Decrypt(readKey, secret)).Split('\n');
                if (frequencies.Length != lines.Length - 1) throw new FormatException("Not a squad table");
            }
        }

        var table = new SofcomProfile { Name = "Escouade", IsTable = true };
        for (var i = 0; i < lines.Length - 1; i++)
        {
            var fields = lines[i + 1].Split('\t');
            if (fields.Length != 5) throw new FormatException("Not a squad table");

            var isHidden = isProtected && fields[1] == HiddenMark;
            table.Channels.Add(new SofcomChannel
            {
                Name = CleanName(fields[0]),
                Frequency = !isHidden ? ReadFrequency(fields[1]) : frequencies == null ? 0 : ReadFrequency(frequencies[i]),
                IsHidden = isHidden && frequencies == null,
                Modulation = fields[2] == "FM" ? "FM" : "AM",
                Parent = int.Parse(fields[3], CultureInfo.InvariantCulture),
                Rank = int.Parse(fields[4], CultureInfo.InvariantCulture)
            });
        }

        while (table.Channels.Count < MaxChannels) table.Channels.Add(new SofcomChannel { Parent = SofcomTree.Aside });
        return new SignedTable(version, table, text, signature, key, isProtected, readKey);
    }

    /// <summary>Without the characters that separate things in what the radios send.</summary>
    public static string CleanName(string name)
    {
        name = new string((name ?? "").Where(c => !char.IsControl(c) && c != ';' && c != '=').ToArray()).Trim();
        return name.Length > 20 ? name[..20].Trim() : name;
    }

    private static byte[] Compress(byte[] data)
    {
        using var result = new MemoryStream();
        using (var deflate = new DeflateStream(result, CompressionLevel.SmallestSize)) deflate.Write(data);
        return result.ToArray();
    }

    private static byte[] Decompress(byte[] data)
    {
        using var deflate = new DeflateStream(new MemoryStream(data), CompressionMode.Decompress);
        var buffer = new byte[MaxTextLength];
        var length = 0;
        for (int read; length < buffer.Length && (read = deflate.Read(buffer, length, buffer.Length - length)) > 0;)
            length += read;
        if (length == buffer.Length) throw new FormatException("Squad table too long");
        return buffer[..length];
    }

    private static string ToText(byte[] data)
    {
        return Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    private static byte[] FromText(string text)
    {
        text = text.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(text.PadRight(text.Length + (4 - text.Length % 4) % 4, '='));
    }

    private static ECDsa OpenPrivateKey(byte[] privateKey)
    {
        return ECDsa.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, D = privateKey });
    }

    private static byte[] GetPublicKey(byte[] privateKey)
    {
        using var key = OpenPrivateKey(privateKey);
        var point = key.ExportParameters(false).Q;
        return point.X.Concat(point.Y).ToArray();
    }

    // ---- the file ----

    private void Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return;
            var saved = JsonSerializer.Deserialize<SavedTable>(File.ReadAllText(FilePath));

            // the keys first, they open the frequencies. Without them the table is still good
            try
            {
                _readKey = Unprotect(saved?.Password);
                _privateKey = Unprotect(saved?.Code);
                if (_privateKey != null) _publicKey = GetPublicKey(_privateKey);
            }
            catch (Exception ex) when (ex is CryptographicException or FormatException)
            {
                Logger.Error(ex, "Unable to read the keys of the squad table");
                _privateKey = null;
            }

            if (!string.IsNullOrEmpty(saved?.Payload)) Adopt(Read(saved.Payload), saved.Payload);
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Unable to read the squad table");
        }
    }

    private static string Protect(byte[] key)
    {
        return key == null
            ? ""
            : Convert.ToBase64String(ProtectedData.Protect(key, null, DataProtectionScope.CurrentUser));
    }

    private static byte[] Unprotect(string text)
    {
        return string.IsNullOrEmpty(text)
            ? null
            : ProtectedData.Unprotect(Convert.FromBase64String(text), null, DataProtectionScope.CurrentUser);
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(SofcomSettings.Folder);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(new SavedTable
            {
                Payload = Payload,
                Code = Protect(_privateKey),
                Password = Protect(_readKey)
            }));
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Unable to save the squad table");
        }
    }

    private class SavedTable
    {
        public string Payload { get; set; }

        /// <summary>The private key, encrypted by Windows for this user.</summary>
        public string Code { get; set; }

        /// <summary>The key made from the squad password, encrypted the same way.</summary>
        public string Password { get; set; }
    }
}
