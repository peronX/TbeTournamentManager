using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using TbeTournamentManager.Wpf.ViewModels;

namespace TbeTournamentManager.Wpf.Views
{
    public partial class AdminWindow : Window
    {
        /// <summary>Datenformat beim Ziehen von Audiodateien zwischen den Listen.</summary>
        private const string TrackDragFormat = "TbeAudioTracks";

        private sealed record TrackDrag(bool FromPlaylist, List<AudioTrackViewModel> Tracks);

        private Point _dragStart;
        private ListBoxItem? _pressedItem;
        private bool _keepSelection;

        public AdminWindow()
        {
            InitializeComponent();

            // nie höher als der Bildschirm, auf dem das Fenster steht – sonst scrollt der Inhalt
            SourceInitialized += (_, _) => FitToScreen();
            SizeChanged += (_, _) => FitToScreen();
            LocationChanged += (_, _) => FitToScreen();
        }

        // ---------------------------------------------------------------- an den Bildschirm anpassen

        private bool _fitting;

        /// <summary>
        /// Begrenzt die Höhe auf den Arbeitsbereich (ohne Taskleiste) des Bildschirms, auf dem das Fenster bzw. das
        /// Hauptfenster steht, und schiebt das Fenster ganz auf diesen Bildschirm. Bei mehreren Bildschirmen
        /// (z. B. Laptop und Fernseher) zählt der tatsächliche Bildschirm, nicht der Hauptbildschirm.
        /// </summary>
        private void FitToScreen()
        {
            if (_fitting || WindowState != WindowState.Normal)
                return;

            var work = GetWorkArea();
            if (work == null)
                return;

            try
            {
                _fitting = true;
                Rect area = work.Value;

                if (Math.Abs(MaxHeight - area.Height) > 0.5)
                    MaxHeight = area.Height;

                double height = Math.Min(ActualHeight > 0 ? ActualHeight : Height, area.Height);
                if (double.IsNaN(height) || height <= 0)
                    return;

                if (Top + height > area.Bottom)
                    Top = Math.Max(area.Top, area.Bottom - height);
                if (Top < area.Top)
                    Top = area.Top;
            }
            finally
            {
                _fitting = false;
            }
        }

        /// <summary>Arbeitsbereich des Bildschirms in WPF-Einheiten, oder null.</summary>
        private Rect? GetWorkArea()
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero && Owner != null)
                hwnd = new WindowInteropHelper(Owner).Handle;
            if (hwnd == IntPtr.Zero)
                return SystemParameters.WorkArea;

