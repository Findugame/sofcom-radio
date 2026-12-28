using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using System.Windows.Threading;
using Caliburn.Micro;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Singletons;
using Ciribob.DCS.SimpleRadio.Standalone.Client.UI.ClientWindow;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Helpers;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Models.EventMessages;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Network.Singletons;
using Microsoft.Win32;
using InputBinding = Ciribob.DCS.SimpleRadio.Standalone.Common.Settings.InputBinding;
using LogManager = NLog.LogManager;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.Sofcom;

/// <summary>
///     The SOFCOM screens. The connection, the audio and the network stay in the original MainWindowViewModel.
/// </summary>
public class SofcomViewModel : PropertyChangedBaseClass, IHandle<EAMDisconnectMessage>
{
    private static readonly NLog.Logger Logger = LogManager.GetCurrentClassLogger();

    private readonly DispatcherTimer _timer;
    private long _noticeUntil;
    private double _peak = -100;
    private long _peakAt;
    private long _stageSince;
    private SofcomServer _selectedServer;
    private Stage _stage = Stage.Idle;
    private bool _reopenAfterUpdate;
    private long _saveAt;
    private long _unlockUntil;

    public SofcomViewModel(MainWindowViewModel srs)
    {
        Srs = srs;
        Settings = SofcomSettings.Load();
        SelectedServer = Settings.Servers[Settings.SelectedServer];
        SofcomTalk.SetArmedMask(Settings.ArmedChannels);
        SofcomTalk.KeysChoose = Settings.KeysChooseChannel;
        ShowFullForm = !CanQuickConnect;

        Channels = Enumerable.Range(1, SofcomTalk.ChannelCount)
            .Select(i => new SofcomChannelViewModel(i, this)).ToList();

        PlaceChannels();

        Live = new SofcomSquadChannels(this);
        Options = new SofcomOptionsViewModel(this);
        Voices = new SofcomVoices(this);
        Tree = new SofcomTreeViewModel(this);
        Squad = new SofcomSquadViewModel(this);
        SquadModeCommand = new DelegateCommand(() => SetSquadMode(true));
        FreeModeCommand = new DelegateCommand(() => SetSquadMode(false));
        ShowSettingsCommand = new DelegateCommand(() =>
        {
            Options.ReloadKeys();
            ShowSettings = true;
        });
        HideSettingsCommand = new DelegateCommand(() => ShowSettings = false);
        ConnectCommand = new DelegateCommand(async () => await ConnectAsync());
        DisconnectCommand = new DelegateCommand(async () => await DisconnectAsync(null));
        ShowFormCommand = new DelegateCommand(() => ShowFullForm = true);
        AddServerCommand = new DelegateCommand(AddServer);
        RemoveServerCommand = new DelegateCommand(RemoveServer);
        TestMicCommand = new DelegateCommand(TestMic);
        TalkKeyCommand = new DelegateCommand(CaptureTalkKey);

        ApplyProfileCommand = new DelegateCommand(p => SofcomProfiles.Instance.Apply((SofcomProfile)p));
        ImportProfileCommand = new DelegateCommand(ImportProfile);
        ExportProfileCommand = new DelegateCommand(ExportProfile);
        DuplicateProfileCommand = new DelegateCommand(SofcomProfiles.Instance.Duplicate);
        DeleteProfileCommand = new DelegateCommand(SofcomProfiles.Instance.DeleteCurrent);
        LockProfileCommand = new DelegateCommand(ToggleLock);

        // raised from the network thread at every connection
        SofcomProfiles.Instance.Changed += () => OnUi(OnProfileChanged);
        EventBus.Instance.SubscribeOnUIThread(this);
        ReloadTalkKey();

        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        _timer.Tick += (_, _) => Tick();
        _timer.Start();
    }

    public MainWindowViewModel Srs { get; }
    public SofcomSettings Settings { get; }
    public List<SofcomChannelViewModel> Channels { get; }

    /// <summary>The channels of the squad mode.</summary>
    public SofcomSquadChannels Live { get; }

