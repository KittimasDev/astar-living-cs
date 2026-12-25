using System.Collections.ObjectModel;
using AstarLiving.Client.Common;
using AstarLiving.Client.Common.Dialogs;
using AstarLiving.Client.Services;
using AstarLiving.Shared.Contracts;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AstarLiving.Client.ViewModels.Dialogs;

/// <summary>หนึ่งบ้านในหน้ารายการทวงถาม</summary>
public sealed partial class ReminderItem(ReminderRow row) : ObservableObject
{
    public ReminderRow Row { get; } = row;

    /// <summary>ติ๊ก = คิดค่าทวงถามให้บ้านหลังนี้ ไม่ติ๊กไว้ให้ตั้งแต่แรกเหมือนเว็บเดิม</summary>
    [ObservableProperty]
    private bool _isSelected;

    [ObservableProperty]
    private int _no;

    public string HouseNo => Row.HouseNo;

    public string FullName => Row.FullName;

    public string DebtTotalText => ThaiFormat.Money2(Row.DebtTotal);
}

/// <summary>หนึ่งบ้านในหน้าพรีวิวก่อนออกใบแจ้งหนี้</summary>
public sealed class InvoicePreviewItem(InvoicePreviewRow row, int no)
{
    public int No { get; } = no;

    public string HouseNo => row.HouseNo;

    public string FullName => row.FullName;

    public string MaintenanceText => ThaiFormat.Money2(row.Maintenance);

    public string FineText => ThaiFormat.Money2(row.FineAmountPreviewCurrentYear);

    public string CollectionText => ThaiFormat.Money2(row.CollectionAmount);

    public string DebtTotalText => ThaiFormat.Money2(row.DebtTotal);

    public string TotalText => ThaiFormat.Money2(row.TotalPreviewCurrentYear);
}

/// <summary>
/// ขั้นตอนออกใบแจ้งหนี้ทั้งงวด — พอร์ตจาก PaymentSelectModal + PaymentCreateModal + ConfirmModal ของเว็บเดิม
///
/// 1. เลือกบ้านที่จะทวงถาม (ข้ามขั้นนี้เมื่อเป็นการเติมใบย้อนหลัง)
/// 2. ตรวจรายการบ้านและยอด
/// 3. ยืนยันแล้วออกใบแจ้งหนี้
/// </summary>
public sealed partial class InvoiceWizardDialogViewModel(
    ApiClient api, DialogService dialogs, int projectId) : DialogViewModel<bool>
{
    public override double DialogWidth => Step == 1 ? 850 : 1100;

    [ObservableProperty]
    private int _step = 1;

    public bool IsStep1 => Step == 1;

    public bool IsStep2 => Step == 2;

    public string Title => Step == 1
        ? "รายการทวงถาม"
        : $"รายการออกใบแจ้งหนี้ เดือน{_period?.MonthTh}";

    partial void OnStepChanged(int value)
    {
        OnPropertyChanged(nameof(IsStep1));
        OnPropertyChanged(nameof(IsStep2));
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(DialogWidth));
    }

    /// <summary>true = เป็นการเติมใบย้อนหลังให้บ้านที่ขาด ไม่ใช่การออกงวดใหม่</summary>
    [ObservableProperty]
    private bool _isSupplement;

    private InvoicePeriodResponse? _period;

    private List<ReminderItem> _reminders = [];

    /// <summary>บ้านที่แสดงหลังกรองด้วยช่องค้นหา</summary>
    public ObservableCollection<ReminderItem> Reminders { get; } = [];

    [ObservableProperty]
    private string _search = string.Empty;

    [ObservableProperty]
    private bool _selectAll;

    partial void OnSearchChanged(string value) => Filter();

    partial void OnSelectAllChanged(bool value)
    {
        foreach (var item in Reminders) item.IsSelected = value;
    }

    private void Filter()
    {
        var text = Search.Trim();

        Reminders.Clear();

        foreach (var item in _reminders.Where(r => text.Length == 0
                     || r.FullName.Contains(text, StringComparison.OrdinalIgnoreCase)))
        {
            item.No = Reminders.Count + 1;
            Reminders.Add(item);
        }
    }

    public ObservableCollection<InvoicePreviewItem> PreviewItems { get; } = [];

    /// <summary>ผลของการออกใบแจ้งหนี้ หน้าเรียกใช้เพื่อพิมพ์ใบของงวดนี้ต่อ</summary>
    public CreateInvoicesResult? Result { get; private set; }

    private List<int> SelectedIds => _reminders.Where(r => r.IsSelected).Select(r => r.Row.ResidentId).ToList();

    public async Task InitializeAsync()
    {
        await RunAsync(async () =>
        {
            _period = await api.GetAsync<InvoicePeriodResponse>($"api/v1/projects/{projectId}/payments/month-range");
            IsSupplement = _period.IsSupplement;

            if (IsSupplement)
            {
                await LoadPreviewAsync();
                return;
            }

            var rows = await api.GetAsync<List<ReminderRow>>(
                new QueryBuilder($"api/v1/projects/{projectId}/payments/reminders")
                    .Add("page", 1)
                    .Add("limit", 99999)
                    .ToString());

            _reminders = rows.Select(r => new ReminderItem(r)).ToList();
            Filter();
        });
    }

    [RelayCommand]
    private async Task NextAsync()
    {
        ClearError();

        if (Step == 1)
        {
            await RunAsync(LoadPreviewAsync);
            return;
        }

        await CreateAsync();
    }

    private async Task LoadPreviewAsync()
    {
        var rows = await api.PostAsync<List<InvoicePreviewRow>>(
            new QueryBuilder($"api/v1/projects/{projectId}/payments/invoices").Add("limit", 999999),
            new CreateInvoicesRequest { ResidentIds = SelectedIds });

        PreviewItems.Clear();
        foreach (var row in rows) PreviewItems.Add(new InvoicePreviewItem(row, PreviewItems.Count + 1));

        Step = 2;
    }

    private async Task CreateAsync()
    {
        var confirmed = await dialogs.ConfirmAsync(
            "ยืนยันออกใบแจ้งหนี้",
            "การออกใบแจ้งหนี้สามารถทำได้เพียงครั้งเดียวเท่านั้น\nโปรดตรวจสอบความถูกต้องของข้อมูลก่อนดำเนินการต่อ");

        if (!confirmed) return;

        var ok = await RunAsync(async () =>
        {
            Result = await api.PostAsync<CreateInvoicesResult>(
                $"api/v1/projects/{projectId}/payments/invoices/create",
                new CreateInvoicesRequest { ResidentIds = SelectedIds });
        });

        if (ok) Close(true);
    }

    [RelayCommand]
    private async Task BackAsync()
    {
        ClearError();

        if (Step == 2 && !IsSupplement)
        {
            Step = 1;
            return;
        }

        if (await dialogs.ConfirmExitAsync()) Close(false);
    }
}

