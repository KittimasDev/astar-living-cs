using System.Collections.ObjectModel;
using System.Globalization;
using AstarLiving.Client.Common;
using AstarLiving.Client.Services;
using AstarLiving.Domain.Enums;
using AstarLiving.Shared.Contracts;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AstarLiving.Client.ViewModels.Pages;

/// <summary>แถวในตารางใบทวงถาม ห่อข้อมูลจาก API เพิ่มสถานะการติ๊กเลือก</summary>
public sealed partial class CollectionNoticeRow(CollectionNoticeResponse notice) : ObservableObject
{
    public CollectionNoticeResponse Notice { get; } = notice;

    [ObservableProperty]
    private bool _isSelected;

    public int Id => Notice.Id;

    public string HouseNo => Notice.Resident?.HouseNo ?? "-";

    public string FullName => Notice.Resident?.FullName ?? "-";

    public string PeriodText => ThaiFormat.MonthYear(Notice.Month, Notice.Year);

    public string MonthText => Notice.Month is >= 1 and <= 12 ? ThaiFormat.ShortMonths[Notice.Month - 1] : "-";

    public string YearText => Notice.Year.ToString();

    public string NoticeTypeText => Notice.NoticesType == NoticeType.FINE ? "ค่าเบี้ยปรับ" : "ค่าทวงถาม";

    public string NoticeDateText => ThaiFormat.DocumentDate(Notice.NoticeDate);

    public string FeeText => ThaiFormat.Money2(Notice.FeeAmount);

    public string StatusText => Notice.Status switch
    {
        NoticeStatus.PAID => "ชำระเงินแล้ว",
        NoticeStatus.CANCELLED => "ยกเลิกแล้ว",
        _ => "ยังไม่ชำระ",
    };

    public bool IsPaid => Notice.Status == NoticeStatus.PAID;

    public bool IsCancelled => Notice.Status == NoticeStatus.CANCELLED;
}

/// <summary>
/// ใบทวงถาม — พอร์ตจาก CollectionNoticeContent.tsx
/// เลือกได้หลายแถวแล้วสั่งพิมพ์รวมเป็นไฟล์เดียว ตรงกับพฤติกรรมของเว็บเดิม
/// </summary>
public sealed partial class CollectionNoticePageViewModel(
    ApiClient api,
    AuthSession session,
    DialogService dialogs,
    DocumentService documents) : ListPageViewModel<CollectionNoticeRow>(api, session, dialogs)
{
    public override string Title => "ใบทวงถาม";

    protected override bool UsesHouseFilter => true;

    public ObservableCollection<CollectionNoticeRow> SelectedRows { get; } = [];

    public bool HasSelection => Items.Any(r => r.IsSelected);

    protected override async Task<PagedResult<CollectionNoticeRow>> FetchAsync(CancellationToken ct)
    {
        if (ProjectId is null) return PagedResult<CollectionNoticeRow>.Empty;

        var path = new QueryBuilder($"api/v1/projects/{ProjectId}/collections")
            .Add("page", Page)
            .Add("limit", PageSize)
            .Add("resident_id", Filters.Applied.ResidentId)
            .Add("status", Filters.Applied.NoticeStatus)
            .Add("year", Filters.Applied.Year)
            .Add("month", Filters.Applied.Month)
            .Add("order_field", OrderField)
            .Add("order_type", OrderType);

        var result = await Api.GetPagedAsync<CollectionNoticeResponse>(path, ct);

        var rows = result.Items.Select(n =>
        {
            var row = new CollectionNoticeRow(n);
            row.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(CollectionNoticeRow.IsSelected)) OnPropertyChanged(nameof(HasSelection));
            };
            return row;
        }).ToList();

        OnPropertyChanged(nameof(HasSelection));

        return new PagedResult<CollectionNoticeRow>(rows, result.Page);
    }

    [RelayCommand]
    private Task ViewAsync(CollectionNoticeRow? row) =>
        row is null
            ? Task.CompletedTask
            : documents.PreviewAsync(
                $"api/v1/collections/{row.Id}/print",
                new DocumentError("ไม่พบข้อมูลสำหรับสร้างใบทวงถาม"));

    [RelayCommand]
    private Task DownloadAsync(CollectionNoticeRow? row) =>
        row is null
            ? Task.CompletedTask
            : documents.SaveAsync(
                () => Api.GetFileAsync($"api/v1/collections/{row.Id}/print"),
                $"ใบทวงถาม {row.FullName} {row.Notice.Month:00}-{row.Notice.Year}",
                new DocumentError("ไม่สามารถดาวน์โหลดเอกสารได้\nเนี่องจากไม่พบข้อมูลสำหรับสร้างใบทวงถาม"));

    [RelayCommand]
    private Task PrintOneAsync(CollectionNoticeRow? row) =>
        row is null
            ? Task.CompletedTask
            : documents.OpenAsync($"api/v1/collections/{row.Id}/print", $"ใบทวงถาม-{row.HouseNo}");

    /// <summary>ทุกใบที่ติ๊กไว้รวมเป็นไฟล์เดียว บันทึกเป็นไฟล์เหมือนเว็บเดิม</summary>
    [RelayCommand]
    private async Task PrintSelectedAsync()
    {
        var ids = Items.Where(r => r.IsSelected).Select(r => r.Id).ToList();

        if (ids.Count == 0)
        {
            await Dialogs.ErrorAsync("ยังไม่ได้เลือกใบทวงถาม", "กรุณาติ๊กเลือกอย่างน้อยหนึ่งรายการก่อนสั่งพิมพ์");
            return;
        }

        // ปีในชื่อไฟล์เป็น ค.ศ. เหมือนเว็บเดิม ไม่ขึ้นกับปฏิทินของเครื่อง
        await documents.SaveAsync(
            () => Api.PostFileAsync("api/v1/collections/print", new PrintCollectionRequest { CollectionIds = ids }),
            string.Create(CultureInfo.InvariantCulture, $"ใบทวงถาม_{DateTime.Now:yyyyMMdd_HHmm}"),
            new DocumentError("เกิดข้อผิดพลาด", "ไม่สามารถสร้างใบทวงถามได้"));
    }

    [RelayCommand]
    private void SelectAll()
    {
        // ติ๊กทั้งหน้าในครั้งเดียว ถ้าติ๊กครบอยู่แล้วให้เอาออกทั้งหมด
        var selectAll = Items.Any(r => !r.IsSelected);

        foreach (var row in Items) row.IsSelected = selectAll;

        OnPropertyChanged(nameof(HasSelection));
    }
}
