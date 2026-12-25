using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace AstarLiving.Client.Common.Behaviors;

/// <summary>
/// กดหัวคอลัมน์แล้วให้เครื่องแม่ข่ายเรียงให้ (ทั้งชุด ไม่ใช่เฉพาะหน้าที่เห็น)
/// SortMemberPath ของคอลัมน์คือชื่อ order_field ที่ API รับ
/// </summary>
public static class ServerSort
{
    public static readonly DependencyProperty CommandProperty =
        DependencyProperty.RegisterAttached("Command", typeof(ICommand), typeof(ServerSort),
            new PropertyMetadata(null, OnCommandChanged));

    public static void SetCommand(DependencyObject target, ICommand? value) => target.SetValue(CommandProperty, value);

    public static ICommand? GetCommand(DependencyObject target) => (ICommand?)target.GetValue(CommandProperty);

    private static void OnCommandChanged(DependencyObject target, DependencyPropertyChangedEventArgs e)
    {
        if (target is not DataGrid grid) return;

        grid.Sorting -= OnSorting;
        grid.Sorting += OnSorting;
    }

    private static void OnSorting(object sender, DataGridSortingEventArgs e)
    {
        var grid = (DataGrid)sender;
        e.Handled = true;

        // ลำดับเดียวกับ ListPageViewModel: น้อยไปมาก → มากไปน้อย → ไม่เรียง
        ListSortDirection? next = e.Column.SortDirection switch
        {
            null => ListSortDirection.Ascending,
            ListSortDirection.Ascending => ListSortDirection.Descending,
            _ => null,
        };

        foreach (var column in grid.Columns) column.SortDirection = null;
        e.Column.SortDirection = next;

        GetCommand(grid)?.Execute(e.Column.SortMemberPath);
    }
}
