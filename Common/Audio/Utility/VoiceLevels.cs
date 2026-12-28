using System;
using System.Collections.Concurrent;

namespace Ciribob.DCS.SimpleRadio.Standalone.Common.Audio.Utility;

/// <summary>What is known about the voice of one player.</summary>
public class Voice
{
    /// <summary>The listener's own choice, in dB.</summary>
    public float TrimDb { get; set; }

    /// <summary>Usual level of this voice as it arrives, in dB. Null until he has spoken for a second.</summary>
    public float? LevelDb { get; set; }

    public DateTime LastHeard { get; set; }
}

/// <summary>
///     The voices, by player name. Off by default: SRS then keeps its own automatic gain.
/// </summary>
public static class VoiceLevels
{
    /// <summary>Use VoiceLeveler in place of the automatic gain of Speex.</summary>
    public static bool IsEnabled { get; set; }

    /// <summary>
    ///     The radio effects already use the full scale, so a voice can only be louder if the others go down.
    /// </summary>
    public static float HeadroomDb { get; set; }

    public static ConcurrentDictionary<string, Voice> Voices { get; } = new();

    public static Voice Get(string name)
    {
        return Voices.GetOrAdd(name, _ => new Voice());
    }
}
