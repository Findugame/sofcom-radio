using System;
using System.Collections.Generic;
using System.Numerics;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Network.DCS.Models.DCSState;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Models.Player;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Settings;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Settings.Input;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.Sofcom;

/// <summary>
///     Which channels the voice goes to. Channels are bits 1 to 10 of a mask.
///     The general key talks on every armed channel, a channel's own key talks on that channel only.
/// </summary>
public static class SofcomTalk
{
    public const int ChannelCount = 10;
    public const int MaxChannels = 3;

    private static readonly object _lock = new();
    private static volatile int _armed = 1 << 1;
    private static volatile int _pressed;
    private static long _lastPress;

    /// <summary>Channels the keys are asking for right now.</summary>
    public static int Pressed => _pressed;

    public static int ArmedMask => _armed;
    public static int ArmedCount => BitOperations.PopCount((uint)_armed);

    public static bool IsArmed(int channel)
    {
        return (_armed & (1 << channel)) != 0;
    }

    public static void SetArmedMask(int mask)
    {
        lock (_lock)
        {
            if (BitOperations.PopCount((uint)mask) <= MaxChannels) _armed = mask;
        }
    }

    /// <returns>false when three channels are already armed</returns>
    public static bool SetArmed(int channel, bool armed)
    {
        lock (_lock)
        {
            if (!armed)
            {
                _armed &= ~(1 << channel);
                return true;
            }

            if (!IsArmed(channel) && ArmedCount >= MaxChannels) return false;

            _armed |= 1 << channel;
            return true;
        }
    }

    /// <summary>Called for every read of the keys, replaces the SRS radio selection logic.</summary>
    /// <returns>true when at least one channel should transmit</returns>
    public static bool UpdateKeys(List<InputBindState> binds)
    {
        var mask = 0;

        foreach (var bind in binds)
        {
            if (!bind.IsActive) continue;

            var input = bind.MainDevice.InputBind;

            if (input >= InputBinding.Switch1 && input <= InputBinding.Switch10)
                mask |= 1 << (input - InputBinding.Switch1 + 1);
            else if (input == InputBinding.Ptt)
                mask |= _armed;
        }

        if (mask != 0)
        {
            _lastPress = DateTime.Now.Ticks;
        }
        else if (_pressed != 0)
        {
            // keep talking for a moment after the key is released, if the player asked for it
            var hold = GlobalSettingsStore.Instance.ProfileSettingsStore
                .GetClientSettingFloat(ProfileSettingsKeys.PTTReleaseDelay);

            if (hold > 0 && TimeSpan.FromTicks(DateTime.Now.Ticks - _lastPress).TotalMilliseconds <= hold)
                mask = _pressed;
        }

        _pressed = mask;
        return mask != 0;
    }

    public static void Release()
    {
        _pressed = 0;
    }

    public static List<DCSRadio> GetTransmittingRadios(DCSRadio[] radios, out int sendingOn)
    {
        sendingOn = -1;
        var result = new List<DCSRadio>(MaxChannels);
        var mask = _pressed;

        for (var i = 1; i < radios.Length && result.Count < MaxChannels; i++)
        {
            if ((mask & (1 << i)) == 0) continue;

            var radio = radios[i];
            if (radio == null || radio.modulation == Modulation.DISABLED || radio.freq <= 100 || radio.rxOnly) continue;

            if (sendingOn == -1) sendingOn = i;
            result.Add(radio);
        }

        return result;
    }
}