/// <summary>เดือนที่เลือกได้ในใบแจ้งหนี้ล่วงหน้า</summary>
public sealed partial class AdvanceMonthRow(AdvanceInvoiceMonthOption option, bool canSelect) : ObservableObject
{
    [ObservableProperty]
    private bool _isSelected;

    public int Month => option.Month;

    public string MonthTh => option.MonthTh;

    public bool CanSelect => canSelect;
}

/// <summary>
/// ชำระค่าส่วนกลางล่วงหน้า — พอร์ตจากชุด pre-receipt ของเว็บเดิม
///
/// 1. เลือกบ้าน
/// 2. เลือกปีและเดือนที่ต่อเนื่องกัน
/// 3. ดูสรุปยอด เลือกวิธีชำระเงินแล้วยืนยัน
/// </summary>
public sealed partial class AdvanceInvoiceDialogViewModel(
    ApiClient api, DialogService dialogs, int projectId) : DialogViewModel<bool>
{
    public override double DialogWidth => Step switch { 1 => 520, 2 => 420, _ => 800 };

    [ObservableProperty]
    private int _step = 1;

    public bool IsStep1 => Step == 1;

    public bool IsStep2 => Step == 2;

    public bool IsStep3 => Step == 3;

    public string Title => Step switch
    {
        1 => "เลือกลูกบ้าน",
        2 => "เลือกเดือนที่ชำระล่วงหน้า",
        _ => "ใบเสร็จการชำระเงินล่วงหน้า",
    };

    partial void OnStepChanged(int value)
    {
        OnPropertyChanged(nameof(IsStep1));
        OnPropertyChanged(nameof(IsStep2));
        OnPropertyChanged(nameof(IsStep3));
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(DialogWidth));
        NextCommand.NotifyCanExecuteChanged();
    }

    private List<ResidentBrief> _allResidents = [];

    public ObservableCollection<ResidentBrief> Residents { get; } = [];

    [ObservableProperty]
    private ResidentBrief? _selectedResident;

    [ObservableProperty]
    private string _residentSearch = string.Empty;

    public string ResidentName => SelectedResident?.FullName ?? string.Empty;

    public string ResidentHouse => $"บ้านเลขที่ {SelectedResident?.HouseNo}";

    partial void OnSelectedResidentChanged(ResidentBrief? value)
    {
        OnPropertyChanged(nameof(ResidentName));
        OnPropertyChanged(nameof(ResidentHouse));
        NextCommand.NotifyCanExecuteChanged();
    }

    partial void OnResidentSearchChanged(string value) => FilterResidents();

    private void FilterResidents()
    {
        var keyword = ResidentSearch.Trim();

        Residents.Clear();
        foreach (var r in _allResidents.Where(r => keyword.Length == 0
                     || r.FullName.Contains(keyword, StringComparison.OrdinalIgnoreCase)))
        {
            Residents.Add(r);
        }
    }

    // ── ขั้นที่ 2: ปีและเดือน ────────────────────────────────────────────────

    public ObservableCollection<AdvanceMonthRow> Months { get; } = [];

    public ObservableCollection<int> AvailableYears { get; } = [];

    [ObservableProperty]
    private int _year;

    partial void OnYearChanged(int value)
    {
        if (Step == 2 && value > 0) _ = RunAsync(LoadMonthsAsync);
    }

    private List<int> SelectedMonths => Months.Where(m => m.IsSelected).Select(m => m.Month).ToList();

    // ── ขั้นที่ 3: สรุปยอดและการชำระเงิน ─────────────────────────────────────

    public ObservableCollection<AdvancePreviewSummary> SummaryRows { get; } = [];

    [ObservableProperty]
    private string _totalText = "0.00";

    private decimal _total;

    public ObservableCollection<PaymentMethodResponse> PaymentMethods { get; } = [];

    [ObservableProperty]
    private PaymentMethodResponse? _selectedMethod;

    [ObservableProperty]
    private string? _bankName;

    [ObservableProperty]
    private string _chequeNo = string.Empty;

    [ObservableProperty]
    private string _note = string.Empty;

    [ObservableProperty]
    private DateTime? _issueDate;

    public IReadOnlyList<string> Banks { get; } =
    [
        "ธนาคารกสิกรไทย (Kasikornbank / KBank)",
        "ธนาคารไทยพาณิชย์ (Siam Commercial Bank / SCB)",
        "ธนาคารกรุงไทย (Krungthai Bank)",
        "ธนาคารกรุงเทพ (Bangkok Bank)",
        "ธนาคารกรุงศรีอยุธยา (Bank of Ayudhya / Krungsri)",
        "ธนาคารทหารไทยธนชาต (TTB / TMBThanachart Bank)",
        "ธนาคารออมสิน (Government Savings Bank)",
        "ธนาคารเพื่อการเกษตรและสหกรณ์การเกษตร (BAAC)",
        "ธนาคารยูโอบี (UOB)",
        "ธนาคารซีไอเอ็มบีไทย (CIMB Thai Bank)",
        "ธนาคารอิสลามแห่งประเทศไทย",
        "ธนาคารอาคารสงเคราะห์",
    ];

    public bool NeedsBankName => SelectedMethod?.Code is "TRANSFER" or "CHEQUE";

    public bool NeedsChequeNo => SelectedMethod?.Code == "CHEQUE";

    partial void OnSelectedMethodChanged(PaymentMethodResponse? value)
    {
        OnPropertyChanged(nameof(NeedsBankName));
        OnPropertyChanged(nameof(NeedsChequeNo));

        // เว็บเดิมใส่วันที่วันนี้ให้เมื่อเป็นเงินสด วิธีอื่นให้ผู้ใช้เลือกเอง
        IssueDate = value?.Code == "CASH" ? ThaiFormat.NowBangkok.Date : null;
        NextCommand.NotifyCanExecuteChanged();
    }

    /// <summary>เลขที่ใบแจ้งหนี้ที่เพิ่งออก หน้าเรียกใช้เอาไปพิมพ์ต่อ</summary>
    public string? InvNo { get; private set; }

    public async Task InitializeAsync()
    {
        await RunAsync(async () =>
        {
            var residentPath = new QueryBuilder($"api/v1/projects/{projectId}/residents/all").Add("no_limit", true);
            var residents = await api.GetPagedAsync<ResidentResponse>(residentPath);

            _allResidents = residents.Items.Select(r => new ResidentBrief
            {
                Id = r.Id,
                ProjectId = r.ProjectId,
                HouseNo = r.HouseNo,
                FullName = r.FullName,
                Address = r.Address,
            }).ToList();
            FilterResidents();
        });
    }

    private async Task LoadYearsAsync()
    {
        var info = await api.PostAsync<AdvanceInvoiceYearResponse>(
            $"api/v1/projects/{projectId}/payments/advance-invoices/year",
            new AdvanceInvoicePreviewRequest { ResidentId = SelectedResident!.Id });

        AvailableYears.Clear();
        foreach (var y in Enumerable.Range(info.Min, 5)) AvailableYears.Add(y);

        Year = info.Min;
        await LoadMonthsAsync();
        Step = 2;
    }

    /// <summary>ถามฝั่ง API ว่าปีนี้เดือนไหนยังออกได้ แล้วตัดเดือนที่ผ่านไปแล้วของปีปัจจุบันออกแบบเว็บเดิม</summary>
    private async Task LoadMonthsAsync()
    {
        var options = await api.PostAsync<List<AdvanceInvoiceMonthOption>>(
            $"api/v1/projects/{projectId}/payments/advance-invoices/months",
            new AdvanceInvoicePreviewRequest { ResidentId = SelectedResident!.Id, Year = Year });

        var currentMonth = ThaiFormat.NowBangkok.Month;

        Months.Clear();
        foreach (var o in options)
        {
            var past = Year == ThaiFormat.CurrentBuddhistYear && o.Month < currentMonth;
            var row = new AdvanceMonthRow(o, o.Active && !past);
            row.PropertyChanged += (_, _) => ClearError();
            Months.Add(row);
        }
    }

    private bool CanNext() => Step switch
    {
        1 => SelectedResident is not null,
        3 => SelectedMethod is not null,
        _ => true,
    };

    [RelayCommand(CanExecute = nameof(CanNext))]
    private async Task NextAsync()
    {
        ClearError();

        switch (Step)
        {
            case 1:
                await RunAsync(LoadYearsAsync);
                return;

            case 2:
                await ToSummaryAsync();
                return;

            default:
                await SubmitAsync();
                return;
        }
    }

    private async Task ToSummaryAsync()
    {
        var months = SelectedMonths.Order().ToList();

        if (months.Count == 0)
        {
            ErrorMessage = "กรุณาเลือกอย่างน้อย 1 เดือน";
            return;
        }

        if (months[^1] - months[0] != months.Count - 1)
        {
            ErrorMessage = "ไม่สามารถเลือกข้ามเดือนได้ กรุณาเลือกเดือนที่ต่อเนื่องกัน เช่น ม.ค. → ก.พ. → มี.ค.";
            return;
        }

        await RunAsync(async () =>
        {
            var preview = await api.PostAsync<AdvanceInvoicePreviewResponse>(
                $"api/v1/projects/{projectId}/payments/advance-invoices/preview",
                new AdvanceInvoicePreviewRequest { ResidentId = SelectedResident!.Id, Year = Year, Months = months });

            SummaryRows.Clear();
            SummaryRows.Add(preview.Summary);
            _total = preview.Summary.Total;
            TotalText = ThaiFormat.Money2(_total);

            if (PaymentMethods.Count == 0)
            {
                var methods = await api.GetPagedAsync<PaymentMethodResponse>(
                    new QueryBuilder("api/v1/payment_method").Add("no_limit", true).Add("active", true));

                foreach (var m in methods.Items) PaymentMethods.Add(m);
            }

            Step = 3;
        });
    }

    private async Task SubmitAsync()
    {
        if (NeedsChequeNo && string.IsNullOrWhiteSpace(ChequeNo))
        {
            ErrorMessage = "กรุณากรอกเลขที่เช็ค";
            return;
        }

        if (NeedsBankName && string.IsNullOrWhiteSpace(BankName))
        {
            ErrorMessage = "กรุณาเลือกธนาคาร";
            return;
        }

        if (IssueDate is not { } date)
        {
            ErrorMessage = "กรุณาเลือกวันที่ชำระเงิน";
            return;
        }

        var ok = await RunAsync(async () =>
        {
            var result = await api.PostAsync<AdvanceInvoiceCreateResult>(
                $"api/v1/projects/{projectId}/payments/advance-invoices",
                new AdvanceInvoiceCreateRequest
                {
                    ResidentId = SelectedResident!.Id,
                    Year = Year,
                    Months = SelectedMonths.Order().ToList(),
                    TotalAmount = _total,
                    PaymentMethodId = SelectedMethod!.Id,
                    BankName = NeedsBankName ? BankName : null,
                    ChequeNo = NeedsChequeNo ? ChequeNo.Trim() : null,
                    Note = string.IsNullOrWhiteSpace(Note) ? null : Note.Trim(),
                    IssueDate = DateOnly.FromDateTime(date),
                });

            InvNo = result.InvNo;
        });

        if (ok) Close(true);
    }

    [RelayCommand]
    private void Back()
    {
        ClearError();

        if (Step > 1) Step--;
        else Close(false);
    }
}