    public SofcomOptionsViewModel Options { get; }
    public SofcomVoices Voices { get; }
    public SofcomTreeViewModel Tree { get; }
    public SofcomSquadViewModel Squad { get; }
    public SofcomUpdate Update { get; } = new();

    public ICommand ConnectCommand { get; }
    public ICommand ShowSettingsCommand { get; }
    public ICommand SquadModeCommand { get; }
    public ICommand FreeModeCommand { get; }
    public ICommand HideSettingsCommand { get; }
    public ICommand DisconnectCommand { get; }
    public ICommand ShowFormCommand { get; }
    public ICommand AddServerCommand { get; }
    public ICommand RemoveServerCommand { get; }
    public ICommand TestMicCommand { get; }
    public ICommand TalkKeyCommand { get; }
    public ICommand ApplyProfileCommand { get; }
    public ICommand ImportProfileCommand { get; }
    public ICommand ExportProfileCommand { get; }
    public ICommand DuplicateProfileCommand { get; }
    public ICommand DeleteProfileCommand { get; }
    public ICommand LockProfileCommand { get; }

    // ---- connection ----

    public SofcomServer SelectedServer
    {
        get => _selectedServer;
        set
        {
            // a list can lose its selection, the form still needs a server
            if (value == null) return;
            _selectedServer = value;
            NotifyPropertyChanged(nameof(SelectedServer));
        }
    }

    public bool ShowFullForm { get; set; }
    public bool IsOnline { get; private set; }
    public bool IsOffline => !IsOnline;
    public bool IsBusy { get; private set; }
    public bool ShowSettings { get; set; }
    public bool ShowQuick => !ShowSettings && !IsOnline && !ShowFullForm;
    public bool ShowForm => !ShowSettings && !IsOnline && ShowFullForm;
    public bool ShowConsole => !ShowSettings && IsOnline;

    /// <summary>The free mode is the console. The squad mode has a list and a chart.</summary>
    public bool IsSquadMode { get; private set; }

    public bool IsFreeMode => !IsSquadMode;

    public bool ShowList
    {
        get => IsSquadMode && !Settings.ShowSquadChart;
        set => ChooseChart(value, false);
    }

    public bool ShowTree
    {
        get => IsSquadMode && Settings.ShowSquadChart;
        set => ChooseChart(value, true);
    }

    /// <summary>For the small window: the ten channels, or the ones that are on in the squad mode.</summary>
    public IReadOnlyList<SofcomChannelViewModel> SmallChannels => IsSquadMode ? Live.On : Channels;

    public string ConnectText => IsBusy ? "Connexion…" : "Se connecter";
    public string Error { get; private set; } = "";
    public bool HasError => Error.Length > 0;
    public string OnlineText { get; private set; } = "";
    public bool IsVoiceReady { get; private set; }

    public string Callsign
    {
        get => Srs.EAMName == "SRS Client" ? "" : Srs.EAMName;
        set => Srs.EAMName = (value ?? "").Trim();
    }

    private bool CanQuickConnect => Settings.HasConnected && Callsign.Length > 0 &&
                                    !string.IsNullOrWhiteSpace(SelectedServer.Address);

    // ---- microphone ----

    public double MicGainDb
    {
        get => MicGain.Db;
        set
        {
            MicGain.Db = Math.Round(value);
            NotifyPropertyChanged(nameof(MicGainDb));
            NotifyPropertyChanged(nameof(MicGainText));
        }
    }

    public string MicGainText => $"{(MicGain.Db > 0 ? "+" : "")}{MicGain.Db:0} dB";
    public double MicLevel { get; private set; }
    public string MicAdvice { get; private set; } = "";
    public bool IsMicTooLoud { get; private set; }
    public string TestMicText { get; private set; } = "Teste ta voix";
    public string TalkKeyText { get; private set; }
    public bool HasTalkKey { get; private set; }

    // ---- console ----

