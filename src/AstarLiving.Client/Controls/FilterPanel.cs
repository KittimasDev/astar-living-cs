using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using AstarLiving.Client.Common;
using AstarLiving.Client.Common.Behaviors;

namespace AstarLiving.Client.Controls;

/// <summary>
/// แถบตัวกรองกึ่งกลางหน้า: สองช่องต่อแถว ตามด้วยปุ่ม "ล้างข้อมูล" และ "ค้นหา" เหมือนเว็บเดิม
///
/// Fields คั่นช่องด้วยจุลภาคและคั่นแถวด้วยอัฒภาค เช่น "house,invoice;year,month"
/// </summary>
public sealed class FilterPanel : StackPanel
{
    public static readonly DependencyProperty FieldsProperty =
        DependencyProperty.Register(nameof(Fields), typeof(string), typeof(FilterPanel),
            new PropertyMetadata(string.Empty, (d, _) => ((FilterPanel)d).Build()));

    public string Fields
    {
        get => (string)GetValue(FieldsProperty);
        set => SetValue(FieldsProperty, value);
    }

    /// <summary>ความกว้างของช่องกรองหนึ่งช่อง</summary>
    public double FieldWidth { get; set; } = 500;

    private void Build()
    {
        Children.Clear();

        foreach (var row in Fields.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var line = Line();
            foreach (var field in row.Split(',')) line.Children.Add(Field(field.Trim()));
            Children.Add(line);
        }

        var buttons = Line();
        buttons.Children.Add(Button("ล้างข้อมูล", "SecondaryButton", "ClearFiltersCommand"));
        buttons.Children.Add(Button("ค้นหา", "PrimaryButton", "SearchFiltersCommand"));
        Children.Add(buttons);
    }

    private static StackPanel Line() => new()
    {
        Orientation = Orientation.Horizontal,
        HorizontalAlignment = HorizontalAlignment.Center,
        Margin = new Thickness(0, 0, 0, 14),
    };

    private FrameworkElement Field(string name)
    {
        var element = name switch
        {
            "house" => HouseSelect(),

            "invoice" => Text("InvoiceNo", "ค้นหาเลขที่ใบแจ้งหนี้"),
            "receipt" => Text("ReceiptNo", "ค้นหาเลขที่ใบเสร็จรับเงิน"),
            "year" => YearCombo(),

            "month" => Combo("Month", "Months", "เลือกเดือน"),
            "noticeStatus" => Combo("NoticeStatus", "NoticeStatuses", "สถานะ"),
            "active" => Combo("ActiveStatus", "ActiveStatuses", "สถานะ"),
            "issueRange" => DateRange(),
            _ => throw new ArgumentException($"ไม่รู้จักช่องกรอง {name}"),
        };

        element.Width = FieldWidth;
        element.Margin = new Thickness(6, 0, 6, 0);
        return element;
    }

    /// <summary>กล่องเลือกบ้านแบบพิมพ์ค้นหาได้</summary>
    private static FrameworkElement HouseSelect()
    {
        var select = new SearchableSelect { Placeholder = "เลือกบ้านเลขที่" };
        select.SetBinding(SearchableSelect.ItemsSourceProperty, new Binding("Filters.Houses"));
        select.SetBinding(SearchableSelect.SelectedItemProperty,
            new Binding("Filters.House") { Mode = BindingMode.TwoWay });
        return select;
    }

    private static FrameworkElement YearCombo()
    {
        var combo = new ComboBox { Height = 38, SelectedValuePath = nameof(FilterChoice.Value) };
        combo.SetResourceReference(StyleProperty, "PillComboBox");
        Common.Behaviors.Placeholder.SetText(combo, "เลือกปี");
        combo.SetBinding(ItemsControl.ItemsSourceProperty, new Binding("Filters.Years"));
        combo.SetBinding(Selector.SelectedValueProperty,
            new Binding("Filters.Year") { Mode = BindingMode.TwoWay });
        return combo;
    }

    private FrameworkElement Combo(string value, string source, string placeholder)
    {
        var combo = new ComboBox { Height = 38 };
        combo.SetResourceReference(StyleProperty, "PillComboBox");
        Placeholder.SetText(combo, placeholder);

        combo.SetBinding(ItemsControl.ItemsSourceProperty, new Binding($"Filters.{source}"));
        combo.SetBinding(Selector.SelectedItemProperty,
            new Binding($"Filters.{value}") { Mode = BindingMode.TwoWay });
        return combo;
    }

    private FrameworkElement Text(string value, string placeholder)
    {
        var box = new TextBox { Height = 38 };
        box.SetResourceReference(StyleProperty, "PillTextBox");
        Placeholder.SetText(box, placeholder);
        box.SetBinding(TextBox.TextProperty, new Binding($"Filters.{value}")
        {
            Mode = BindingMode.TwoWay,
            UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged,
        });
        return box;
    }

    /// <summary>ช่วงวันที่ออกใบเสร็จ: กล่องเดียวแสดง "เริ่ม → สิ้นสุด" กดแล้วเปิดช่องเลือกวันที่</summary>
    private static FrameworkElement DateRange()
    {
        var summary = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        var binding = new MultiBinding { Converter = new RangeText() };
        binding.Bindings.Add(new Binding("Filters.IssueStart"));
        binding.Bindings.Add(new Binding("Filters.IssueEnd"));
        summary.SetBinding(TextBlock.TextProperty, binding);

        var face = new Border
        {
            CornerRadius = new CornerRadius(19),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(14, 0, 14, 0),
            Background = System.Windows.Media.Brushes.White,
            Child = summary,
            Cursor = System.Windows.Input.Cursors.Hand,
        };
        face.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");

        var pickers = new StackPanel { Margin = new Thickness(14) };

        foreach (var (label, property) in new[] { ("วันที่ออกใบเสร็จเริ่มต้น", "IssueStart"), ("วันที่ออกใบเสร็จสิ้นสุด", "IssueEnd") })
        {
            var caption = new TextBlock { Text = label, Margin = new Thickness(0, 4, 0, 4) };
            caption.SetResourceReference(StyleProperty, "FieldLabel");

            var picker = new ThaiDatePicker();
            picker.SetBinding(ThaiDatePicker.SelectedDateProperty,
                new Binding($"Filters.{property}") { Mode = BindingMode.TwoWay });

            pickers.Children.Add(caption);
            pickers.Children.Add(picker);
        }

        var frame = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Child = pickers };
        frame.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
        frame.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");

        var popup = new Popup { PlacementTarget = face, Placement = PlacementMode.Bottom, StaysOpen = false, Child = frame };
        face.MouseLeftButtonUp += (_, _) => popup.IsOpen = true;

        var host = new Grid { Height = 38 };
        host.Children.Add(face);
        host.Children.Add(popup);
        return host;
    }

    private sealed class RangeText : IMultiValueConverter
    {
        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
        {
            var start = values[0] as DateTime?;
            var end = values[1] as DateTime?;

            return start is null && end is null
                ? "วันที่ออกใบเสร็จเริ่มต้น  →  วันที่ออกใบเสร็จสิ้นสุด"
                : $"{Show(start)}  →  {Show(end)}";
        }

        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();

        private static string Show(DateTime? date) =>
            date is { } value ? ThaiFormat.DocumentDate(DateOnly.FromDateTime(value)) : "-";
    }

    private static Button Button(string text, string style, string command)
    {
        var button = new Button { Content = text, Width = 150, Height = 38, Margin = new Thickness(6, 0, 6, 0) };
        button.SetResourceReference(StyleProperty, style);
        button.SetBinding(ButtonBase.CommandProperty, new Binding(command));
        return button;
    }
}
