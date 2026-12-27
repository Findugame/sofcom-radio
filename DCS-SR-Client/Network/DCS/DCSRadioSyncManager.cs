using System;
using System.Windows;
using System.Windows.Threading;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Singletons;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Network.Singletons;
using NLog;
using LogManager = NLog.LogManager;

/**
Keeps the radio information up to date.

SOFCOM: the links with DCS, LotATC, VAICOM and the remote control programs are removed, nothing listens on this computer.
**/

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.Network.DCS;

public class DCSRadioSyncManager
{
    private static readonly Logger Logger = LogManager.GetCurrentClassLogger();
    private readonly DispatcherTimer _clearRadio;

    private readonly ConnectedClientsSingleton _clients = ConnectedClientsSingleton.Instance;

    private readonly ClientStateSingleton _clientStateSingleton = ClientStateSingleton.Instance;
    private readonly DCSRadioSyncHandler _dcsRadioSyncHandler;

    public DCSRadioSyncManager()
    {
        IsListening = false;
        _dcsRadioSyncHandler = new DCSRadioSyncHandler();

        _clearRadio = new DispatcherTimer(DispatcherPriority.Background, Application.Current.Dispatcher)
            { Interval = TimeSpan.FromSeconds(1) };
        _clearRadio.Tick += CheckIfRadioIsStale;
    }

    public bool IsListening { get; private set; }


    private void CheckIfRadioIsStale(object sender, EventArgs e)
    {
        if (!_clientStateSingleton.DcsPlayerRadioInfo.IsCurrent())
            //check if we've had an update
            if (_clientStateSingleton.DcsPlayerRadioInfo.LastUpdate > 0)
            {
                _clientStateSingleton.PlayerCoaltionLocationMetadata.Reset();
                _clientStateSingleton.DcsPlayerRadioInfo.Reset();
                _clientStateSingleton.LastSent = 0;

                //TODO handle this

                Logger.Info("Reset Radio state - no longer connected");
            }
    }

    public void Start()
    {
        _dcsRadioSyncHandler.Start();
        _clearRadio.Start();
        IsListening = true;
    }

    public void Stop()
    {
        IsListening = false;

        _clearRadio.Stop();
        _dcsRadioSyncHandler.Stop();
    }
}