    public string TalkCountText { get; private set; } = "";
    public string Notice { get; private set; } = "";
    public bool HasNotice => Notice.Length > 0;

    // ---- profiles ----

    public IEnumerable<SofcomProfile> Profiles => SofcomProfiles.Instance.Profiles.ToList();
    public bool IsLocked => SofcomProfiles.Instance.Current.Locked;
    public bool IsUnlocked => !IsLocked;
    public string ProfileText => $"Profil : {SofcomProfiles.Instance.Current.Name}";
    public string LockText { get; private set; } = SofcomProfiles.Instance.Current.Locked ? "Déverrouiller" : "Verrouiller";

    public string ProfileName
    {
        get => SofcomProfiles.Instance.Current.Name;
        set
        {
            SofcomProfiles.Instance.Rename(value);
            NotifyPropertyChanged(nameof(ProfileName));
        }
    }

    public Task HandleAsync(EAMDisconnectMessage message, CancellationToken cancellationToken)
    {
        // SRS sends this when the server says no to the password
        if (_stage == Stage.Authenticating)
            OnUi(() => _ = DisconnectAsync("Le serveur refuse le mot de passe."));

        return Task.CompletedTask;
    }

    /// <summary>
    ///     Despite its name, SubscribeOnUIThread runs the handlers on the thread that sent the message.
    /// </summary>
    public static void OnUi(System.Action action)
    {
        var dispatcher = System.Windows.Application.Current.Dispatcher;
        if (dispatcher.CheckAccess()) action();
        else dispatcher.InvokeAsync(action);
    }

    /// <summary>The window closes, the installer runs, the radio comes back.</summary>
    public void PrepareUpdate()
    {
        _reopenAfterUpdate = true;
    }

    public async Task StartAsync()
    {
        Update.Start();

        var host = Environment.GetCommandLineArgs().FirstOrDefault(a => a.StartsWith("-host="));
        if (host != null) SelectedServer.Address = host["-host=".Length..];

        if (host != null || (Settings.AutoConnect && CanQuickConnect)) await ConnectAsync();
    }

    public void Close()
    {
        _timer.Stop();
        Update.Install(_reopenAfterUpdate);
        SaveSettings();
        Srs.OnClosing();
    }

    public void ShowNotice(string text)
    {
        Notice = text;
        _noticeUntil = DateTime.Now.AddSeconds(5).Ticks;
    }

    /// <summary>Saves a moment later, so dragging a slider does not write the file a hundred times.</summary>
    public void SaveSoon()
    {
        _saveAt = DateTime.Now.AddSeconds(1).Ticks;
    }

    private void SaveSettings()
    {
        Settings.SelectedServer = Math.Max(0, Settings.Servers.IndexOf(SelectedServer));
        Voices.Remember();
        Settings.Save();
    }

    public void OnLiveChanged()
    {
        NotifyPropertyChanged(nameof(SmallChannels));
    }

    private void ChooseChart(bool isChosen, bool isChart)
    {
        // the other tab also reports that it is no longer chosen
        if (!isChosen || Settings.ShowSquadChart == isChart) return;

        // the list shows what everyone has, not a change that is not finished
        if (!isChart && Tree.IsEditing)
        {
            ShowNotice("Termine ou annule d'abord ta modification.");
        }
        else
        {
            Settings.ShowSquadChart = isChart;
            SaveSoon();
        }

        NotifyPropertyChanged(nameof(ShowList));
        NotifyPropertyChanged(nameof(ShowTree));
    }

    private void SetSquadMode(bool isOn)
    {
        if (IsSquadMode == isOn) return;
        RememberTalk();

        if (isOn)
        {
            Live.Start(Settings.SquadOn, Settings.SquadTalksOn);
        }
        else
        {
            Tree.StopEditing();
            Live.Stop();
            SofcomTalk.SetArmedMask(Settings.ArmedChannels);
        }

        IsSquadMode = isOn;
        SofcomSquad.Instance.SetActive(isOn);
        NotifyPropertyChanged(nameof(ShowList));
        NotifyPropertyChanged(nameof(ShowTree));
        NotifyPropertyChanged(nameof(SmallChannels));
        foreach (var channel in Channels) channel.Refresh();
        Settings.Save();
        Squad.Reload();
    }

