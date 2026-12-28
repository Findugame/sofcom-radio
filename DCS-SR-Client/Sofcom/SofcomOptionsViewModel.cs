using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows.Input;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Helpers;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Settings;
using InputBinding = Ciribob.DCS.SimpleRadio.Standalone.Common.Settings.InputBinding;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.Sofcom;

/// <summary>One line of the keys page.</summary>
public class SofcomKeyRow : PropertyChangedBaseClass
{
    private readonly InputBinding _binding;
    private readonly Func<string> _label;

    public SofcomKeyRow(Func<string> label, InputBinding binding, SofcomViewModel parent)
    {
        _label = label;
        _binding = binding;
        CaptureCommand = new DelegateCommand(() =>
        {
            if (SofcomKeys.IsCapturing) return;
            KeyText = "Appuie sur une touche…";
            SofcomKeys.Capture(binding, parent.ReloadKeys);
        });
        ClearCommand = new DelegateCommand(() =>
        {
            if (SofcomKeys.IsCapturing) return;
            SofcomKeys.Clear(binding);
            parent.ReloadKeys();
        });
        Reload();
    }

    public string Label { get; private set; }
    public string KeyText { get; private set; }
    public bool HasKey { get; private set; }
    public ICommand CaptureCommand { get; }
    public ICommand ClearCommand { get; }

    public void Reload()
    {
        Label = _label();
        var key = SofcomKeys.Describe(_binding);
        HasKey = key != null;
        KeyText = key ?? "Choisir une touche";
    }
}

/// <summary>The settings page. Every option is a setting SRS already had.</summary>
public class SofcomOptionsViewModel : PropertyChangedBaseClass
{
    private readonly GlobalSettingsStore _global = GlobalSettingsStore.Instance;
    private readonly SofcomViewModel _parent;

    public SofcomOptionsViewModel(SofcomViewModel parent)
    {
        _parent = parent;

        Keys = new List<SofcomKeyRow>
        {
            new(() => "Parler sur les canaux choisis", InputBinding.Ptt, parent),
            new(() => "Passer au canal suivant", InputBinding.NextRadio, parent),
            new(() => "Passer au canal précédent", InputBinding.PreviousRadio, parent),
            new(() => "Montrer ou cacher la fenêtre réduite", InputBinding.AwacsOverlayToggle, parent)
        };
        ChannelKeys = Enumerable.Range(1, SofcomTalk.ChannelCount).Select(i =>
            new SofcomKeyRow(() => ChannelLabel(i), SofcomKeys.ForChannel(i), parent)).ToList();

        ApplyCodeCommand = new DelegateCommand(async () => await ApplyCodeAsync());
        ForgetCodeCommand = new DelegateCommand(() =>
        {
            parent.Tree.StopEditing();
            SofcomTable.Instance.ForgetCode();
            CodeStatus = "";
            ReloadCode();
            parent.Tree.OnTableChanged();
        });
        ResetTableCommand = new DelegateCommand(ResetTable);
        ApplyPasswordCommand = new DelegateCommand(async () => await ApplyPasswordAsync());
        RemovePasswordCommand = new DelegateCommand(() =>
        {
            SofcomTable.Instance.SetPassword(null);
            PasswordStatus = "Mot de passe enlevé. Tout le monde voit les fréquences.";
        });
        ReloadCode();

        SrsWindowCommand = new DelegateCommand(() => OpenSrsWindow?.Invoke());
        UninstallCommand = new DelegateCommand(() => Uninstall?.Invoke());
        CheckUpdateCommand = new DelegateCommand(async () => await parent.Update.CheckAsync());
        OpenFolderCommand = new DelegateCommand(() => Open(SofcomSettings.Folder));
        SourceCommand = new DelegateCommand(() => Open("https://github.com/Findugame/sofcom-radio"));
    }

    // done by the window
    public Action OpenSrsWindow { get; set; }
    public Action Uninstall { get; set; }

    public List<SofcomKeyRow> Keys { get; }
    public List<SofcomKeyRow> ChannelKeys { get; }
    public ICommand SrsWindowCommand { get; }
    public ICommand UninstallCommand { get; }
    public ICommand OpenFolderCommand { get; }
    public ICommand SourceCommand { get; }
    public ICommand CheckUpdateCommand { get; }

