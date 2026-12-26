using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.Sofcom;

/// <summary>The squad list, and dragging the names from a group to another.</summary>
public partial class SofcomSquadView : UserControl
{
    private SofcomSquadPerson _dragged;
    private bool _isDragging;
    private Point _start;
    private SofcomSquadRow _target;

    public SofcomSquadView()
    {
        InitializeComponent();
    }

    private SofcomSquadViewModel Squad => ((SofcomViewModel)DataContext).Squad;

    private void Stage_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        var person = Find(e.OriginalSource as DependencyObject) as SofcomSquadPerson;
        if (person == null) return;

        if (!person.CanMove)
        {
            Squad.ShowRights();
            return;
        }

        _dragged = person;
        _start = e.GetPosition(Stage);
        Stage.CaptureMouse();
        e.Handled = true;
    }

    private void Stage_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_dragged == null) return;

        var position = e.GetPosition(Stage);
        if (!_isDragging && (position - _start).Length < 5) return;
        _isDragging = true;

        GhostText.Text = _dragged.Member.Name;
        Ghost.Visibility = Visibility.Visible;
        Canvas.SetLeft(Ghost, position.X + 12);
        Canvas.SetTop(Ghost, position.Y + 8);
        SetTarget(FindTarget(position, out var isOutside), isOutside);
    }

    private void Stage_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_dragged == null) return;

        var member = _dragged.Member;
        var target = FindTarget(e.GetPosition(Stage), out var isOutside);
        var hasMoved = _isDragging;
        EndDrag();
        Stage.ReleaseMouseCapture();

        if (!hasMoved) return;
        if (target != null) Squad.Place(member, target.Channel.Name);
        else if (isOutside) Squad.Place(member, "");
    }

    private void Lead_Click(object sender, RoutedEventArgs e)
    {
        // the menu sits next to its button in the template
        var panel = (Panel)((Button)sender).Parent;
        foreach (var child in panel.Children)
            if (child is Popup menu)
                menu.IsOpen = true;
    }

    private void Stage_LostMouseCapture(object sender, MouseEventArgs e)
    {
        EndDrag();
    }

    private void EndDrag()
    {
        _dragged = null;
        _isDragging = false;
        Ghost.Visibility = Visibility.Collapsed;
        SetTarget(null, false);
    }

    private void SetTarget(SofcomSquadRow target, bool isOutside)
    {
        if (_target != null && _target != target) _target.IsTarget = false;
        _target = target;
        if (target != null) target.IsTarget = true;
        if (DataContext is SofcomViewModel) Squad.IsTargetOutside = isOutside;
    }

    /// <summary>The group under the mouse. A name stands for the group it is in.</summary>
    private SofcomSquadRow FindTarget(Point position, out bool isOutside)
    {
        var hit = VisualTreeHelper.HitTest(Stage, position)?.VisualHit;
        isOutside = hit != null && OutsideZone.IsAncestorOf(hit);
        if (isOutside) return null;

        var row = Find(hit) switch
        {
            SofcomSquadRow r => r,
            SofcomSquadPerson p => p.Row,
            _ => null
        };
        return row is { IsGroup: true } ? row : null;
    }

    private static object Find(DependencyObject element)
    {
        for (; element is Visual; element = VisualTreeHelper.GetParent(element))
        {
            // the buttons of a row keep working
            if (element is ButtonBase) return null;
            if (element is FrameworkElement { DataContext: SofcomSquadPerson or SofcomSquadRow } found)
                return found.DataContext;
        }

        return null;
    }
}
