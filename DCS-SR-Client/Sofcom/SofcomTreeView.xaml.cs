using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Ciribob.DCS.SimpleRadio.Standalone.Client.Sofcom;

/// <summary>Draws the organisation chart, and handles dragging the boxes.</summary>
public partial class SofcomTreeView : UserControl
{
    private const double BoxWidth = 176;
    private const double BoxHeight = 66;
    private const double GapX = 16;
    private const double GapY = 20; // room for the line between a box and what is under it
    private const double StackGap = 6;
    private const double GroupHeight = 30;

    private readonly Dictionary<int, FrameworkElement> _boxes = new();
    private readonly HashSet<int> _stacked = new();
    private int _dragged;
    private bool _isDragging;
    private (int Parent, int? Next)? _landing;
    private Point _start;
    private SofcomViewModel _viewModel;

    public SofcomTreeView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is not SofcomViewModel viewModel || viewModel == _viewModel) return;
            _viewModel = viewModel;
            _viewModel.Tree.LayoutChanged += Draw;
            _viewModel.Tree.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(SofcomTreeViewModel.IsEditing)) Draw();
            };
            Draw();
        };
    }

    private static SofcomProfile Profile => SofcomTable.Instance.Shown;
    private bool IsEditing => _viewModel.Tree.IsEditing;

    // ---- drawing ----

    private void Draw()
    {
        TreePanel.Children.Clear();
        AsidePanel.Children.Clear();
        _boxes.Clear();
        _stacked.Clear();
        _viewModel.Tree.Groups.Clear();

        foreach (var channel in SofcomTree.Children(Profile, SofcomTree.Aside))
        {
            var box = CreateBox(channel);
            box.Margin = new Thickness(0, 0, 0, StackGap);
            _stacked.Add(channel);
            AsidePanel.Children.Add(box);
        }

        var x = 0.0;
        var height = 0.0;
        foreach (var root in SofcomTree.Children(Profile, SofcomTree.Top))
        {
            var size = Measure(root, 0);
            Place(root, 0, x, 0);
            x += size.Width + GapX;
            height = Math.Max(height, size.Height);
        }

        TreePanel.Width = Math.Max(BoxWidth, x - GapX);
        TreePanel.Height = Math.Max(BoxHeight, height);
        AsideZone.Visibility = AsidePanel.Children.Count > 0 || IsEditing ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>The last level is a column under its leader, everything above is side by side.</summary>
    private static bool IsStack(List<int> children, int depth)
    {
        return children.Count > 0 && (depth >= 2 || children.Count > 4) &&
               children.All(c => SofcomTree.Children(Profile, c).Count == 0);
    }

    private bool HasGroup(int channel)
    {
        var children = SofcomTree.Children(Profile, channel);
        return !IsEditing && children.Count > 0 && children.Count < SofcomTalk.MaxChannels &&
               children.All(c => SofcomTree.Children(Profile, c).Count == 0);
    }

    private Size Measure(int channel, int depth)
    {
        var children = SofcomTree.Children(Profile, channel);
        var group = HasGroup(channel) ? GroupHeight + StackGap : 0;
        if (children.Count == 0) return new Size(BoxWidth, BoxHeight);

        if (IsStack(children, depth))
            return new Size(BoxWidth,
                BoxHeight + GapY + children.Count * (BoxHeight + StackGap) - StackGap + group);

        var sizes = children.Select(c => Measure(c, depth + 1)).ToList();
        return new Size(Math.Max(BoxWidth, sizes.Sum(s => s.Width) + GapX * (sizes.Count - 1)),
            BoxHeight + GapY + sizes.Max(s => s.Height) + group);
    }

    private void Place(int channel, int depth, double left, double top)
    {
        var size = Measure(channel, depth);
        var center = left + size.Width / 2;
        var children = SofcomTree.Children(Profile, channel);
        var childTop = top + BoxHeight + GapY;

        Put(CreateBox(channel), center - BoxWidth / 2, top);
        if (children.Count == 0) return;

        if (IsStack(children, depth))
        {
            Line(center - 1, top + BoxHeight, 2, GapY);
            foreach (var child in children)
            {
                _stacked.Add(child);
                Put(CreateBox(child), center - BoxWidth / 2, childTop);
                childTop += BoxHeight + StackGap;
            }
        }
        else
        {
            var sizes = children.Select(c => Measure(c, depth + 1)).ToList();
            var x = center - (sizes.Sum(s => s.Width) + GapX * (sizes.Count - 1)) / 2;
            var centers = new List<double>();

            for (var i = 0; i < children.Count; i++)
            {
                centers.Add(x + sizes[i].Width / 2);
                Place(children[i], depth + 1, x, childTop);
                Line(centers[i] - 1, childTop - GapY / 2, 2, GapY / 2);
                x += sizes[i].Width + GapX;
            }

            Line(center - 1, top + BoxHeight, 2, GapY / 2);
            Line(centers[0] - 1, childTop - GapY / 2 - 1, centers[^1] - centers[0] + 2, 2);
            childTop += sizes.Max(s => s.Height) + StackGap;
        }

        if (!HasGroup(channel)) return;

        var group = new SofcomGroup(_viewModel.Live.Channels[channel - 1].ShortName, children.Prepend(channel), _viewModel.Live);
        _viewModel.Tree.Groups.Add(group);
        Put(new ContentControl { Content = group, ContentTemplate = (DataTemplate)Resources["GroupButton"], Focusable = false },
            center - BoxWidth / 2, childTop);
    }

    private FrameworkElement CreateBox(int channel)
    {
        var box = new ContentControl
        {
            Content = _viewModel.Live.Channels[channel - 1],
            ContentTemplate = (DataTemplate)Resources[IsEditing ? "EditBox" : "Box"],
            Focusable = false,
            HorizontalAlignment = HorizontalAlignment.Left,
            Tag = channel
        };
        _boxes[channel] = box;
        return box;
    }

    private void Put(UIElement element, double left, double top)
    {
        Canvas.SetLeft(element, left);
        Canvas.SetTop(element, top);
        TreePanel.Children.Add(element);
    }

    private void Line(double left, double top, double width, double height)
    {
        Put(new Rectangle { Width = width, Height = height, Fill = (Brush)Resources["SfSand"] ?? Brushes.Tan }, left, top);
    }

    // ---- mouse ----

    private void Stage_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        // the buttons and the text fields of a box keep working
        for (var o = e.OriginalSource as DependencyObject; o != null && o != Stage; o = VisualTreeHelper.GetParent(o))
        {
            if (o is ButtonBase or TextBoxBase or ScrollBar) return;
            if (o is not ContentControl { Tag: int channel }) continue;

            _viewModel.Tree.Selected = _viewModel.Live.Channels[channel - 1];
            if (!IsEditing) return;

            // leaves the field being typed in, which saves it
            Keyboard.ClearFocus();
            _dragged = channel;
            _start = e.GetPosition(Stage);
            Stage.CaptureMouse();
            e.Handled = true;
            return;
        }
    }

    private void Stage_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_dragged == 0) return;

        var position = e.GetPosition(Stage);
        if (!_isDragging && (position - _start).Length < 5) return;

        _isDragging = true;
        ShowDrag(position);
    }

    private void Stage_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_dragged == 0) return;

        var channel = _dragged;
        var landing = _isDragging ? _landing : null;
        EndDrag();
        Stage.ReleaseMouseCapture();
        if (landing is { } place) _viewModel.Tree.Move(channel, place.Parent, place.Next);
    }

    private void Stage_LostMouseCapture(object sender, MouseEventArgs e)
    {
        EndDrag();
    }

    private void EndDrag()
    {
        _dragged = 0;
        _isDragging = false;
        _landing = null;
        Ghost.Visibility = Visibility.Collapsed;
        Target.Visibility = Visibility.Collapsed;
    }

    private void ShowDrag(Point position)
    {
        GhostText.Text = _viewModel.Live.Channels[_dragged - 1].ShortName;
        Ghost.Visibility = Visibility.Visible;
        Canvas.SetLeft(Ghost, position.X + 12);
        Canvas.SetTop(Ghost, position.Y + 8);

        _landing = FindLanding(_dragged, position, out var mark);
        Target.Visibility = _landing == null ? Visibility.Collapsed : Visibility.Visible;
        if (_landing == null) return;

        Canvas.SetLeft(Target, mark.X);
        Canvas.SetTop(Target, mark.Y);
        Target.Width = mark.Width;
        Target.Height = mark.Height;
    }

    /// <summary>The middle of a box means under it, its edges mean beside it.</summary>
    private (int Parent, int? Next)? FindLanding(int dragged, Point position, out Rect mark)
    {
        mark = Rect.Empty;

        foreach (var (channel, box) in _boxes)
        {
            var bounds = Bounds(box);
            if (!bounds.Contains(position)) continue;
            if (channel == dragged) return null;

            var parent = SofcomTree.ParentOf(Profile, channel);
            var isColumn = _stacked.Contains(channel);
            var along = isColumn
                ? (position.Y - bounds.Top) / bounds.Height
                : (position.X - bounds.Left) / bounds.Width;

            // nothing goes under a channel that is aside
            var edge = parent == SofcomTree.Aside ? 0.5 : 0.25;

            if (along >= edge && along <= 1 - edge && parent != SofcomTree.Aside)
            {
                mark = bounds;
                return (channel, null);
            }

            var isBefore = along < 0.5;
            mark = isColumn
                ? new Rect(bounds.Left, (isBefore ? bounds.Top : bounds.Bottom) - 3, bounds.Width, 6)
                : new Rect((isBefore ? bounds.Left : bounds.Right) - 3, bounds.Top, 6, bounds.Height);
            if (isBefore) return (parent, channel);

            var siblings = SofcomTree.Children(Profile, parent).Where(n => n != dragged).ToList();
            var after = siblings.IndexOf(channel) + 1;
            return (parent, after < siblings.Count ? siblings[after] : null);
        }

        foreach (var (zone, parent) in new[] { (AsideZone, SofcomTree.Aside), (TreeZone, SofcomTree.Top) })
        {
            var bounds = Bounds(zone);
            if (!bounds.Contains(position)) continue;
            mark = bounds;
            return (parent, null);
        }

        return null;
    }

    private Rect Bounds(FrameworkElement element)
    {
        return element.TransformToVisual(Stage).TransformBounds(new Rect(element.RenderSize));
    }

    // Enter confirms a name or a frequency, Escape gives the old one back
    private void Field_KeyDown(object sender, KeyEventArgs e)
    {
        SofcomWindow.ConfirmField(sender, e);
    }
}