    /// <summary>Each mode has its own choices, to find them back after the other one.</summary>
    private void RememberTalk()
    {
        if (IsSquadMode)
        {
            if (Settings.SquadOn == Live.OnMask && Settings.SquadTalksOn == Live.ArmedMask) return;
            Settings.SquadOn = Live.OnMask;
            Settings.SquadTalksOn = Live.ArmedMask;
        }
        else
        {
            if (Settings.ArmedChannels == SofcomTalk.ArmedMask) return;
            Settings.ArmedChannels = SofcomTalk.ArmedMask;
        }

        SaveSoon();
    }

    private void SetStage(Stage stage)
    {
        _stage = stage;
        _stageSince = DateTime.Now.Ticks;
        IsBusy = stage is Stage.Checking or Stage.Connecting or Stage.Authenticating or Stage.Leaving;
        IsOnline = stage == Stage.Online;
    }

    private async Task ConnectAsync()
    {
        if (_stage != Stage.Idle) return;

        if (Callsign.Length == 0)
        {
            Fail("Écris ton callsign.");
            return;
        }

        var address = SelectedServer.Address?.Trim() ?? "";
        if (address.Length == 0)
        {
            Fail("Écris l'adresse du serveur.");
            return;
        }

        Error = "";
        SetStage(Stage.Checking);

        // checked here first, because SRS answers a wrong address with a pop-up in English
        if (!await IsAddressValidAsync(address))
        {
            SetStage(Stage.Idle);
            Fail("Cette adresse de serveur est introuvable.");
            return;
        }

        if (_stage != Stage.Checking) return;

        SaveSettings();
        Srs.ServerAddress = address;
        Srs.EAMPassword = SelectedServer.Password;
        Srs.ClientState.IsConnectionErrored = false;

        // stop the microphone test
        if (Srs.IsPreviewing) Srs.PreviewCommand.Execute(null);

        SetStage(Stage.Connecting);
        await Srs.ConnectAsync();
    }

    private static async Task<bool> IsAddressValidAsync(string address)
    {
        var parts = address.Split(':');
        if (parts.Length > 2 || (parts.Length == 2 && !ushort.TryParse(parts[1], out _))) return false;

        try
        {
            var found = await Dns.GetHostAddressesAsync(parts[0]);
            return found.Any(a => a.AddressFamily == AddressFamily.InterNetwork);
        }
        catch (Exception ex) when (ex is SocketException or ArgumentException)
        {
            return false;
        }
    }

    private async Task DisconnectAsync(string error)
    {
        if (_stage is Stage.Idle or Stage.Leaving) return;

        SetStage(Stage.Leaving);
        SaveSoon();
        SofcomTalk.Release();
        SofcomSquad.Instance.Leave();
        SetSquadMode(false);
        if (Srs.IsConnected) await Srs.ConnectAsync(); // the SRS command is a switch

        // let the old connection finish closing before a new one can start
        await Task.Delay(1000);
        SetStage(Stage.Idle);
        ShowFullForm = !CanQuickConnect;
        if (error != null) Fail(error);
    }

    private void Fail(string error)
    {
        Error = error;
        ShowFullForm = true;
        ShowSettings = false;
    }

