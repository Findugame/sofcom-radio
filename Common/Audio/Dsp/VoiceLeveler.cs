using System;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Audio.Utility;

namespace Ciribob.DCS.SimpleRadio.Standalone.Common.Audio.Dsp;

/// <summary>
///     Brings the voice of one player to the same level as the others, from the first word.
///     The level is learned quickly on the first words, then slowly, and Voice keeps it for the next time.
/// </summary>
public class VoiceLeveler
{
    public const float TargetDb = -24;

    private static readonly int FrameSize = Constants.OUTPUT_SAMPLE_RATE / 100; // 10 ms
    private const float MaxGainDb = 30;
    private const float MinGainDb = -20;
    private const float LevelPeak = 0.7f;
    private const float TrimPeak = 0.95f;

    // in frames
    private const int Learned = 100;
    private const int StillLearning = 60;
    private const int NoiseFilterStart = 5;

    private const float QuietestSpeechDb = -62;
    private const float AboveNoiseDb = 9;
    private const float BelowSpeechDb = 15; // quieter than that is a breath or the end of a word

    // one player can be heard on several radios at once: one level, but one gain and one limiter each
    private readonly float[] _gainDb = new float[Constants.MAX_RADIOS];
    private readonly float[] _trimDb = new float[Constants.MAX_RADIOS];
    private readonly float[] _levelLimit = new float[Constants.MAX_RADIOS];
    private readonly float[] _trimLimit = new float[Constants.MAX_RADIOS];

    private float? _floorDb;
    private int _frames;
    private int _heard;
    private float? _levelDb;
    private int _tooQuiet;
    private Voice _voice;

    public VoiceLeveler()
    {
        Array.Fill(_levelLimit, 1);
        Array.Fill(_trimLimit, 1);
    }

    /// <summary>The player, once his name is known.</summary>
    public void SetVoice(Voice voice)
    {
        if (voice == _voice) return;
        _voice = voice;

        if (voice?.LevelDb is not { } known) return;
        _levelDb = known;
        _frames = Learned;
        Array.Fill(_gainDb, GainFor(known));
    }

    /// <summary>Before the radio effects.</summary>
    public void Level(int radio, Span<float> audio)
    {
        for (var start = 0; start < audio.Length; start += FrameSize)
        {
            var frame = audio.Slice(start, Math.Min(FrameSize, audio.Length - start));
            Listen(frame);

            var before = _gainDb[radio];
            var wanted = _levelDb is { } level ? GainFor(level) : before;
            var step = _frames < StillLearning ? 1.5f : 0.12f;
            _gainDb[radio] = before + Math.Clamp(wanted - before, -2 * step, step);
            Apply(frame, before, _gainDb[radio], LevelPeak, ref _levelLimit[radio]);
        }
    }

    /// <summary>The listener's choice, after the radio effects so they sound the same.</summary>
    public void Trim(int radio, Span<float> audio)
    {
        var wanted = (_voice?.TrimDb ?? 0) - VoiceLevels.HeadroomDb;
        if (wanted == 0 && _trimDb[radio] == 0) return;

        for (var start = 0; start < audio.Length; start += FrameSize)
        {
            var before = _trimDb[radio];
            _trimDb[radio] = before + Math.Clamp(wanted - before, -1, 1);
            Apply(audio.Slice(start, Math.Min(FrameSize, audio.Length - start)), before, _trimDb[radio], TrimPeak,
                ref _trimLimit[radio]);
        }
    }

    private static float GainFor(float levelDb)
    {
        return Math.Clamp(TargetDb - levelDb, MinGainDb, MaxGainDb);
    }

    private void Listen(ReadOnlySpan<float> frame)
    {
        // the decoder and the noise filter need a moment, their first sounds are not a voice
        if (_heard < NoiseFilterStart)
        {
            _heard++;
            return;
        }

        var sum = 0f;
        foreach (var sample in frame) sum += sample * sample;
        var power = sum / frame.Length;
        var db = 10 * MathF.Log10(power + 1e-10f);

        // the noise behind the voice: follows the silences at once, rises slowly
        _floorDb = _floorDb is { } floor && db >= floor ? floor + 0.03f : db;
        if (db <= Math.Max(_floorDb.Value + AboveNoiseDb, QuietestSpeechDb)) return;

        if (_levelDb is { } level && db < level - BelowSpeechDb)
        {
            // a whole second of it: he has a new microphone, learn again
            if (++_tooQuiet < Learned) return;
            _levelDb = null;
            _frames = 0;
        }

        _tooQuiet = 0;
        _frames = Math.Min(_frames + 1, 10000);

        var weight = Math.Max(1f / _frames, 0.006f);
        var average = _levelDb is { } known ? MathF.Pow(10, known / 10) : power;
        _levelDb = 10 * MathF.Log10((1 - weight) * average + weight * power);

        if (_voice == null || _frames < Learned) return;
        _voice.LevelDb = _levelDb;
        _voice.LastHeard = DateTime.UtcNow;
    }

    private static void Apply(Span<float> frame, float fromDb, float toDb, float maxPeak, ref float limit)
    {
        var from = MathF.Pow(10, fromDb / 20);
        var to = MathF.Pow(10, toDb / 20);

        var peak = 0f;
        foreach (var sample in frame) peak = Math.Max(peak, Math.Abs(sample));
        peak *= Math.Max(from, to);

        // goes down at once, comes back in about half a second
        var allowed = peak > maxPeak ? maxPeak / peak : 1;
        var start = Math.Min(limit, allowed);
        limit = Math.Min(limit + 0.02f, allowed);

        for (var i = 0; i < frame.Length; i++)
        {
            var progress = (float)(i + 1) / frame.Length;
            frame[i] *= (from + (to - from) * progress) * (start + (limit - start) * progress);
        }
    }
}