            IntPtr monitor = MonitorFromWindow(hwnd, MonitorDefaultToNearest);
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info))
                return SystemParameters.WorkArea;

            // Pixel → WPF-Einheiten (Windows-Skalierung)
            var source = PresentationSource.FromVisual(this) ?? (Owner != null ? PresentationSource.FromVisual(Owner) : null);
            Matrix toDip = source?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
            Point topLeft = toDip.Transform(new Point(info.Work.Left, info.Work.Top));
            Point bottomRight = toDip.Transform(new Point(info.Work.Right, info.Work.Bottom));
            return new Rect(topLeft, bottomRight);
        }

        private const int MonitorDefaultToNearest = 2;

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRect
        {
            public int Left, Top, Right, Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MonitorInfo
        {
            public int Size;
            public NativeRect Monitor;
            public NativeRect Work;
            public int Flags;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr hwnd, int flags);

        [DllImport("user32.dll")]
        private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

        /// <summary>
        /// Mausrad über den Musiklisten: sind diese schon am Anfang bzw. Ende (oder ohne eigene Bildlaufleiste),
        /// scrollt stattdessen die ganze Einstellung.
        /// </summary>
        private void Window_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (RootScroll.ScrollableHeight <= 0)
                return;

            for (var d = e.OriginalSource as DependencyObject; d != null && d != RootScroll; d = GetParent(d))
            {
                if (d is ScrollViewer inner && inner.ScrollableHeight > 0)
                {
                    bool up = e.Delta > 0;
                    if (up ? inner.VerticalOffset > 0 : inner.VerticalOffset < inner.ScrollableHeight)
                        return; // die Liste kann selbst noch scrollen
                    break;
                }
            }

            RootScroll.ScrollToVerticalOffset(RootScroll.VerticalOffset - e.Delta);
            e.Handled = true;
        }

        private static DependencyObject? GetParent(DependencyObject d) =>
            d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);

        private AdminViewModel? ViewModel => DataContext as AdminViewModel;

        // Inhalt beim Fokussieren markieren (vorher tbCountRounds_Click / tbRoundTime_Click)
        private void SelectAll_OnFocus(object sender, KeyboardFocusChangedEventArgs e)
        {
            if (sender is TextBox textBox)
                textBox.SelectAll();
        }

        private static List<AudioTrackViewModel> Selected(ListBox box) => box.SelectedItems.Cast<AudioTrackViewModel>().ToList();

        // ---------------------------------------------------------------- Tastatur und Doppelklick

        private void AvailableBox_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (ItemUnder(AvailableBox, e.OriginalSource) != null)
                ViewModel?.AddToPlaylist(Selected(AvailableBox));
        }

        private void AvailableBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key is Key.Enter or Key.Right)
            {
                ViewModel?.AddToPlaylist(Selected(AvailableBox));
                e.Handled = true;
            }
        }

        private void AvailableSearch_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                ViewModel?.AddAllTracksCommand.Execute(null);
                e.Handled = true;
            }
            else if (e.Key == Key.Down && AvailableBox.Items.Count > 0)
            {
                AvailableBox.SelectedIndex = 0;
                (AvailableBox.ItemContainerGenerator.ContainerFromIndex(0) as ListBoxItem)?.Focus();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape && ViewModel is { AvailableSearch.Length: > 0 } vm)
            {
                vm.AvailableSearch = string.Empty;
                e.Handled = true;
            }
        }

        private void ClearAvailableSearch_Click(object sender, RoutedEventArgs e)
        {
            if (ViewModel != null)
                ViewModel.AvailableSearch = string.Empty;
            AvailableSearchBox.Focus();
        }

        /// <summary>Doppelklick in der Reihenfolge: anhören.</summary>
        private void PlaylistBox_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (ItemUnder(PlaylistBox, e.OriginalSource)?.DataContext is AudioTrackViewModel track)
                ViewModel?.PreviewAudioTrackCommand.Execute(track);
        }

        private void PlaylistBox_KeyDown(object sender, KeyEventArgs e)
        {
            var vm = ViewModel;
            if (vm == null)
                return;

            // Alt+Pfeil kommt als SystemKey an
            Key key = e.Key == Key.System ? e.SystemKey : e.Key;
            bool alt = Keyboard.Modifiers.HasFlag(ModifierKeys.Alt);

            if (key is Key.Delete or Key.Back or Key.Left && !alt)
            {
                int index = PlaylistBox.SelectedIndex;
                vm.RemoveFromPlaylist(Selected(PlaylistBox));
                if (PlaylistBox.Items.Count > 0)
                    PlaylistBox.SelectedIndex = Math.Min(Math.Max(index, 0), PlaylistBox.Items.Count - 1);
                e.Handled = true;
            }
            else if (alt && key is Key.Up or Key.Down)
            {
                var selected = PlaylistBox.SelectedItems.Cast<object>().ToList();
                (key == Key.Up ? vm.MoveTracksUpCommand : vm.MoveTracksDownCommand).Execute(PlaylistBox.SelectedItems);
                Reselect(PlaylistBox, selected);
                e.Handled = true;
            }
        }

        /// <summary>Nach dem Verschieben bleibt die Markierung auf denselben Einträgen.</summary>
        private static void Reselect(ListBox box, List<object> items)
        {
            box.SelectedItems.Clear();
            foreach (var item in items)
                box.SelectedItems.Add(item);
            if (items.Count > 0)
                box.ScrollIntoView(items[0]);
        }

        // ---------------------------------------------------------------- Ziehen & Ablegen

        private void TrackItem_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            _pressedItem = sender as ListBoxItem;
            _dragStart = e.GetPosition(this);
            _keepSelection = false;

            // Klick auf einen schon markierten Eintrag (ohne Strg/Umschalt): Mehrfachauswahl fürs Ziehen behalten
            if (_pressedItem is { IsSelected: true } && Keyboard.Modifiers == ModifierKeys.None
                && ItemsControl.ItemsControlFromItemContainer(_pressedItem) is ListBox { SelectedItems.Count: > 1 }
                && !IsInsideButton(e.OriginalSource))
            {
                _keepSelection = true;
                e.Handled = true;
            }
        }

        private void TrackItem_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            // kein Ziehen daraus geworden: jetzt doch nur diesen Eintrag markieren
            if (_keepSelection && sender is ListBoxItem item && ItemsControl.ItemsControlFromItemContainer(item) is ListBox box)
            {
                box.SelectedItems.Clear();
                item.IsSelected = true;
                item.Focus();
            }

            _keepSelection = false;
            _pressedItem = null;
        }

        private void TrackItem_PreviewMouseMove(object sender, MouseEventArgs e)
        {
            if (e.LeftButton != MouseButtonState.Pressed || _pressedItem == null || !ReferenceEquals(sender, _pressedItem))
                return;

            Vector moved = e.GetPosition(this) - _dragStart;
            if (Math.Abs(moved.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(moved.Y) < SystemParameters.MinimumVerticalDragDistance)
                return;

            if (ItemsControl.ItemsControlFromItemContainer(_pressedItem) is not ListBox box)
                return;

            if (!_pressedItem.IsSelected)
            {
                box.SelectedItems.Clear();
                _pressedItem.IsSelected = true;
            }

            var tracks = Selected(box);
            _keepSelection = false;
            _pressedItem = null;

            if (tracks.Count == 0)
                return;

            var data = new DataObject(TrackDragFormat, new TrackDrag(ReferenceEquals(box, PlaylistBox), tracks));
            DragDrop.DoDragDrop(box, data, DragDropEffects.Move);
            ClearDropMarks();
        }

        private void PlaylistBox_DragOver(object sender, DragEventArgs e)
        {
            if (e.Data.GetData(TrackDragFormat) is not TrackDrag)
            {
                e.Effects = DragDropEffects.None;
                e.Handled = true;
                return;
            }

            e.Effects = DragDropEffects.Move;
            AutoScroll(PlaylistBox, e);

            int index = DropIndex(e);
            ClearDropMarks();
            var vm = ViewModel;
            if (vm != null && vm.PlaylistTracks.Count > 0)
            {
                if (index < vm.PlaylistTracks.Count)
                    vm.PlaylistTracks[index].IsDropTarget = true;
                else
                    vm.PlaylistTracks[^1].IsDropAfter = true;
            }

            e.Handled = true;
        }

        private void PlaylistBox_DragLeave(object sender, DragEventArgs e) => ClearDropMarks();

        private void PlaylistBox_Drop(object sender, DragEventArgs e)
        {
            ClearDropMarks();
            if (e.Data.GetData(TrackDragFormat) is not TrackDrag drag || ViewModel is not { } vm)
                return;

            int index = DropIndex(e);
            if (drag.FromPlaylist)
                vm.MoveInPlaylist(drag.Tracks, index);
            else
                vm.AddToPlaylist(drag.Tracks, index);

            Reselect(PlaylistBox, drag.Tracks.Cast<object>().ToList());
            PlaylistBox.Focus();
            e.Handled = true;
        }

        private void AvailableBox_DragOver(object sender, DragEventArgs e)
        {
            // nur aus der Reihenfolge zurück nach links ablegen
            e.Effects = e.Data.GetData(TrackDragFormat) is TrackDrag { FromPlaylist: true } ? DragDropEffects.Move : DragDropEffects.None;
            e.Handled = true;
        }

        private void AvailableBox_Drop(object sender, DragEventArgs e)
        {
            if (e.Data.GetData(TrackDragFormat) is TrackDrag { FromPlaylist: true } drag)
                ViewModel?.RemoveFromPlaylist(drag.Tracks);
            e.Handled = true;
        }

        /// <summary>Einfügeposition in der Reihenfolge: vor dem Eintrag unter der Maus (obere Hälfte) bzw. danach.</summary>
        private int DropIndex(DragEventArgs e)
        {
            var hit = PlaylistBox.InputHitTest(e.GetPosition(PlaylistBox)) as DependencyObject;
            var item = ItemUnder(PlaylistBox, hit);
            if (item == null)
                return PlaylistBox.Items.Count;

            int index = PlaylistBox.ItemContainerGenerator.IndexFromContainer(item);
            return e.GetPosition(item).Y > item.ActualHeight / 2 ? index + 1 : index;
        }

        private void ClearDropMarks()
        {
            if (ViewModel == null)
                return;
            foreach (var track in ViewModel.PlaylistTracks)
                track.IsDropTarget = track.IsDropAfter = false;
        }

        /// <summary>Beim Ziehen an den oberen/unteren Rand der Liste weiterblättern.</summary>
        private static void AutoScroll(ListBox box, DragEventArgs e)
        {
            if (FindChild<ScrollViewer>(box) is not { } scroll)
                return;

            const double edge = 28;
            double y = e.GetPosition(box).Y;
            if (y < edge)
                scroll.LineUp();
            else if (y > box.ActualHeight - edge)
                scroll.LineDown();
        }

        // ---------------------------------------------------------------- Hilfen

        private static ListBoxItem? ItemUnder(ListBox box, object? source)
        {
            var current = source as DependencyObject;
            while (current != null && !ReferenceEquals(current, box))
            {
                if (current is ListBoxItem item)
                    return item;
                current = current is Visual or System.Windows.Media.Media3D.Visual3D
                    ? VisualTreeHelper.GetParent(current)
                    : LogicalTreeHelper.GetParent(current);
            }
            return null;
        }

        private static bool IsInsideButton(object? source)
        {
            var current = source as DependencyObject;
            while (current != null && current is not ListBoxItem)
            {
                if (current is ButtonBase)
                    return true;
                current = current is Visual ? VisualTreeHelper.GetParent(current) : LogicalTreeHelper.GetParent(current);
            }
            return false;
        }

        private static T? FindChild<T>(DependencyObject parent) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is T match)
                    return match;
                if (FindChild<T>(child) is { } found)
                    return found;
            }
            return null;
        }
    }
}