    public string VersionText => SofcomInfo.Text;
    public bool CanUninstall => File.Exists(SofcomInfo.UninstallerPath);

    // ---- sound ----

    public double SpeakerVolume
    {
        get => _parent.Srs.SpeakerBoost * 100;
        set
        {
            _parent.Srs.SpeakerBoost = value / 100;
            NotifyPropertyChanged(nameof(SpeakerVolumeText));
        }
    }

    public string SpeakerVolumeText => _parent.Srs.SpeakerBoostText.Replace("-0 dB", "0 dB");

    public bool CleanMyMic
    {
        get => _global.GetClientSettingBool(GlobalSettingsKeys.Denoise);
        set => _global.SetClientSetting(GlobalSettingsKeys.Denoise, value);
    }

    public bool CleanOthers
    {
        get => _global.GetClientSettingBool(GlobalSettingsKeys.IncomingAudioDenoise);
        set => _global.SetClientSetting(GlobalSettingsKeys.IncomingAudioDenoise, value);
    }

    // ---- keys ----

    public bool KeysChoose
    {
        get => SofcomTalk.KeysChoose;
        set => SetKeysChoose(value);
    }

    public bool KeysTalk
    {
        get => !SofcomTalk.KeysChoose;
        set => SetKeysChoose(!value);
    }

    public string ChannelKeysHelp => SofcomTalk.KeysChoose
        ? "La touche te met sur ce canal, et sur lui seul. Tu parles ensuite avec ta touche pour parler."
        : "Tu parles sur ce canal tant que tu tiens la touche.";

    private void SetKeysChoose(bool choose)
    {
        if (SofcomTalk.KeysChoose == choose) return;
        SofcomTalk.KeysChoose = choose;
        _parent.Settings.KeysChooseChannel = choose;
        _parent.Settings.Save();
        NotifyPropertyChanged(nameof(KeysChoose));
        NotifyPropertyChanged(nameof(KeysTalk));
        NotifyPropertyChanged(nameof(ChannelKeysHelp));
        _parent.ReloadKeys();
    }

    public double ReleaseDelay
    {
        get => _global.ProfileSettingsStore.GetClientSettingFloat(ProfileSettingsKeys.PTTReleaseDelay);
        set
        {
            _global.ProfileSettingsStore.SetClientSettingFloat(ProfileSettingsKeys.PTTReleaseDelay,
                (float)Math.Round(value / 50) * 50);
            NotifyPropertyChanged(nameof(ReleaseDelay));
            NotifyPropertyChanged(nameof(ReleaseDelayText));
        }
    }

    public string ReleaseDelayText => ReleaseDelay == 0 ? "Coupe tout de suite" : $"{ReleaseDelay:0} ms de plus";

    // ---- radio sounds ----

    public bool BeepMyStart
    {
        get => GetSound(ProfileSettingsKeys.RadioTxEffects_Start);
        set => SetSound(ProfileSettingsKeys.RadioTxEffects_Start, value);
    }

    public bool BeepMyEnd
    {
        get => GetSound(ProfileSettingsKeys.RadioTxEffects_End);
        set => SetSound(ProfileSettingsKeys.RadioTxEffects_End, value);
    }

    public bool BeepOthersStart
    {
        get => GetSound(ProfileSettingsKeys.RadioRxEffects_Start);
        set => SetSound(ProfileSettingsKeys.RadioRxEffects_Start, value);
    }

    public bool BeepOthersEnd
    {
        get => GetSound(ProfileSettingsKeys.RadioRxEffects_End);
        set => SetSound(ProfileSettingsKeys.RadioRxEffects_End, value);
    }

    public bool BackgroundNoise
    {
        get => GetSound(ProfileSettingsKeys.RadioBackgroundNoiseEffect);
        set => SetSound(ProfileSettingsKeys.RadioBackgroundNoiseEffect, value);
    }

    public bool NatoTone
    {
        get => GetSound(ProfileSettingsKeys.NATOTone);
        set => SetSound(ProfileSettingsKeys.NATOTone, value);
    }

