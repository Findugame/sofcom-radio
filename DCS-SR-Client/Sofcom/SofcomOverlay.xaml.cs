using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Settings;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.Sofcom;

/// <summary>Small window kept above the game. Clicking it does not take the keyboard away from the game.</summary>
public partial class SofcomOverlay : Window
{
    private const int GwlExStyle = -20;
    private const int WsExNoActivate = 0x08000000;

    private readonly Action _enlarge;
    private readonly GlobalSettingsStore _globalSettings = GlobalSettingsStore.Instance;

    public SofcomOverlay(SofcomViewModel viewModel, Action enlarge)
    {
        _enlarge = enlarge;
        InitializeComponent();
        DataContext = viewModel;

        var left = _globalSettings.GetPositionSetting(GlobalSettingsKeys.RadioX).DoubleValue;
        var top = _globalSettings.GetPositionSetting(GlobalSettingsKeys.RadioY).DoubleValue;
        var visible = left >= SystemParameters.VirtualScreenLeft &&
                      top >= SystemParameters.VirtualScreenTop &&
                      left + 100 <= SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth &&
                      top + 40 <= SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight;
        Left = visible ? left : SystemParameters.WorkArea.Left + 50;
        Top = visible ? top : SystemParameters.WorkArea.Top + 50;

        OpacitySlider.Value =
            Math.Clamp(_globalSettings.GetPositionSetting(GlobalSettingsKeys.RadioOpacity).DoubleValue, 0.25, 1);
        Opacity = OpacitySlider.Value;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var handle = new WindowInteropHelper(this).Handle;
        SetWindowLong(handle, GwlExStyle, GetWindowLong(handle, GwlExStyle) | WsExNoActivate);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        _globalSettings.SetPositionSetting(GlobalSettingsKeys.RadioX, Left);
        _globalSettings.SetPositionSetting(GlobalSettingsKeys.RadioY, Top);
        _globalSettings.SetPositionSetting(GlobalSettingsKeys.RadioOpacity, Opacity);
        base.OnClosing(e);
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        DragMove();
    }

    private void Enlarge_Click(object sender, RoutedEventArgs e)
    {
        _enlarge();
    }

    private void OpacitySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        // also called while the window is being built
        if (IsLoaded) Opacity = e.NewValue;
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(IntPtr window, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static extern int SetWindowLong(IntPtr window, int index, int value);
}
