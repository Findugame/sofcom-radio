using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Forms;
using Ciribob.DCS.SimpleRadio.Standalone.Client.UI.ClientWindow.ClientSettingsControl.Model;
using Ciribob.DCS.SimpleRadio.Standalone.Client.Utils;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Helpers;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Settings;
using MahApps.Metro.Controls;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.UI.ClientWindow;

/// <summary>
///     The original SRS window, opened from the console for the advanced settings
/// </summary>
public partial class MainWindow : MetroWindow
{
    //
    // private void InitToolTips()
    // {
    //     ExternalAWACSModePassword.ToolTip = ToolTips.ExternalAWACSModePassword;
    //     ExternalAWACSModeName.ToolTip = ToolTips.ExternalAWACSModeName;
    //     ConnectExternalAWACSMode.ToolTip = ToolTips.ExternalAWACSMode;
    // }
    //

    private readonly GlobalSettingsStore _globalSettings = GlobalSettingsStore.Instance;

    public MainWindow(MainWindowViewModel viewModel)
    {
        InitializeComponent();

        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Title = "Réglages avancés - SRS " + UpdaterChecker.VERSION;
        DataContext = viewModel;

        FavouriteServersView.DataContext = ((MainWindowViewModel)DataContext).FavouriteServersViewModel;

        //TODO move this
        UpdatePresetsFolderLabel();

        InitFlowDocument();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        // The radio keeps running in the SOFCOM window
        e.Cancel = true;
        Hide();
        base.OnClosing(e);
    }

    private void LaunchAddressTab(object sender, RoutedEventArgs e)
    {
        TabControl.SelectedItem = FavouritesSeversTab;
    }

    private void UpdatePresetsFolderLabel()
    {
        var presetsFolder = _globalSettings.GetClientSetting(GlobalSettingsKeys.LastPresetsFolder).RawValue;
        if (!string.IsNullOrWhiteSpace(presetsFolder))
        {
            PresetsFolderLabel.Content = Path.GetFileName(presetsFolder);
            PresetsFolderLabel.ToolTip = presetsFolder;
        }
        else
        {
            PresetsFolderLabel.Content = "(default)";
            PresetsFolderLabel.ToolTip = Directory.GetCurrentDirectory();
        }
    }

    private void PresetsFolderBrowseButton_Click(object sender, RoutedEventArgs e)
    {
        var selectPresetsFolder = new FolderBrowserDialog();
        selectPresetsFolder.SelectedPath = PresetsFolderLabel.ToolTip.ToString();
        if (selectPresetsFolder.ShowDialog() == System.Windows.Forms.DialogResult.OK)
        {
            _globalSettings.SetClientSetting(GlobalSettingsKeys.LastPresetsFolder, selectPresetsFolder.SelectedPath);
            UpdatePresetsFolderLabel();
        }
    }

    private void PresetsFolderResetButton_Click(object sender, RoutedEventArgs e)
    {
        _globalSettings.SetClientSetting(GlobalSettingsKeys.LastPresetsFolder, string.Empty);
        UpdatePresetsFolderLabel();
    }

    private void InitFlowDocument()
    {
        //make hyperlinks work
        var hyperlinks = WPFElementHelper.GetVisuals(AboutFlowDocument).OfType<Hyperlink>();
        foreach (var link in hyperlinks)
            link.RequestNavigate += (sender, args) =>
            {
                try
                {
                    Process.Start(new ProcessStartInfo(args.Uri.AbsoluteUri)
                        { UseShellExecute = true });
                }
                catch (Exception)
                {
                    // ignored
                }

                args.Handled = true;
            };
    }
}
