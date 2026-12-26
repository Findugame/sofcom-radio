using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Network.DCS.Models.DCSState;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Models.Player;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Settings;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Settings.Input;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.Sofcom;

/// <summary>
///     Which channels the voice goes to. Channels are bits 1 to 10 of a mask.
///     The general key talks on every armed channel. A channel's own key talks on that channel only, or, if
///     the player asked for it, arms that channel alone like the radio selection of SRS.
/// </summary>
public static class SofcomTalk
{
    public const int ChannelCount = 10;
    public const int MaxChannels = 3;

    private static readonly object _lock = new();
    private static volatile int _armed = 1 << 1;
    private static volatile int _pressed;
    private static long _lastPress;
    private static readonly HashSet<InputBinding> _down = new();

    /// <summary>Channels the keys are asking for right now.</summary>
    public static int Pressed => _pressed;

    /// <summary>true when a channel's own key arms that channel instead of talking on it</summary>
    public static bool KeysChoose { get; set; }

    /// <summary>
    ///     In the squad mode: the radio of a channel of the table, or 0 when it is off. Null in the free mode.
    /// </summary>
    public static Func<int, int> SquadRadio { get; set; }

    /// <summary>In the squad mode: the radios that are on, in the order of the list.</summary>
    public static Func<List<int>> SquadOrder { get; set; }

    /// <summary>The key of a channel that is off was pressed.</summary>
    public static Action<int> SquadKeyOnDark { get; set; }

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
        var talk = false;

        foreach (var bind in binds)
        {
            var input = bind.MainDevice.InputBind;
            var isSquad = SquadRadio != null;
            var isChannel = isSquad
                ? input >= InputBinding.Squad1 && input <= InputBinding.Squad20
                : input >= InputBinding.Switch1 && input <= InputBinding.Switch10;

            if (!isChannel && input != InputBinding.Ptt && input != InputBinding.NextRadio &&
                input != InputBinding.PreviousRadio) continue;

            // a key that stays down chooses only once
            if (!bind.IsActive)
            {
                _down.Remove(input);
                continue;
            }

            var isNew = _down.Add(input);
            var radio = 0;

            if (isChannel)
            {
                radio = isSquad ? SquadRadio(input - InputBinding.Squad1 + 1) : input - InputBinding.Switch1 + 1;

                if (radio == 0)
                {
                    // it goes on, and the voice follows if the key is still down
                    if (isNew) SquadKeyOnDark?.Invoke(input - InputBinding.Squad1 + 1);
                    continue;
                }
            }

            if (input == InputBinding.Ptt)
                talk = true;
            else if (isChannel && !KeysChoose)
                mask |= 1 << radio;
            else if (!isNew)
                continue;
            else if (isChannel)
                ArmOnly(radio);
            else
                Step(input == InputBinding.NextRadio ? 1 : -1);
        }

        // after the choice, so the voice follows it at once
        if (talk) mask |= _armed;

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

    private static void ArmOnly(int radio)
    {
        if (SofcomProfiles.Instance.IsRadioOn(radio)) SetArmedMask(1 << radio);
    }

    /// <summary>Goes to the next channel in use, and back to the first one after the last.</summary>
    private static void Step(int direction)
    {
        var order = SquadOrder?.Invoke() ??
                    Enumerable.Range(1, ChannelCount).Where(SofcomProfiles.Instance.IsRadioOn).ToList();
        if (order.Count == 0) return;

        var from = order.FindIndex(IsArmed);
        if (from < 0) from = direction > 0 ? -1 : 0;
        SetArmedMask(1 << order[(from + direction + order.Count) % order.Count]);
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