    private void FollowConnection()
    {
        var elapsed = TimeSpan.FromTicks(DateTime.Now.Ticks - _stageSince).TotalSeconds;
        var state = Srs.ClientState;

        switch (_stage)
        {
            case Stage.Idle when state.ExternalAWACSModeConnected && state.DcsPlayerRadioInfo.IsCurrent():
                // connected from the original SRS window
                EnterConsole();
                break;

            case Stage.Connecting:
                if (state.IsConnected && Srs.IsRadioReady)
                {
                    if (Srs.IsEAMAvailable)
                    {
                        SetStage(Stage.Authenticating);
                        Srs.EAMConnectCommand.Execute(null);
                    }
                    else if (elapsed > 12)
                    {
                        _ = DisconnectAsync("Ce serveur n'accepte que les joueurs de DCS (mode EAM éteint).");
                    }
                }
                else if (state.IsConnectionErrored || elapsed > 25)
                {
                    _ = DisconnectAsync("Le serveur ne répond pas.");
                }

                break;

            case Stage.Authenticating:
                if (state.ExternalAWACSModeConnected && state.DcsPlayerRadioInfo.IsCurrent())
                    EnterConsole();
                else if (elapsed > 10)
                    _ = DisconnectAsync("Le serveur n'a pas répondu au mot de passe.");
                break;

            case Stage.Online when !state.IsConnected:
                _ = DisconnectAsync("La connexion a été perdue.");
                break;

            case Stage.Online when !state.ExternalAWACSModeConnected && elapsed > 3:
                _ = DisconnectAsync("Les canaux ont été coupés.");
                break;
        }
    }

    private void EnterConsole()
    {
        SetStage(Stage.Online);
        Error = "";
        Squad.OnConnected();
        Settings.HasConnected = true;
        SaveSettings();
    }

    private void Tick()
    {
        try
        {
            FollowConnection();
            RefreshMic();

            // the other mode has no radio right now, it must not touch the volumes
            foreach (var channel in IsSquadMode ? Live.Channels : Channels) channel.Refresh();
            Tree.Refresh();
            if (IsOnline)
            {
                Squad.Refresh();
                Voices.Refresh();
            }

            RememberTalk();

            if (_saveAt != 0 && DateTime.Now.Ticks > _saveAt)
            {
                _saveAt = 0;
                SaveSettings();
            }

            IsVoiceReady = Srs.IsVoIPConnected;
            OnlineText = IsVoiceReady ? $"{Srs.Clients.Total} en ligne" : "Voix en attente";
            TalkCountText = $"Tu parles sur {SofcomTalk.ArmedCount}/{SofcomTalk.MaxChannels}";

            if (HasNotice && !SofcomKeys.IsCapturing && DateTime.Now.Ticks > _noticeUntil) Notice = "";

            if (_unlockUntil != 0 && DateTime.Now.Ticks > _unlockUntil)
            {
                _unlockUntil = 0;
                LockText = IsLocked ? "Déverrouiller" : "Verrouiller";
            }
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Error refreshing the SOFCOM window");
        }
    }

    private void RefreshMic()
    {
        var active = IsOnline || Srs.IsPreviewing;
        var level = active ? Srs.MicVU : -100;
        var now = DateTime.Now.Ticks;

        // rises at once, falls slowly, so the bar can be read
        MicLevel = Math.Max(Math.Clamp((level + 60) / 60 * 100, 0, 100), MicLevel - 7);

        if (level > _peak || TimeSpan.FromTicks(now - _peakAt).TotalSeconds > 2)
        {
            _peak = level;
            _peakAt = now;
        }

        IsMicTooLoud = active && (MicGain.IsClipping || _peak > -8);

        if (!active) MicAdvice = "";
        else if (IsMicTooLoud) MicAdvice = "Trop fort";
        else if (_peak < -50) MicAdvice = "Parle";
        else if (_peak < -32) MicAdvice = "Trop faible";
        else MicAdvice = "Bon niveau";

        TestMicText = Srs.IsPreviewing ? "Arrêter le test" : "Teste ta voix";
    }

    private void TestMic()
    {
        if (_stage != Stage.Idle) return;

        if (!Srs.AudioInput.MicrophoneAvailable)
        {
            Error = "Aucun micro trouvé. Branche-le, puis relance la radio.";
            return;
        }

        Srs.PreviewCommand.Execute(null);
    }

