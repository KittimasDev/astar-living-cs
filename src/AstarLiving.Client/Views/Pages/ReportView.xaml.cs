using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using AstarLiving.Client.ViewModels.Pages;

namespace AstarLiving.Client.Views.Pages;

public partial class ReportView : UserControl
{
    public ReportView()
    {
        InitializeComponent();
        ReportGrid.Columns.CollectionChanged += OnColumnsChanged;
    }

    /// <summary>เปิดให้เรียงเฉพาะคอลัมน์ที่เว็บเดิมเรียงได้</summary>
    private void OnColumnsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        foreach (var column in e.NewItems?.OfType<DataGridTextColumn>() ?? [])
        {
            column.CanUserSort = Find(column)?.Sort is not null;
        }
    }

    /// <summary>คอลัมน์ผูกด้วยตัวทำดัชนี "[key]" จึงแกะคีย์กลับมาจากเส้นทางผูก</summary>
    private ReportColumn? Find(DataGridColumn column)
    {
        if (DataContext is not ReportPageViewModel model) return null;
        if (column is not DataGridTextColumn { Binding: Binding binding }) return null;

        var key = binding.Path.Path.Trim('[', ']');
        return model.SelectedTab.Columns.FirstOrDefault(c => c.Key == key);
    }

    private async void OnSorting(object sender, DataGridSortingEventArgs e)
    {
        e.Handled = true;

        if (DataContext is not ReportPageViewModel model || Find(e.Column) is not { Sort: not null } column) return;

        var direction = await model.SortByAsync(column);

        foreach (var other in ReportGrid.Columns) other.SortDirection = null;

        e.Column.SortDirection = direction switch
        {
            "ASC" => ListSortDirection.Ascending,
            "DESC" => ListSortDirection.Descending,
            _ => null,
        };
    }

    private void OnExportClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { ContextMenu: { } menu } button) return;

        menu.DataContext = DataContext;
        menu.PlacementTarget = button;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen = true;
    }
}