    public bool ConnectionSound
    {
        get => _global.GetClientSettingBool(GlobalSettingsKeys.PlayConnectionSounds);
        set => _global.SetClientSetting(GlobalSettingsKeys.PlayConnectionSounds, value);
    }

    public double RadioEffect
    {
        get => Math.Round(_global.ProfileSettingsStore.GetClientSettingFloat(ProfileSettingsKeys.RadioEffectsRatio) *
                          100);
        set
        {
            _global.ProfileSettingsStore.SetClientSettingFloat(ProfileSettingsKeys.RadioEffectsRatio,
                (float)(Math.Round(value) / 100));
            NotifyPropertyChanged(nameof(RadioEffect));
            NotifyPropertyChanged(nameof(RadioEffectText));
        }
    }

    public string RadioEffectText => RadioEffect == 0 ? "Voix claire" : $"{RadioEffect:0} %";

    // ---- squad: the code to change the chart ----

    private bool _isCheckingCode;
    private bool _mayCreateTable;
    private bool _mayReset;
    private string _editCode = "";

    public ICommand ApplyCodeCommand { get; }
    public ICommand ForgetCodeCommand { get; }
    public ICommand ResetTableCommand { get; }

    public string EditCode
    {
        get => _editCode;
        set
        {
            _editCode = value ?? "";
            _mayCreateTable = false;
            ApplyCodeText = "Valider";
            CodeStatus = "";
        }
    }

    public string ApplyCodeText { get; private set; } = "Valider";
    public string CodeStatus { get; private set; } = "";
    public bool HasCode { get; private set; }
    public bool HasNoCode => !HasCode;
    public string TableStatus { get; private set; } = "";
    public string ResetTableText { get; private set; } = "Revenir à l'organigramme de départ";

    public void ReloadCode()
    {
        var table = SofcomTable.Instance;
        HasCode = table.HasCode;
        if (IsTableLocked != table.IsLocked) SquadPassword = ""; // what was typed for the table before
        IsTableLocked = table.IsLocked;
        CanSetPassword = table.CanEdit;
        CanRemovePassword = table.CanEdit && table.IsProtected;
        CanTypePassword = table.IsLocked || table.CanEdit;
        PasswordHelp = table.CanEdit
            ? (table.IsProtected ? "Les fréquences sont masquées sans le mot de passe. " : "Tout le monde voit les fréquences pour l'instant. ") +
              "Choisis un mot de passe et donne-le à l'unité. SUNRAY et GENERAL restent visibles pour tous."
            : table.IsLocked ? "Les fréquences sont masquées. Entre le mot de passe donné par l'unité."
            : table.IsProtected ? "Tu as le mot de passe : tu vois toutes les fréquences."
            : "Pas de mot de passe pour l'instant.";
        TableStatus = table.Version == 0
            ? "Tu n'as pas encore reçu l'organigramme de l'unité. Il arrive tout seul quand quelqu'un qui l'a est connecté."
            : $"Tu as la version {table.Version} de l'organigramme.";
    }

    private async Task ApplyCodeAsync()
    {
        if (_isCheckingCode) return;

        var code = _editCode;
        if (code.Trim().Length < SofcomTable.MinCodeLength)
        {
            CodeStatus = $"Le code doit avoir au moins {SofcomTable.MinCodeLength} caractères.";
            return;
        }

        _isCheckingCode = true;
        CodeStatus = "Vérification…";
        var mayCreate = _mayCreateTable;

        try
        {
            var key = await Task.Run(() => SofcomTable.GetPrivateKey(code));

            switch (SofcomTable.Instance.SetCode(code, key, mayCreate))
            {
                case SofcomTable.CodeResult.Wrong:
                    CodeStatus = "Ce n'est pas le bon code.";
                    break;

                case SofcomTable.CodeResult.NoTableYet:
                    _mayCreateTable = true;
                    ApplyCodeText = "Créer";
                    CodeStatus = "Personne ne t'a encore envoyé d'organigramme. Si c'est toi qui le crées pour l'unité, " +
                                 "clique sur « Créer ». Sinon, connecte-toi d'abord avec quelqu'un qui l'a.";
                    break;

                case SofcomTable.CodeResult.Accepted:
                    EditCode = "";
                    CodeStatus = "Code accepté. Le bouton « Modifier » est dans l'organigramme, en mode Escouade.";
                    ReloadCode();
                    _parent.Tree.OnTableChanged();
                    break;
            }
        }
        finally
        {
            _isCheckingCode = false;
        }
    }