    private void CaptureTalkKey()
    {
        if (SofcomKeys.IsCapturing) return;
        TalkKeyText = "Appuie…";
        ShowNotice("Appuie sur la touche ou le bouton voulu. Échap pour ne rien mettre.");
        SofcomKeys.Capture(InputBinding.Ptt, ReloadKeys);
    }

    public void ReloadKeys()
    {
        if (SofcomKeys.IsCapturing) return;
        ReloadTalkKey();
        foreach (var channel in Channels.Concat(Live.Channels)) channel.ReloadKey();
        Options.ReloadKeys();
    }

    private void ReloadTalkKey()
    {
        var key = SofcomKeys.Describe(InputBinding.Ptt);
        HasTalkKey = key != null;
        TalkKeyText = key == null ? "Choisir la touche pour parler" : $"Touche pour parler : {key}";
    }

    private void AddServer()
    {
        var server = new SofcomServer { Name = $"Serveur {Settings.Servers.Count + 1}" };
        Settings.Servers.Add(server);
        SelectedServer = server;
    }

    private void RemoveServer()
    {
        if (Settings.Servers.Count < 2) return;
        var old = SelectedServer;
        SelectedServer = Settings.Servers.First(s => s != old);
        Settings.Servers.Remove(old);
        SaveSettings();
    }

    private void OnProfileChanged()
    {
        _unlockUntil = 0;
        LockText = IsLocked ? "Déverrouiller" : "Verrouiller";
        NotifyPropertyChanged(nameof(Profiles));
        NotifyPropertyChanged(nameof(ProfileText));
        NotifyPropertyChanged(nameof(ProfileName));
        NotifyPropertyChanged(nameof(IsLocked));
        NotifyPropertyChanged(nameof(IsUnlocked));
        foreach (var channel in Channels) channel.ReloadProfile();
        PlaceChannels();
        SofcomTable.Instance.OnProfileChanged();
    }

    private SofcomProfile _placed;

    /// <summary>Hides the free places of the console, but the first one has the button to add a frequency.</summary>
    public void PlaceChannels()
    {
        var profile = SofcomProfiles.Instance.Current;
        if (_placed != profile)
            foreach (var channel in Channels) channel.ClosePlace();
        _placed = profile;

        var canAdd = !profile.Locked;
        foreach (var channel in Channels)
            if (channel.PlaceInConsole(profile.Locked, canAdd)) canAdd = false;
    }

    private void ToggleLock()
    {
        // two clicks to unlock, so nobody does it by accident
        if (IsLocked && _unlockUntil == 0)
        {
            _unlockUntil = DateTime.Now.AddSeconds(4).Ticks;
            LockText = "Clique encore pour déverrouiller";
            return;
        }

        SofcomProfiles.Instance.SetLocked(!IsLocked);
    }

    private void ImportProfile()
    {
        var dialog = new OpenFileDialog { Filter = "Profil de radio (*.json)|*.json", Title = "Importer un profil" };
        if (dialog.ShowDialog() != true) return;

        try
        {
            SofcomProfiles.Instance.Import(dialog.FileName);
            ShowNotice($"Profil « {ProfileName} » chargé.");
        }
        catch (Exception ex) when (ex is FormatException or IOException or UnauthorizedAccessException)
        {
            ShowNotice(ex is FormatException ? ex.Message : "Impossible de lire ce fichier.");
        }
    }

    private void ExportProfile()
    {
        var dialog = new SaveFileDialog
        {
            Filter = "Profil de radio (*.json)|*.json",
            Title = "Exporter le profil",
            FileName = string.Concat(ProfileName.Split(Path.GetInvalidFileNameChars())) + ".json"
        };
        if (dialog.ShowDialog() != true) return;

        try
        {
            SofcomProfiles.Instance.Export(dialog.FileName);
            ShowNotice("Profil enregistré. Envoie ce fichier aux autres.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowNotice("Impossible d'écrire ce fichier.");
        }
    }

    private enum Stage
    {
        Idle,
        Checking,
        Connecting,
        Authenticating,
        Online,
        Leaving
    }
}
