using System;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Singletons;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Settings;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Settings.Input;
using SharpDX.DirectInput;
using SharpDX.XInput;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.Sofcom;

/// <summary>Reads and changes the talk keys, stored in the SRS controls profile.</summary>
public static class SofcomKeys
{
    /// <summary>SRS cannot cancel a key capture, so only one runs at a time.</summary>
    public static bool IsCapturing { get; private set; }

    public static InputBinding ForChannel(int channel)
    {
        return InputBinding.Switch1 + (channel - 1);
    }

    public static InputBinding ForSquadChannel(int channel)
    {
        return InputBinding.Squad1 + (channel - 1);
    }

    public static string Describe(InputBinding binding)
    {
        var profile = GlobalSettingsStore.Instance.ProfileSettingsStore.GetCurrentInputProfile();

        if (profile == null || !profile.TryGetValue(binding, out var device)) return null;

        var text = Describe(device);
        return profile.TryGetValue(binding + 100, out var modifier) ? $"{Describe(modifier)} + {text}" : text;
    }

    private static string Describe(InputDevice device)
    {
        var name = (device.DeviceName ?? "").ToLowerInvariant();

        if (IsKeyboard(name)) return Translate((Key)device.Button);
        if (name.Contains("mouse") || name.Contains("souris")) return $"Souris {device.Button + 1}";
        if (name == "xinputcontroller") return ((GamepadButtonFlags)device.Button).ToString();

        return device.Button < 128 ? $"Bouton {device.Button + 1}" : $"POV {device.Button - 127}";
    }

    private static string Translate(Key key)
    {
        return key switch
        {
            >= Key.NumberPad7 and <= Key.NumberPad9 or >= Key.NumberPad4 and <= Key.NumberPad6
                or >= Key.NumberPad1 and <= Key.NumberPad3 or Key.NumberPad0 => key.ToString().Replace("NumberPad", "Pavé "),
            Key.NumberPadEnter => "Pavé Entrée",
            Key.Add => "Pavé +",
            Key.Subtract => "Pavé -",
            Key.Multiply => "Pavé *",
            Key.Divide => "Pavé /",
            Key.Decimal => "Pavé .",
            Key.LeftShift => "Maj gauche",
            Key.RightShift => "Maj droite",
            Key.LeftControl => "Ctrl gauche",
            Key.RightControl => "Ctrl droite",
            Key.LeftAlt => "Alt gauche",
            Key.RightAlt => "Alt droite",
            Key.Capital => "Verr. maj",
            Key.Space => "Espace",
            Key.Return => "Entrée",
            Key.Back => "Retour arrière",
            Key.Up => "Flèche haut",
            Key.Down => "Flèche bas",
            Key.Left => "Flèche gauche",
            Key.Right => "Flèche droite",
            _ => key.ToString()
        };
    }

    public static void Clear(InputBinding binding)
    {
        var store = GlobalSettingsStore.Instance.ProfileSettingsStore;
        store.RemoveControlSetting(binding);
        store.RemoveControlSetting(binding + 100);
    }

    private static bool IsKeyboard(string lowerName)
    {
        // the device name follows the language of Windows
        return lowerName.Contains("keyboard") || lowerName.Contains("clavier");
    }

    /// <summary>Waits for the next key or button. Escape removes the key.</summary>
    public static void Capture(InputBinding binding, Action done)
    {
        if (IsCapturing) return;
        IsCapturing = true;

        InputDeviceManager.Instance.AssignButton(device =>
        {
            IsCapturing = false;
            var store = GlobalSettingsStore.Instance.ProfileSettingsStore;

            if (IsKeyboard((device.DeviceName ?? "").ToLowerInvariant()) && (Key)device.Button == Key.Escape)
            {
                store.RemoveControlSetting(binding);
            }
            else
            {
                device.InputBind = binding;
                store.SetControlSetting(device);
            }

            // an old modifier would make the new key look broken
            store.RemoveControlSetting(binding + 100);
            done();
        });
    }
}