    // ---- squad: the password to see the frequencies ----

    private bool _isCheckingPassword;
    private string _squadPassword = "";

    public ICommand ApplyPasswordCommand { get; }
    public ICommand RemovePasswordCommand { get; }

    public string SquadPassword
    {
        get => _squadPassword;
        set
        {
            _squadPassword = value ?? "";
            PasswordStatus = "";
        }
    }

    public string PasswordStatus { get; private set; } = "";
    public string PasswordHelp { get; private set; } = "";
    public string ApplyPasswordText => CanSetPassword ? "Mettre ce mot de passe" : "Valider";
    public bool IsTableLocked { get; private set; }
    public bool CanSetPassword { get; private set; }
    public bool CanRemovePassword { get; private set; }
    public bool CanTypePassword { get; private set; }

    private async Task ApplyPasswordAsync()
    {
        if (_isCheckingPassword) return;

        var password = _squadPassword;
        if (password.Trim().Length < SofcomTable.MinCodeLength)
        {
            PasswordStatus = $"Le mot de passe a au moins {SofcomTable.MinCodeLength} caractères.";
            return;
        }

        if (CanSetPassword && _parent.Tree.IsEditing)
        {
            PasswordStatus = "Termine ou annule d'abord ta modification de l'organigramme.";
            return;
        }

        _isCheckingPassword = true;
        PasswordStatus = "Vérification…";

        try
        {
            var key = await Task.Run(() => SofcomTable.GetReadKey(password));
            var table = SofcomTable.Instance;

            if (table.CanEdit)
            {
                table.SetPassword(key);
                SquadPassword = "";
                PasswordStatus = "C'est fait. Donne ce mot de passe à l'unité.";
            }
            else if (table.Unlock(key))
            {
                SquadPassword = "";
                PasswordStatus = "Mot de passe accepté.";
            }
            else
            {
                PasswordStatus = "Ce n'est pas le bon mot de passe.";
            }
        }
        finally
        {
            _isCheckingPassword = false;
        }
    }

    private void ResetTable()
    {
        // two clicks, the frequencies received from the others are lost
        if (!_mayReset)
        {
            _mayReset = true;
            ResetTableText = "Clique encore pour confirmer";
            return;
        }

        _mayReset = false;
        ResetTableText = "Revenir à l'organigramme de départ";
        CodeStatus = "";
        SofcomTable.Instance.Reset();
        ReloadCode();
        _parent.Tree.OnTableChanged();
    }

    // ---- program ----

    public bool AutoConnect
    {
        get => _parent.Settings.AutoConnect;
        set
        {
            _parent.Settings.AutoConnect = value;
            _parent.Settings.Save();
        }
    }

    public bool RunAsAdmin
    {
        get => _global.GetClientSettingBool(GlobalSettingsKeys.RequireAdmin);
        set => _global.SetClientSetting(GlobalSettingsKeys.RequireAdmin, value);
    }

    public void ReloadKeys()
    {
        foreach (var key in Keys.Concat(ChannelKeys)) key.Reload();
        ReloadCode();
    }

    private string ChannelLabel(int number)
    {
        var name = SofcomProfiles.Instance.Current.Channels[number - 1].Name;
        return string.IsNullOrEmpty(name) ? $"Canal {number}" : $"Canal {number}, {name}";
    }

    private bool GetSound(ProfileSettingsKeys key)
    {
        return _global.ProfileSettingsStore.GetClientSettingBool(key);
    }

    private void SetSound(ProfileSettingsKeys key, bool value, [CallerMemberName] string property = "")
    {
        _global.ProfileSettingsStore.SetClientSettingBool(key, value);
        NotifyPropertyChanged(property);
    }

    private static void Open(string target)
    {
        Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
    }
}
