using System;
using System.ComponentModel;
using System.Runtime;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Settings.Favourites;
using Ciribob.DCS.SimpleRadio.Standalone.Client.UI;
using Ciribob.DCS.SimpleRadio.Standalone.Client.UI.ClientWindow;
using Ciribob.DCS.SimpleRadio.Standalone.Client.UI.ClientWindow.Favourites;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Settings;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.Sofcom;

/// <summary>Main window: connection, then console.</summary>
public partial class SofcomWindow : Window
{
    private readonly GlobalSettingsStore _globalSettings = GlobalSettingsStore.Instance;
    private readonly SofcomViewModel _viewModel;
    private SofcomOverlay _overlay;
    private MainWindow _srsWindow;

    public SofcomWindow()
    {
        GCSettings.LatencyMode = GCLatencyMode.SustainedLowLatency;

        var cap = Environment.GetEnvironmentVariable("SOFCOM_CAPTURE");
        if (cap != null) SofcomCapture.Prepare(cap);
        InitializeComponent();

        Images.Init();
        Sounds.Init();

        PlaceOnScreen();

        _viewModel = new SofcomViewModel(new MainWindowViewModel
        {
            FavouriteServersViewModel = new FavouriteServersViewModel(new CsvFavouriteServerStore())
        });
        DataContext = _viewModel;
        _viewModel.PropertyChanged += (_, e) =>
        {
            // the small window only makes sense while connected
            if (e.PropertyName == nameof(SofcomViewModel.IsOnline) && !_viewModel.IsOnline) CloseOverlay();
        };

        Loaded += async (_, _) => { if (cap != null) await SofcomCapture.RunAsync(this, _viewModel); else await _viewModel.StartAsync(); };
    }

    private void PlaceOnScreen()
    {
        var left = _globalSettings.GetPositionSetting(GlobalSettingsKeys.ClientX).DoubleValue;
        var top = _globalSettings.GetPositionSetting(GlobalSettingsKeys.ClientY).DoubleValue;

        // a screen may have been unplugged since the last time
        var visible = left >= SystemParameters.VirtualScreenLeft &&
                      top >= SystemParameters.VirtualScreenTop &&
                      left + 200 <= SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth &&
                      top + 100 <= SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight;

        Left = visible ? left : SystemParameters.WorkArea.Left + 50;
        Top = visible ? top : SystemParameters.WorkArea.Top + 50;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (WindowState == WindowState.Normal)
        {
            _globalSettings.SetPositionSetting(GlobalSettingsKeys.ClientX, Left);
            _globalSettings.SetPositionSetting(GlobalSettingsKeys.ClientY, Top);
        }

        _overlay?.Close();
        _viewModel.Close();
        base.OnClosing(e);
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void Minimise_Click(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState.Minimized;
    }

    private void Reduce_Click(object sender, RoutedEventArgs e)
    {
        _overlay = new SofcomOverlay(_viewModel, CloseOverlay);
        _overlay.Show();
        Hide();
    }

    private void CloseOverlay()
    {
        if (_overlay == null) return;

        _overlay.Close();
        _overlay = null;
        Show();
        WindowState = WindowState.Normal;
        Activate();
    }

    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        // every other option stays in the original SRS window
        if (_srsWindow == null)
        {
            _srsWindow = new MainWindow(_viewModel.Srs);
            _srsWindow.IsVisibleChanged += (_, _) => _viewModel.ReloadKeys();
        }

        _srsWindow.Show();
        _srsWindow.Activate();
    }

    private void Profile_Click(object sender, RoutedEventArgs e)
    {
        ProfileMenu.IsOpen = true;
    }

    private void ProfileChoice_Click(object sender, RoutedEventArgs e)
    {
        ProfileMenu.IsOpen = false;
    }

    // A password box cannot be bound to the view model
    private void ServerList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ServerList.SelectedItem is SofcomServer server) Password.Password = server.Password;
    }

    private void Password_PasswordChanged(object sender, RoutedEventArgs e)
    {
        if (ServerList.SelectedItem is SofcomServer server && server.Password != Password.Password)
            server.Password = Password.Password;
    }

    // Enter confirms a frequency or a name, Escape gives the old one back
    private void Field_KeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not TextBox box) return;
        var binding = box.GetBindingExpression(TextBox.TextProperty);

        if (e.Key == Key.Enter)
        {
            binding?.UpdateSource();
            binding?.UpdateTarget();
        }
        else if (e.Key == Key.Escape)
        {
            binding?.UpdateTarget();
        }
        else
        {
            return;
        }

        box.SelectAll();
        e.Handled = true;
    }
}
