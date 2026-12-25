using System.Collections.ObjectModel;
using AstarLiving.Client.Services;
using AstarLiving.Shared.Contracts;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AstarLiving.Client.Common;

/// <summary>ตัวเลือกสถานะในแถบตัวกรอง</summary>
public sealed record StatusOption(string Value, string Label)
{
    public override string ToString() => Label;
}

/// <summary>ตัวเลือกปีหรือเดือน ค่า null = ทั้งหมด</summary>
public sealed record FilterChoice(int? Value, string Label)
{
    public override string ToString() => Label;

    /// <summary>"ทุกปี" ตามด้วยปีหน้าย้อนลงไปสามสิบปี เว็บเดิมเลือกปีไหนก็ได้</summary>
    public static IReadOnlyList<FilterChoice> Years() =>
        Enumerable.Range(0, 32)
            .Select(i => ThaiFormat.CurrentBuddhistYear + 1 - i)
            .Select(y => new FilterChoice(y, y.ToString(System.Globalization.CultureInfo.InvariantCulture)))
            .Prepend(new FilterChoice(null, "ทุกปี"))
            .ToList();
}


/// <summary>
/// ตัวกรองของหน้ารายการแบบเว็บเดิม: ค่าที่กำลังเลือกยังไม่มีผลจนกว่าจะกด "ค้นหา"
/// </summary>
public sealed partial class ListFilters : ObservableObject
{
    [ObservableProperty] private OptionItem? _house;
    [ObservableProperty] private string _invoiceNo = string.Empty;
    [ObservableProperty] private string _receiptNo = string.Empty;
    [ObservableProperty] private int? _year;
    [ObservableProperty] private MonthOption? _month;
    [ObservableProperty] private StatusOption? _noticeStatus;
    [ObservableProperty] private StatusOption? _activeStatus;
    [ObservableProperty] private DateTime? _issueStart;
    [ObservableProperty] private DateTime? _issueEnd;

    public ObservableCollection<OptionItem> Houses { get; } = [];

    public IReadOnlyList<FilterChoice> Years { get; } = FilterChoice.Years();


    public IReadOnlyList<MonthOption> Months { get; } =
        Enumerable.Range(1, 12).Select(m => new MonthOption(m, ThaiFormat.ShortMonths[m - 1])).ToList();

    public IReadOnlyList<StatusOption> NoticeStatuses { get; } =
        [new("PENDING", "ยังไม่ชำระ"), new("PAID", "ชำระเงินแล้ว")];

    public IReadOnlyList<StatusOption> ActiveStatuses { get; } =
        [new("true", "ใช้งาน"), new("false", "ยกเลิก")];

    /// <summary>ค่าที่ใช้กรองจริง ถ่ายสำเนาไว้ตอนกดค้นหา</summary>
    public AppliedFilters Applied { get; private set; } = new();

    public void Apply() => Applied = new AppliedFilters(
        House?.Value,
        Trimmed(InvoiceNo),
        Trimmed(ReceiptNo),
        Year,
        Month?.Value,
        NoticeStatus?.Value,
        ActiveStatus?.Value,
        IssueStart is { } start ? DateOnly.FromDateTime(start) : null,
        IssueEnd is { } end ? DateOnly.FromDateTime(end) : null);

    public void Clear()
    {
        House = null;
        InvoiceNo = string.Empty;
        ReceiptNo = string.Empty;
        Year = null;
        Month = null;
        NoticeStatus = null;
        ActiveStatus = null;
        IssueStart = null;
        IssueEnd = null;
        Apply();
    }

    /// <summary>เติมรายการบ้านเลขที่ในกล่องเลือก เรียงตามเลขที่เหมือนเว็บเดิม</summary>
    public async Task LoadHousesAsync(ApiClient api, int projectId)
    {
        var houses = await api.GetRawAsync<List<OptionItem>>($"api/v1/options/projects/{projectId}/residents/house_no");
        var selected = House?.Value;

        Houses.Clear();
        // เว็บเดิมเรียงตามรหัสลูกบ้าน (value) ไม่ใช่ตามข้อความบ้านเลขที่
        foreach (var house in houses.OrderBy(h => h.Value)) Houses.Add(house);


        House = Houses.FirstOrDefault(h => h.Value == selected);
    }

    private static string? Trimmed(string value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

public sealed record AppliedFilters(
    int? ResidentId = null,
    string? InvoiceNo = null,
    string? ReceiptNo = null,
    int? Year = null,
    int? Month = null,
    string? NoticeStatus = null,
    string? Active = null,
    DateOnly? IssueStart = null,
    DateOnly? IssueEnd = null);
