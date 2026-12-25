using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using AstarLiving.Client.Common;
using AstarLiving.Client.Services;
using AstarLiving.Shared.Api;
using AstarLiving.Domain.Billing;
using AstarLiving.Shared.Contracts;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AstarLiving.Client.ViewModels.Pages;

/// <summary>
/// แหล่งข้อมูลของแท็บ
///
/// สองแท็บท้ายไม่ได้ใช้เส้นทางรายงานปกติ แต่ไปดึงจากโมดูลสรุปค่าใช้จ่าย
/// ซึ่งนับงวดที่ชำระบางส่วนด้วย (เส้นทางรายงานปกตินับเฉพาะงวดที่ยังไม่จ่ายเลย)
/// และรวมยอดมาให้แล้วที่เครื่องแม่ ตัวเลขจึงไม่เท่ากับแท็บค้างชำระธรรมดา
/// ความต่างนี้เป็นของระบบเดิม ไม่ใช่ความผิดพลาด
/// </summary>
public enum ReportSource
{
    /// <summary>เส้นทางรายงานปกติ นับเฉพาะงวดที่ยังไม่ชำระเลย</summary>
    PaymentReport,

    /// <summary>สรุปค้างชำระรายบ้านทั้งโครงการ</summary>
    SummaryByHouse,

    /// <summary>สรุปค้างชำระของบ้านหลังเดียว แยกตามปี ต้องเลือกบ้านก่อน</summary>
    SummaryByResident,
}


/// <summary>คำอธิบายของรายงานหนึ่งชนิด: ชื่อแท็บ ชนิดที่ส่งไป API และคอลัมน์ที่จะแสดง</summary>
public sealed record ReportTab(
    string Label,
    string Type,
    IReadOnlyList<ReportColumn> Columns,
    ReportSource Source = ReportSource.PaymentReport);

/// <summary>
/// คอลัมน์หนึ่งของรายงาน
///
/// <paramref name="Key"/> คือคีย์ที่ใช้เก็บค่าในแถว ต้องไม่ซ้ำกันในแท็บเดียวกัน
/// <paramref name="SourceKey"/> คือคีย์ที่อ่านจาก JSON ปกติเป็นตัวเดียวกับ Key
/// แยกออกมาเพราะบางแท็บมีสองคอลัมน์ที่อ่านฟิลด์เดียวกันแต่แสดงคนละอย่าง
/// เช่น "สถานะ" กับ "หมายเหตุ" ที่อ่าน rejected_reason เหมือนกัน
/// </summary>
public sealed record ReportColumn(
    string Header,
    string Key,
    ReportColumnKind Kind = ReportColumnKind.Text,
    string? SourceKey = null,
    double? Width = null,
    double? MinWidth = null,
    string? Sort = null,
    double ExcelWidth = 18,
    string EmptyText = "")
{
    public string ReadFrom => SourceKey ?? Key;
}

public enum ReportColumnKind
{
    Text,
    Money,
    Integer,
    Date,

    /// <summary>เลขลำดับของแถว ไม่ได้มาจากข้อมูลที่เครื่องแม่ส่งมา</summary>
    Sequence,

    /// <summary>เลขเดือน 1-12 แสดงเป็นชื่อย่อภาษาไทย เช่น ต.ค.</summary>
    MonthAbbr,

    /// <summary>
    /// สถานะใบเสร็จ อ่านจากเหตุผลที่ยกเลิก
    /// ไม่มีเหตุผล = ยังใช้งานอยู่ มีเหตุผล = ถูกยกเลิกไปแล้ว
    /// ระบบเดิมก็ดูจากช่องนี้ ไม่ได้ดูจากช่อง status
    /// </summary>
    ReceiptStatus,

    /// <summary>สถานะการชำระ คำนวณจากสถานะใบทวงถามและสถานะงวดพร้อมกัน</summary>
    PaymentStatusText,

    /// <summary>วันที่แบบสั้น วว/ดด/ปป ตามที่ระบบเดิมแสดงในรายงานค่าปรับ</summary>
    ShortDate,
}

/// <summary>หนึ่งแถวของรายงาน เก็บเป็นคู่คีย์-ค่า เพราะแต่ละชนิดมีคอลัมน์ไม่เหมือนกัน</summary>
public sealed class ReportRow(IReadOnlyDictionary<string, string> cells)
{
    public IReadOnlyDictionary<string, string> Cells { get; } = cells;

    public string this[string key] => Cells.TryGetValue(key, out var value) ? value : string.Empty;
}

