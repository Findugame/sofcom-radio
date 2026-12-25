using System;
using System.Globalization;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Audio.Utility;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Settings;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.Sofcom;

/// <summary>
///     Microphone gain, applied after Speex and before Opus. SRS already had the MicBoost setting but never used it.
/// </summary>
public static class MicGain
{
    public const double MinDb = -10;
    public const double MaxDb = 20;

    private static double _db;
    private static float _scale = 1f;
    private static long _lastClip;

    static MicGain()
    {
        // MicBoost is stored as a 0..1 slider position, like SpeakerBoost
        var slider = GlobalSettingsStore.Instance.GetClientSetting(GlobalSettingsKeys.MicBoost).DoubleValue;
        Update(Math.Round(-30 + 58 * slider));
    }

    public static double Db
    {
        get => _db;
        set
        {
            Update(value);
            GlobalSettingsStore.Instance.SetClientSetting(GlobalSettingsKeys.MicBoost,
                ((_db + 30) / 58).ToString(CultureInfo.InvariantCulture));
        }
    }

    /// <summary>True when the voice hit the maximum during the last second.</summary>
    public static bool IsClipping => TimeSpan.FromTicks(DateTime.Now.Ticks - _lastClip).TotalSeconds < 1;

    private static void Update(double db)
    {
        _db = Math.Clamp(db, MinDb, MaxDb) + 0.0; // + 0.0 turns "-0" into "0"
        _scale = (float)VolumeConversionHelper.DecibelsToLinear(_db);
    }

    public static void Apply(short[] pcm)
    {
        var scale = _scale;
        var clipped = 0;

        for (var i = 0; i < pcm.Length; i++)
        {
            var sample = pcm[i] * scale;

            if (sample >= short.MaxValue)
            {
                sample = short.MaxValue;
                clipped++;
            }
            else if (sample <= short.MinValue)
            {
                sample = short.MinValue;
                clipped++;
            }

            pcm[i] = (short)sample;
        }

        // a couple of samples is inaudible, more than that is distortion
        if (clipped > 4) _lastClip = DateTime.Now.Ticks;
    }
}
