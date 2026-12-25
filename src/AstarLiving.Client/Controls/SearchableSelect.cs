using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using AstarLiving.Client.Common.Behaviors;
using AstarLiving.Shared.Contracts;

namespace AstarLiving.Client.Controls;

/// <summary>กล่องเลือกที่พิมพ์เพื่อค้นหาได้ เหมือน Select showSearch ของเว็บเดิม</summary>
public sealed class SearchableSelect : Grid
{
    public static readonly DependencyProperty ItemsSourceProperty =
        DependencyProperty.Register(nameof(ItemsSource), typeof(IEnumerable<OptionItem>), typeof(SearchableSelect));

    public static readonly DependencyProperty SelectedItemProperty =
        DependencyProperty.Register(nameof(SelectedItem), typeof(OptionItem), typeof(SearchableSelect),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
                (d, _) => ((SearchableSelect)d).ShowSelected()));

    private readonly TextBox _box = new() { Height = 38 };
    private readonly ListBox _list = new() { DisplayMemberPath = nameof(OptionItem.Label), MaxHeight = 260 };
    private readonly Popup _popup;
    private bool _syncing;

    public SearchableSelect()
    {
        _box.SetResourceReference(StyleProperty, "PillTextBox");
        _list.SetResourceReference(Control.BackgroundProperty, "SurfaceBrush");
        _list.SetResourceReference(Control.BorderBrushProperty, "BorderBrush");

        _popup = new Popup { PlacementTarget = _box, Placement = PlacementMode.Bottom, StaysOpen = true, Child = _list };
        Children.Add(_box);
        Children.Add(_popup);

        _box.TextChanged += OnTextChanged;
        _box.GotKeyboardFocus += (_, _) => Open(string.Empty);
        _box.PreviewMouseLeftButtonUp += (_, _) => { if (!_popup.IsOpen) Open(string.Empty); };
        _box.PreviewKeyDown += OnKeyDown;
        _box.LostKeyboardFocus += (_, _) =>
        {
            if (_popup.IsMouseOver) return;
            _popup.IsOpen = false;
            ShowSelected();
        };

        // เลือกเองจากตำแหน่งที่คลิก เพื่อไม่ให้รายการแย่งโฟกัสจากช่องพิมพ์
        _list.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (e.OriginalSource is not DependencyObject source) return;
            if (ItemsControl.ContainerFromElement(_list, source) is not ListBoxItem item) return;

            Pick(item.DataContext as OptionItem);
            e.Handled = true;
        };
    }

    public IEnumerable<OptionItem>? ItemsSource
    {
        get => (IEnumerable<OptionItem>?)GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    public OptionItem? SelectedItem
    {
        get => (OptionItem?)GetValue(SelectedItemProperty);
        set => SetValue(SelectedItemProperty, value);
    }

    public string Placeholder
    {
        get => Common.Behaviors.Placeholder.GetText(_box);
        set => Common.Behaviors.Placeholder.SetText(_box, value);
    }

    private void ShowSelected()
    {
        if (_syncing) return;

        _syncing = true;
        _box.Text = SelectedItem?.Label ?? string.Empty;
        _syncing = false;
    }

    private void Open(string search)
    {
        _list.ItemsSource = (ItemsSource ?? [])
            .Where(o => o.Label.Contains(search, StringComparison.OrdinalIgnoreCase))
            .ToList();
        _list.Width = ActualWidth;
        _popup.IsOpen = true;
    }

    private void OnTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_syncing) return;

        var text = _box.Text.Trim();

        _syncing = true;
        // ค่าที่เลือกต้องตรงกับข้อความที่เห็นเสมอ พิมพ์ไม่ครบถือว่ายังไม่ได้เลือก
        SetCurrentValue(SelectedItemProperty,
            (ItemsSource ?? []).FirstOrDefault(o => string.Equals(o.Label, text, StringComparison.OrdinalIgnoreCase)));
        _syncing = false;

        Open(text);
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Down or Key.Up)
        {
            if (!_popup.IsOpen) Open(string.Empty);

            var next = _list.SelectedIndex + (e.Key == Key.Down ? 1 : -1);
            _list.SelectedIndex = Math.Clamp(next, 0, Math.Max(_list.Items.Count - 1, 0));
            _list.ScrollIntoView(_list.SelectedItem);
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && _popup.IsOpen)
        {
            Pick(_list.SelectedItem as OptionItem ?? _list.Items.OfType<OptionItem>().FirstOrDefault());
            e.Handled = true;
        }
        else if (e.Key is Key.Escape or Key.Tab)
        {
            _popup.IsOpen = false;
        }
    }

    private void Pick(OptionItem? option)
    {
        if (option is not null) SetCurrentValue(SelectedItemProperty, option);
        ShowSelected();
        _popup.IsOpen = false;
    }
}