/// <summary>
/// รายงาน — พอร์ตจาก ReportContent.tsx
///
/// คอลัมน์ของแต่ละชนิดต่างกันมาก จึงอ่านผลลัพธ์เป็น JSON ดิบแล้วจัดรูปแบบตามตารางคอลัมน์
/// ตัวกรองมีผลเมื่อกด "ค้นหา" และถูกล้างเมื่อเปลี่ยนแท็บ แบ่งหน้าละสิบแถวและเรียงที่เครื่องแม่
/// </summary>
public sealed partial class ReportPageViewModel(
    ApiClient api,
    AuthSession session,
    DialogService dialogs,
    DocumentService documents) : PageViewModel
{
    private const int PageSize = ListPage.PageSize;

    private static readonly ReportTab[] Tabs =
    [
        // ชื่อหัวคอลัมน์และลำดับยกมาจากระบบเดิมทั้งหมด เพื่อให้รายงานที่พิมพ์ออกมาเทียบกันได้
        new("รายงานค้างชำระ", "REPORT_OUTSTANDING",
        [
            new("ลำดับ", "index", ReportColumnKind.Sequence),
            new("บ้านเลขที่", "house_no", Width: 110, Sort: "resident_id", ExcelWidth: 15),
            new("ชื่อ-นามสกุล", "full_name", Width: 200),
            new("เดือน", "month", ReportColumnKind.MonthAbbr, Width: 90, Sort: "month", ExcelWidth: 15),
            new("ปี (พ.ศ.)", "year", Width: 90, Sort: "year", ExcelWidth: 15),
            new("ค่าส่วนกลาง (บาท)", "amount_due", ReportColumnKind.Money, Sort: "amount_due"),
            new("ค่าเบี้ยปรับ (10%)", "fine", ReportColumnKind.Money, Sort: "fine"),
            new("ค่าทวงถาม", "collection_fee", ReportColumnKind.Money, Sort: "collection_fee"),
        ]),

        new("รายงานการชำระเงินส่วนกลาง", "REPORT_PAYMENT",
        [
            new("ลำดับ", "index", ReportColumnKind.Sequence),
            new("เลขที่ใบเสร็จ", "receipt_no", Width: 150, Sort: "receipt_no"),
            new("บ้านเลขที่", "house_no", Width: 110, Sort: "resident_id"),
            new("ชื่อ-นามสกุล", "full_name", Width: 200),
            new("ยอดชำระ (บาท)", "total_amount", ReportColumnKind.Money, Sort: "total_amount"),
            // ระบบเดิมใช้วันที่ออกใบเสร็จในคอลัมน์ชื่อ "วันที่ชำระ" ไม่ใช่ payment_date
            new("วันที่ชำระ", "issue_date", ReportColumnKind.Date, Width: 130),
            new("วิธีการชำระเงิน", "payment_method_name", Width: 150),
            new("ผู้ออกใบเสร็จ", "user_full_name", Width: 170),
            new("สถานะ", "status", ReportColumnKind.ReceiptStatus, "rejected_reason", 100, ExcelWidth: 12),
            // ชื่อหัวคอลัมน์ของเดิมมีช่องว่างต่อท้าย คงไว้ให้ตรง
            new("หมายเหตุ ", "rejected_reason"),
        ]),

        new("รายงานใบแจ้งค่าใช้จ่าย", "REPORT_INVOICE",
        [
            new("ลำดับ", "index", ReportColumnKind.Sequence),
            new("เดือนและปี", "month_th", Width: 130, Sort: "monthTH"),
            new("จำนวนใบแจ้งหนี้", "count_pm", ReportColumnKind.Integer, Sort: "countPm"),
            new("ผู้ออกใบแจ้งหนี้", "created_user", Width: 170, Sort: "createdUser"),
            new("ยอดรวมทั้งหมด (บาท)", "total", ReportColumnKind.Money, Sort: "total"),
            new("ชำระแล้ว (บาท)", "total_paid", ReportColumnKind.Money, Sort: "totalPaid"),
            new("ค้างชำระ (บาท)", "total_not_paid", ReportColumnKind.Money, Sort: "totalNotPaid"),
        ]),

        new("รายงานค่าปรับและค่าทวงถาม", "REPORT_FINE",
        [
            new("ลำดับ", "index", ReportColumnKind.Sequence),
            new("เดือนและปี", "month_th", Width: 130, Sort: "monthTH"),
            new("บ้านเลขที่", "resident_house_no", Width: 110, Sort: "resident_house_no"),
            new("ชื่อ-นามสกุล", "resident_full_name", Width: 200, Sort: "resident_full_name"),
            new("ค่าเบี้ยปรับ (10%)", "fine", ReportColumnKind.Money, Sort: "fine"),
            new("ค่าทวงถาม (บาท)", "collection_fee", ReportColumnKind.Money, Sort: "collection_fee"),
            new("รวมทั้งหมด (บาท)", "total_due", ReportColumnKind.Money, Sort: "total_amount"),
            new("สถานะการชำระ", "payment_status", ReportColumnKind.PaymentStatusText, Width: 130, Sort: "payment_status"),
            new("หมายเหตุ", "note", Sort: "note", EmptyText: "-"),
            new("วันที่ทำรายการ", "created_at", ReportColumnKind.ShortDate, Width: 130, Sort: "created_at"),
            new("ผู้ทำรายการ", "created_by_name", Width: 170, Sort: "created_by_name", EmptyText: "-"),
        ]),

        // ระบบเดิมปิดแท็บนี้ไว้ แต่ผมเปิดไว้เพราะข้อมูลมีอยู่จริงและใช้งานได้
        // คอลัมน์ยึดตามที่ของเดิมเคยนิยามไว้ทั้งหมด
        new("รายงานรายรับอื่น ๆ", "REPORT_REVENUE",
        [
            new("ลำดับ", "index", ReportColumnKind.Sequence),
            new("เลขที่ใบเสร็จ", "receipt_no", Width: 150, Sort: "receipt_no"),
            new("บ้านเลขที่", "house_no", Width: 110, Sort: "resident_id", ExcelWidth: 12),
            new("ชื่อ-นามสกุล", "full_name", Width: 200),
            // เครื่องแม่ประกอบข้อความนี้จากรายการย่อยในใบเสร็จมาให้แล้ว
            // ปล่อยให้ยืดรับพื้นที่ที่เหลือ แต่ตั้งขั้นต่ำไว้กว้างกว่าคอลัมน์อื่น
            // เพราะเป็นคอลัมน์ที่มีข้อความยาวที่สุดในรายงานทั้งหมด
            new("รายละเอียด", "detail", MinWidth: 300),
            new("ยอดชำระ (บาท)", "total_amount", ReportColumnKind.Money, Sort: "total_amount"),
            new("วันที่ชำระ", "issue_date", ReportColumnKind.Date, Width: 130, ExcelWidth: 15),
            new("สถานะ", "status", ReportColumnKind.ReceiptStatus, "rejected_reason", 100, ExcelWidth: 12),
            new("หมายเหตุ ", "rejected_reason"),
        ]),

        // หนึ่งแถวต่อหนึ่งบ้าน รวมยอดทุกงวดแล้ว
        new("รายงานค้างชำระแจ้งกรรมการ", "SUMMARY_BY_HOUSE",
        [
            new("ลำดับ", "index", ReportColumnKind.Sequence),
            new("บ้านเลขที่", "house_no", Width: 110, Sort: "resident_id", ExcelWidth: 15),
            new("ชื่อ-นามสกุล", "full_name", Width: 200),
            new("ค่าส่วนกลาง (บาท)", "common_fee", ReportColumnKind.Money, Sort: "common_fee"),
            new("ค่าเบี้ยปรับ (10%)", "fine", ReportColumnKind.Money, Sort: "fine"),
            new("ค่าทวงถาม (บาท)", "collection_fee", ReportColumnKind.Money, Sort: "collection_fee"),
            new("รวมทั้งหมด (บาท)", "total", ReportColumnKind.Money, Sort: "total"),
        ], ReportSource.SummaryByHouse),

        // หนึ่งแถวต่อหนึ่งงวดของบ้านหลังเดียว ต้องเลือกบ้านก่อนจึงจะมีข้อมูล
        new("รายงานค้างชำระแจ้งลูกบ้าน", "SUMMARY_BY_RESIDENT",
        [
            new("ลำดับ", "index", ReportColumnKind.Sequence),
            new("เดือน", "month", ReportColumnKind.MonthAbbr, Width: 90),
            new("ปี (พ.ศ.)", "year", Width: 90),
            new("เลขที่ใบแจ้งหนี้", "inv_no", Width: 150),
            new("ค่าส่วนกลาง (บาท)", "common_fee", ReportColumnKind.Money),
            new("ค่าเบี้ยปรับ (10%)", "fine", ReportColumnKind.Money),
            new("ค่าทวงถาม (บาท)", "collection_fee", ReportColumnKind.Money),
            new("ยอดที่ต้องชำระ (บาท)", "total", ReportColumnKind.Money),
        ], ReportSource.SummaryByResident),
    ];

    /// <summary>ค่าตัวกรองที่ส่งไปเครื่องแม่</summary>
    private sealed record ReportQuery(
        int? ResidentId = null,
        int? Year = null,
        int? Month = null,
        int? YearStart = null,
        int? YearEnd = null,
        string? IssuerName = null,
        string? ReceiptNo = null,
        string? Active = null,
        string? MethodName = null,
        DateOnly? Start = null,
        DateOnly? End = null);

    private sealed record ReportData(List<ReportRow> Rows, SummaryExpensesTotalResponse? Totals, int TotalPages);

    private ReportQuery _applied = new();
    private string? _orderField;
    private string? _orderType;

    public override string Title => "รายงาน";

    public IReadOnlyList<ReportTab> AvailableTabs => Tabs;

    /// <summary>
    /// นิยามคอลัมน์ของทุกแท็บ เปิดไว้ให้เทสต์ตรวจว่าคีย์ที่ประกาศไว้
    /// ตรงกับชื่อฟิลด์ที่เครื่องแม่ส่งกลับมาจริง ๆ
    /// ถ้าหลุดจะได้คอลัมน์ว่างเปล่าโดยไม่มีอะไรฟ้อง
    /// </summary>
    public static IReadOnlyList<ReportTab> DefinedTabs => Tabs;

    public ObservableCollection<ReportRow> Rows { get; } = [];

    /// <summary>คอลัมน์ของแท็บที่เลือกอยู่ หน้าจอสร้างคอลัมน์ของตารางจากรายการนี้</summary>
    public ObservableCollection<ReportColumn> Columns { get; } = [];

    [ObservableProperty]
    private ReportTab _selectedTab = Tabs[0];

    // ── ตัวกรอง ──────────────────────────────────────────────────────────

    public ObservableCollection<OptionItem> Houses { get; } = [];

    [ObservableProperty] private OptionItem? _selectedHouse;
    [ObservableProperty] private int? _year;
    [ObservableProperty] private int? _month;
    [ObservableProperty] private int? _yearStart;
    [ObservableProperty] private int? _yearEnd;
    [ObservableProperty] private string _issuerName = string.Empty;
    [ObservableProperty] private string _receiptNo = string.Empty;
    [ObservableProperty] private StatusOption? _activeStatus;
    [ObservableProperty] private string? _paymentMethod;
    [ObservableProperty] private DateTime? _paymentStart;
    [ObservableProperty] private DateTime? _paymentEnd;

    public IReadOnlyList<FilterChoice> Years { get; } = FilterChoice.Years();

    public IReadOnlyList<FilterChoice> Months { get; } =
        Enumerable.Range(1, 12)
            .Select(m => new FilterChoice(m, ThaiFormat.ShortMonths[m - 1]))
            .Prepend(new FilterChoice(null, "ทุกเดือน"))
            .ToList();

    public IReadOnlyList<StatusOption> ActiveStatuses { get; } =
        [new("true", "ใช้งาน"), new("false", "ยกเลิก")];

    public IReadOnlyList<string> PaymentMethods { get; } = ["เช็ค", "เงินสด", "โอนเงินผ่านธนาคาร"];

    public bool ShowPeriodFilters => SelectedTab.Type is
        "REPORT_OUTSTANDING" or "REPORT_FINE" or "SUMMARY_BY_HOUSE" or "SUMMARY_BY_RESIDENT";

    public bool ShowPaymentFilters => SelectedTab.Type is "REPORT_PAYMENT" or "REPORT_REVENUE";

    public bool ShowUsageFilters => SelectedTab.Type == "REPORT_INVOICE";

    public bool ShowHouseFilter => !ShowUsageFilters;

    /// <summary>แท็บแจ้งลูกบ้านต้องเลือกบ้านก่อน</summary>
    public bool RequiresResident => SelectedTab.Source == ReportSource.SummaryByResident;

    // ── ผลลัพธ์ ──────────────────────────────────────────────────────────

    /// <summary>ยอดรวมสี่ก้อนที่แสดงเป็นการ์ดใต้ตาราง เฉพาะสองแท็บที่ดึงจากสรุปค่าใช้จ่าย</summary>
    [ObservableProperty]
    private SummaryExpensesTotalResponse? _summaryTotals;

    /// <summary>ข้อความบอกว่าต้องเลือกบ้านก่อน ว่างเมื่อไม่ต้องบอก</summary>
    [ObservableProperty]
    private string? _requirementMessage;

    public bool ShowSummaryCard => SummaryTotals is not null;

    partial void OnSummaryTotalsChanged(SummaryExpensesTotalResponse? value) =>
        OnPropertyChanged(nameof(ShowSummaryCard));

    public bool IsEmpty => Rows.Count == 0 && !IsBusy;

    // ── เลขหน้า (ชื่อสมาชิกตรงกับที่ PaginationBar ผูกไว้) ──────────────

    [ObservableProperty] private int _page = 1;
    [ObservableProperty] private int _totalPages;

    public ObservableCollection<int> PageNumbers { get; } = [];

    public bool HasPreviousPage => Page > 1;

    public bool HasNextPage => Page < TotalPages;

    [RelayCommand]
    private Task GoToPageAsync(int page)
    {
        if (IsBusy || page < 1 || page > Math.Max(TotalPages, 1) || page == Page) return Task.CompletedTask;

        Page = page;
        return LoadAsync();
    }

    [RelayCommand]
    private Task PreviousPageAsync() => GoToPageAsync(Page - 1);

    [RelayCommand]
    private Task NextPageAsync() => GoToPageAsync(Page + 1);

    /// <summary>สลับการเรียง: น้อยไปมาก → มากไปน้อย → ค่าเริ่มต้น คืนทิศทางที่ใช้อยู่ของคอลัมน์นั้น</summary>
    public async Task<string?> SortByAsync(ReportColumn column)
    {
        if (column.Sort is null || IsBusy) return column.Sort == _orderField ? _orderType : null;

        (_orderField, _orderType) = _orderField != column.Sort ? (column.Sort, "ASC")
            : _orderType == "ASC" ? (column.Sort, "DESC")
            : ((string?)null, (string?)null);

        Page = 1;
        var direction = _orderType;
        await LoadAsync();
        return direction;
    }

    public override async Task OnNavigatedToAsync()
    {
        if (Columns.Count == 0) ShowColumns();

        if (session.ProjectId is { } projectId)
        {
            await RunAsync(async () =>
            {
                var houses = await api.GetRawAsync<List<OptionItem>>(
                    $"api/v1/options/projects/{projectId}/residents/house_no");

                Houses.Clear();
                // เว็บเดิมเรียงตามรหัสลูกบ้าน (value)
                foreach (var house in houses.OrderBy(h => h.Value)) Houses.Add(house);
            });
        }

        await LoadAsync();
    }

    private void ShowColumns()
    {
        Columns.Clear();
        foreach (var column in SelectedTab.Columns) Columns.Add(column);
    }

    [RelayCommand]
    private Task SelectTabAsync(ReportTab? tab)
    {
        if (tab is null || tab == SelectedTab || IsBusy) return Task.CompletedTask;

        ResetFilters();
        _applied = new ReportQuery();
        _orderField = _orderType = null;
        Page = 1;
        Rows.Clear();
        SelectedTab = tab;
        ShowColumns();

        OnPropertyChanged(nameof(ShowPeriodFilters));
        OnPropertyChanged(nameof(ShowPaymentFilters));
        OnPropertyChanged(nameof(ShowUsageFilters));
        OnPropertyChanged(nameof(ShowHouseFilter));
        OnPropertyChanged(nameof(RequiresResident));

        return LoadAsync();
    }

    private void ResetFilters()
    {
        SelectedHouse = null;
        Year = null;
        Month = null;
        YearStart = null;
        YearEnd = null;
        IssuerName = string.Empty;
        ReceiptNo = string.Empty;
        ActiveStatus = null;
        PaymentMethod = null;
        PaymentStart = null;
        PaymentEnd = null;
    }

    private ReportQuery CurrentFilters() => new(
        SelectedHouse?.Value,
        Year,
        Month,
        YearStart,
        YearEnd,
        Trimmed(IssuerName),
        Trimmed(ReceiptNo),
        ActiveStatus?.Value,
        PaymentMethod,
        PaymentStart is { } start ? DateOnly.FromDateTime(start) : null,
        PaymentEnd is { } end ? DateOnly.FromDateTime(end) : null);

    private static string? Trimmed(string value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    [RelayCommand]
    private Task SearchAsync()
    {
        if (IsBusy) return Task.CompletedTask;

        _applied = CurrentFilters();
        Page = 1;
        return LoadAsync();
    }

    /// <summary>ปุ่ม "ล้างข้อมูล"</summary>
    [RelayCommand]
    private Task ClearAsync()
    {
        ResetFilters();
        return SearchAsync();
    }

    private async Task LoadAsync()
    {
        if (session.ProjectId is null) return;

        await RunAsync(async () =>
        {
            SummaryTotals = null;
            RequirementMessage = null;
            Rows.Clear();
            TotalPages = 0;

            if (RequiresResident && _applied.ResidentId is null)
            {
                RequirementMessage = "โปรดเลือกบ้านเลขที่ก่อน";
            }
            else
            {
                var data = await FetchAsync(SelectedTab, _applied, Page, _orderField, _orderType);

                foreach (var row in data.Rows) Rows.Add(row);
                SummaryTotals = data.Totals;
                TotalPages = data.TotalPages;
            }
        });

        RebuildPageNumbers();
        OnPropertyChanged(nameof(HasPreviousPage));
        OnPropertyChanged(nameof(HasNextPage));
        OnPropertyChanged(nameof(IsEmpty));
    }

    private void RebuildPageNumbers()
    {
        const int window = 7;

        PageNumbers.Clear();
        if (TotalPages <= 0) return;

        var first = Math.Max(1, Page - (window / 2));
        var last = Math.Min(TotalPages, first + window - 1);
        first = Math.Max(1, last - window + 1);

        for (var i = first; i <= last; i++) PageNumbers.Add(i);
    }

    /// <summary>ดึงข้อมูลของแท็บ <paramref name="page"/> เป็น null = ทุกแถว</summary>
    private async Task<ReportData> FetchAsync(
        ReportTab tab, ReportQuery filter, int? page, string? orderField, string? orderType)
    {
        if (tab.Source == ReportSource.SummaryByResident)
        {
            var resident = await FetchResidentAsync(filter);
            var rows = new List<ReportRow>();

            foreach (var month in resident.ByYear.SelectMany(y => y.Months))
            {
                rows.Add(Row(
                    ("index", (rows.Count + 1).ToString(CultureInfo.InvariantCulture)),
                    ("month", ThaiMonths.GetAbbr(month.Month)),
                    ("year", month.Year.ToString(CultureInfo.InvariantCulture)),
                    ("inv_no", month.InvNo),
                    ("common_fee", ThaiFormat.Money2(month.CommonFee)),
                    ("fine", ThaiFormat.Money2(month.Fine)),
                    ("collection_fee", ThaiFormat.Money2(month.CollectionFee)),
                    ("total", ThaiFormat.Money2(month.Total))));
            }

            return new ReportData(rows, new SummaryExpensesTotalResponse
            {
                CommonFee = resident.Total.CommonFee,
                Fine = resident.Total.Fine,
                CollectionFee = resident.Total.CollectionFee,
                Total = resident.Total.Total,
                PaymentCount = resident.Total.PaymentCount,
            }, 0);
        }

        var byHouse = tab.Source == ReportSource.SummaryByHouse;

        var path = new QueryBuilder(byHouse
                ? "api/v1/summary_expenses"
                : $"api/v1/projects/{session.ProjectId}/reports/payments")
            .Add("type", byHouse ? null : tab.Type)
            .Add("resident_id", filter.ResidentId)
            .Add("year", filter.Year)
            .Add("month", filter.Month)
            .Add("year_start", filter.YearStart)
            .Add("year_end", filter.YearEnd)
            .Add("user_full_name", filter.IssuerName)
            .Add("receipt_no", filter.ReceiptNo)
            .Add("active", filter.Active)
            .Add("payment_method_name", filter.MethodName)
            .Add("payment_start_date", filter.Start)
            .Add("payment_end_date", filter.End)
            .Add("order_field", orderField)
            .Add("order_type", orderType)
            .Add("no_limit", page is null ? true : null)
            .Add("page", page)
            .Add("limit", page is null ? (int?)null : PageSize);

        var offset = ((page ?? 1) - 1) * PageSize;

        if (byHouse)
        {
            var envelope = await api.GetRawAsync<ApiResponse<SummaryExpensesResponse>>(path.ToString());
            var body = envelope.Body ?? new SummaryExpensesResponse();

            var rows = body.ByHouse.Select((house, i) => Row(
                ("index", (offset + i + 1).ToString(CultureInfo.InvariantCulture)),
                ("house_no", house.HouseNo),
                ("full_name", house.FullName),
                ("common_fee", ThaiFormat.Money2(house.CommonFee)),
                ("fine", ThaiFormat.Money2(house.Fine)),
                ("collection_fee", ThaiFormat.Money2(house.CollectionFee)),
                ("total", ThaiFormat.Money2(house.Total)))).ToList();

            return new ReportData(rows, body.Total, envelope.PageInformation?.TotalPage ?? 0);
        }

        // รายงานแต่ละชนิดคืนรูปร่างต่างกัน จึงรับเป็น JSON ดิบแล้วแปลงตามคอลัมน์
        var result = await api.GetPagedAsync<JsonElement>(path.ToString());

        return new ReportData(
            result.Items.Select((item, i) => ToRow(tab, item, offset + i)).ToList(), null, result.TotalPage);
    }

    private Task<SummaryExpensesByResidentResponse> FetchResidentAsync(ReportQuery filter) =>
        api.GetAsync<SummaryExpensesByResidentResponse>(ResidentPath(string.Empty, filter));

    private static string ResidentPath(string suffix, ReportQuery filter) =>
        new QueryBuilder($"api/v1/summary_expenses/{filter.ResidentId}{suffix}")
            .Add("year", filter.Year)
            .Add("month", filter.Month)
            .ToString();

    private static ReportRow Row(params (string Key, string Value)[] cells) =>
        new(cells.ToDictionary(c => c.Key, c => c.Value, StringComparer.Ordinal));

    // ── ส่งออกข้อมูล ─────────────────────────────────────────────────────

    /// <summary>
    /// "ส่งออกข้อมูล" ของเว็บเดิม: excel, csv หรือ pdf
    /// ดึงข้อมูลใหม่ทุกแถวตามตัวกรองที่เลือกอยู่ ไม่ใช่เฉพาะหน้าที่แสดง
    /// </summary>
    [RelayCommand]
    private async Task ExportAsync(string format)
    {
        if (session.ProjectId is null) return;

        var tab = SelectedTab;
        var filter = CurrentFilters();
        var byResident = tab.Source == ReportSource.SummaryByResident;

        if (byResident && filter.ResidentId is null)
        {
            await dialogs.ErrorAsync("โปรดเลือกบ้านเลขที่ก่อน");
            return;
        }

        var extension = format == "excel" ? "xlsx" : format;
        var fileName = tab.Label;
        byte[]? bytes = null;
        var empty = false;

        var succeeded = await RunAsync(async () =>
        {
            if (byResident)
            {
                var resident = await FetchResidentAsync(filter);
                fileName = $"รายงานค้างชำระแจ้งลูกบ้านเลขที่_{FileNamePart(resident.HouseNo)}_{FileNamePart(resident.FullName)}";

                if (format == "pdf")
                {
                    bytes = await api.GetFileAsync(ResidentPath("/pdf", filter));
                    return;
                }

                if (resident.ByYear.All(y => y.Months.Count == 0))
                {
                    empty = true;
                    return;
                }

                if (format == "excel")
                {
                    bytes = await api.GetFileAsync(ResidentPath("/xlsx", filter));
                    return;
                }
            }

            if (tab.Source == ReportSource.SummaryByHouse && format == "pdf")
            {
                bytes = await api.GetFileAsync(SummaryPdfPath(filter));
                return;
            }

            var data = await FetchAsync(tab, filter, null, null, null);

            if (data.Rows.Count == 0)
            {
                empty = true;
                return;
            }

            // กรรมการ: ไฟล์ตารางมีแถวสรุปยอดรวมต่อท้ายเหมือนเว็บเดิม
            var totalRow = tab.Source == ReportSource.SummaryByHouse && data.Totals is { } totals
                ? new List<string>
                {
                    "สรุปยอดรวมค้างชำระ", string.Empty, string.Empty,
                    ThaiFormat.Money2(totals.CommonFee), ThaiFormat.Money2(totals.Fine),
                    ThaiFormat.Money2(totals.CollectionFee), ThaiFormat.Money2(totals.Total),
                }
                : [];

            bytes = format switch
            {
                "csv" => BuildCsv(tab, data.Rows, totalRow),
                "excel" => await api.PostFileAsync(
                    "api/v1/reports/xlsx", BuildPrintRequest(tab, filter, data, totalRow, forPdf: false)),
                _ => await api.PostFileAsync(
                    "api/v1/reports/pdf", BuildPrintRequest(tab, filter, data, [], forPdf: true)),
            };
        });

        if (!succeeded) return;

        if (empty)
        {
            await dialogs.ErrorAsync("ไม่มีข้อมูลให้ส่งออก");
            return;
        }

        if (bytes is not null) await SaveFileAsync(bytes, fileName, extension);
    }

    private async Task SaveFileAsync(byte[] bytes, string fileName, string extension)
    {
        var picker = new Microsoft.Win32.SaveFileDialog
        {
            FileName = $"{string.Join("_", fileName.Split(Path.GetInvalidFileNameChars()))}.{extension}",
            DefaultExt = $".{extension}",
            Filter = $"{extension.ToUpperInvariant()} (*.{extension})|*.{extension}",
        };

        if (picker.ShowDialog() != true) return;

        try
        {
            await File.WriteAllBytesAsync(picker.FileName, bytes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await dialogs.ErrorAsync("บันทึกไฟล์ไม่สำเร็จ", ex.Message);
        }
    }

    private static string FileNamePart(string? value)
    {
        var text = (value ?? string.Empty).Trim();
        foreach (var bad in "\\:*?\"<>|") text = text.Replace(bad.ToString(), string.Empty, StringComparison.Ordinal);
        text = text.Replace('/', '-');
        return text.Length == 0 ? "-" : text;
    }

    /// <summary>CSV ใส่ BOM ไม่อย่างนั้น Excel จะอ่านภาษาไทยเป็นตัวอักษรเพี้ยน</summary>
    private static byte[] BuildCsv(ReportTab tab, List<ReportRow> rows, List<string> totalRow)
    {
        var lines = new List<string> { string.Join(",", tab.Columns.Select(c => Escape(c.Header))) };

        lines.AddRange(rows.Select(row => string.Join(",", tab.Columns.Select(c => Escape(row[c.Key])))));
        if (totalRow.Count > 0) lines.Add(string.Join(",", totalRow.Select(Escape)));

        return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(string.Join("\n", lines))];
    }

    private static ReportPrintRequest BuildPrintRequest(
        ReportTab tab, ReportQuery filter, ReportData data, List<string> totalRow, bool forPdf)
    {
        var request = new ReportPrintRequest
        {
            ReportLabel = tab.Label,
            Subtitle = filter.Year is { } year ? $"ประจำปี พ.ศ. {year}" : "ประจำปี พ.ศ. ทั้งหมด",
            TotalRow = totalRow,
            Columns = tab.Columns.Select(c => new ReportPrintColumn
            {
                Header = c.Header,
                Kind = c.Kind switch
                {
                    ReportColumnKind.Money => ReportPrintValueKind.Money,
                    ReportColumnKind.Integer or ReportColumnKind.Sequence => ReportPrintValueKind.Integer,
                    _ when c.Key == "year" => ReportPrintValueKind.Integer,
                    _ => ReportPrintValueKind.Text,
                },
                // PDF ของเว็บเดิมชิดซ้ายทุกคอลัมน์ ส่วน Excel: ชื่อชิดซ้าย เงินชิดขวา ที่เหลือกึ่งกลาง
                Alignment = forPdf || IsNameColumn(c) ? ReportPrintAlignment.Left
                    : c.Kind == ReportColumnKind.Money ? ReportPrintAlignment.Right
                    : ReportPrintAlignment.Center,
                ExcelWidth = c.Kind == ReportColumnKind.Sequence ? 8
                    : IsNameColumn(c) ? 28
                    : c.Kind == ReportColumnKind.Money ? 18
                    : c.ExcelWidth,
            }).ToList(),
            Rows = data.Rows.Select(row => tab.Columns.Select(c => row[c.Key]).ToList()).ToList(),
        };

        if (data.Totals is { } totals)
        {
            request.Summary =
            [
                new ReportSummaryLine { Label = "ยอดรวมค่าส่วนกลาง", Amount = totals.CommonFee },
                new ReportSummaryLine { Label = "ยอดรวมค่าเบี้ยปรับ", Amount = totals.Fine },
                new ReportSummaryLine { Label = "ยอดรวมค่าทวงถาม", Amount = totals.CollectionFee },
                new ReportSummaryLine { Label = "ยอดรวมค้างชำระทั้งหมด", Amount = totals.Total },
            ];
        }

        return request;
    }

    private static bool IsNameColumn(ReportColumn column) =>
        column.Header.Contains("ชื่อ-นามสกุล", StringComparison.Ordinal)
        || column.Header.Contains("ผู้ออก", StringComparison.Ordinal)
        || column.Header.Contains("ผู้ทำรายการ", StringComparison.Ordinal)
        || column.Key.EndsWith("_name", StringComparison.Ordinal);

    private static string SummaryPdfPath(ReportQuery filter) =>
        new QueryBuilder("api/v1/summary_expenses/pdf")
            .Add("resident_id", filter.ResidentId)
            .Add("year", filter.Year)
            .Add("month", filter.Month)
            .ToString();

    /// <summary>สรุปค่าใช้จ่ายของทั้งโครงการเป็น PDF ตามบ้าน ปี และเดือนที่เลือก</summary>
    [RelayCommand]
    private Task PrintSummaryAsync() =>
        documents.OpenAsync(SummaryPdfPath(CurrentFilters()), "สรุปค่าใช้จ่าย");

    private static string Escape(string value)
    {
        if (!value.Contains(',', StringComparison.Ordinal)
            && !value.Contains('"', StringComparison.Ordinal)
            && !value.Contains('\n', StringComparison.Ordinal))
        {
            return value;
        }

        return $"\"{value.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
    }

    private static ReportRow ToRow(ReportTab tab, JsonElement element, int rowIndex)
    {
        var cells = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var column in tab.Columns)
        {
            if (column.Kind == ReportColumnKind.Sequence)
            {
                cells[column.Key] = (rowIndex + 1).ToString(CultureInfo.InvariantCulture);
                continue;
            }

            if (column.Kind == ReportColumnKind.PaymentStatusText)
            {
                cells[column.Key] = FormatPaymentStatus(element);
                continue;
            }

            var text = element.TryGetProperty(column.ReadFrom, out var value)
                ? Format(value, column.Kind)
                : string.Empty;

            cells[column.Key] = text.Length == 0 ? column.EmptyText : text;
        }

        return new ReportRow(cells);
    }

    /// <summary>
    /// สถานะการชำระของรายงานค่าปรับ ดูสองฟิลด์พร้อมกันตามลำดับของระบบเดิม
    /// ใบทวงถามถูกยกเลิกถือว่าลดหนี้ก่อนเสมอ แล้วจึงดูสถานะของงวด
    /// </summary>
    private static string FormatPaymentStatus(JsonElement element)
    {
        if (element.TryGetProperty("status_notices", out var notices)
            && notices.ValueKind == JsonValueKind.String
            && notices.GetString() == "CANCELLED")
        {
            return "ลดหนี้";
        }

        if (!element.TryGetProperty("status_payments", out var payments)
            || payments.ValueKind != JsonValueKind.String)
        {
            return "-";
        }

        return payments.GetString() switch
        {
            "PAID" => "ชำระแล้ว",
            "NOT_PAY" => "ยังไม่ชำระ",
            _ => "-",
        };
    }

    private static string Format(JsonElement value, ReportColumnKind kind) => kind switch
    {
        ReportColumnKind.Money => ThaiFormat.Money2(
            value.ValueKind == JsonValueKind.Number ? value.GetDecimal() : 0m),

        ReportColumnKind.Integer => value.ValueKind == JsonValueKind.Number
            ? ThaiFormat.Integer(value.GetInt32())
            : string.Empty,

        ReportColumnKind.MonthAbbr => value.ValueKind == JsonValueKind.Number
            ? ThaiMonths.GetAbbr(value.GetInt32())
            : string.Empty,

        // ไม่มีเหตุผลที่ยกเลิก = ใบเสร็จยังใช้งานอยู่
        ReportColumnKind.ReceiptStatus =>
            value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString())
                ? "ยกเลิก"
                : "ใช้งาน",

        ReportColumnKind.ShortDate => value.ValueKind == JsonValueKind.String
            && DateTimeOffset.TryParse(value.GetString(), CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var stamp)
                ? stamp.ToString("dd/MM/yy", CultureInfo.InvariantCulture)
                : "-",

        // เว็บเดิมแสดง issue_date ดิบ (YYYY-MM-DD)
        _ => value.ValueKind switch
        {
            JsonValueKind.String => value.GetString() ?? string.Empty,
            JsonValueKind.True => "ใช่",
            JsonValueKind.False => "ไม่ใช่",
            JsonValueKind.Null or JsonValueKind.Undefined => string.Empty,
            _ => value.ToString(),
        },
    };
}
