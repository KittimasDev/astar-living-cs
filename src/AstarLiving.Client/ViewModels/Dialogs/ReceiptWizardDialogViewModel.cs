using System.Collections.ObjectModel;
using AstarLiving.Client.Common;
using AstarLiving.Client.Common.Dialogs;
using AstarLiving.Client.Services;
using AstarLiving.Domain.Enums;
using AstarLiving.Shared.Contracts;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AstarLiving.Client.ViewModels.Dialogs;

/// <summary>รายการย่อยหนึ่งบรรทัดที่ติ๊กเลือกได้ (ค่าส่วนกลาง / ค่าปรับ / ค่าทวงถาม)</summary>
public sealed partial class ReceiptItemRow(SelectableItem item) : ObservableObject
{
    public SelectableItem Item { get; } = item;

    [ObservableProperty]
    private bool _isSelected;

    public bool IsPaid => Item.Status == NoticeStatus.PAID;

    public string Name => Item.Name;

    public string AmountText => ThaiFormat.Money(Item.Amount);

    public decimal Amount => Item.Amount;

    public ReceiptItemType Type => Enum.TryParse<ReceiptItemType>(Item.Key, out var t) ? t : ReceiptItemType.MAINTENANCE;
}

/// <summary>หนึ่งงวดพร้อมรายการย่อยในหน้าเลือกเพื่อออกใบเสร็จ</summary>
public sealed partial class ReceiptInvoiceRow : ObservableObject
{
    public ReceiptInvoiceRow(SelectableInvoice invoice)
    {
        Invoice = invoice;
        Items = new ObservableCollection<ReceiptItemRow>(invoice.Items.Select(i => new ReceiptItemRow(i)));

        foreach (var item in Items)
        {
            item.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName != nameof(ReceiptItemRow.IsSelected)) return;

                OnPropertyChanged(string.Empty);
                SelectionChanged?.Invoke(this, EventArgs.Empty);
            };
        }
    }

    public SelectableInvoice Invoice { get; }

    public ObservableCollection<ReceiptItemRow> Items { get; }

    public event EventHandler? SelectionChanged;

    public int PaymentId => Invoice.PaymentId;

    public int Year => Invoice.Year;

    /// <summary>ชื่อเดือนแบบไม่มีปีต่อท้าย ตรงกับคอลัมน์ "เดือน" ของเว็บเดิม</summary>
    public string MonthText => System.Text.RegularExpressions.Regex.Replace(Invoice.MonthTh, @"\s*\d+$", string.Empty);

    public string InvoiceNo => Invoice.InvoiceNo ?? PaymentId.ToString();

    public bool HasSelection => Items.Any(i => i.IsSelected);

    private ReceiptItemRow? Of(ReceiptItemType type) => Items.FirstOrDefault(i => i.Item.Key == type.ToString());

    private static bool Selectable(ReceiptItemRow? item) => item is { IsPaid: false };

    public bool CanSelectFine => Selectable(Of(ReceiptItemType.FINE));

    public bool CanSelectCollection => Selectable(Of(ReceiptItemType.COLLECTION));

    /// <summary>
    /// ค่าส่วนกลางติ๊กได้เมื่อติ๊กค่าปรับและค่าทวงถามของงวดนั้นแล้วเท่านั้น (กติกาของเว็บเดิม)
    /// รายการที่ชำระไปแล้วติ๊กซ้ำไม่ได้ จึงถือว่าผ่านเงื่อนไข
    /// </summary>
    public bool CanSelectMaintenance =>
        Selectable(Of(ReceiptItemType.MAINTENANCE))
        && Settled(Of(ReceiptItemType.FINE))
        && Settled(Of(ReceiptItemType.COLLECTION));

    private static bool Settled(ReceiptItemRow? item) => item is null || item.IsPaid || item.IsSelected;

    public bool FineSelected
    {
        get => Of(ReceiptItemType.FINE)?.IsSelected ?? false;
        set => Set(ReceiptItemType.FINE, value);
    }

    public bool CollectionSelected
    {
        get => Of(ReceiptItemType.COLLECTION)?.IsSelected ?? false;
        set => Set(ReceiptItemType.COLLECTION, value);
    }

    public bool MaintenanceSelected
    {
        get => Of(ReceiptItemType.MAINTENANCE)?.IsSelected ?? false;
        set => Set(ReceiptItemType.MAINTENANCE, value);
    }

    public bool CanSelectAny => Items.Any(i => !i.IsPaid);

    public bool AllSelected
    {
        get => CanSelectAny && Items.Where(i => !i.IsPaid).All(i => i.IsSelected);
        set
        {
            foreach (var item in Items.Where(i => !i.IsPaid)) item.IsSelected = value;
        }
    }

    private void Set(ReceiptItemType type, bool value)
    {
        if (Of(type) is { IsPaid: false } item) item.IsSelected = value;
    }

    /// <summary>แปลงเป็นรูปแบบที่ API ต้องการ โดยส่งไปครบทุกรายการพร้อมธงว่าเลือกหรือไม่</summary>
    public ReceiptPaymentSelection ToSelection() => new()
    {
        PaymentId = PaymentId,
        Items = Items.Select(i => new ReceiptItemSelection
        {
            Type = i.Type,
            Selected = i.IsSelected,
            Id = i.Item.Id,
        }).ToList(),
    };
}

/// <summary>
/// ขั้นตอนการออกใบเสร็จค่าส่วนกลาง — พอร์ตจากลำดับหน้าจอของ ReceiptContent.tsx
///
/// 1. เลือกบ้าน
/// 2. เลือกใบแจ้งหนี้และรายการที่จะรับชำระ
/// 3. ดูสรุปยอด (ฝั่งเซิร์ฟเวอร์เป็นผู้คำนวณ รวมส่วนลดรายปี) พร้อมเลือกวิธีชำระเงินแล้วยืนยัน
/// </summary>
public sealed partial class ReceiptWizardDialogViewModel : DialogViewModel<bool>
{
    private readonly ApiClient _api;
    private readonly DialogService _dialogs;
    private readonly int _projectId;

    public ReceiptWizardDialogViewModel(ApiClient api, DialogService dialogs, int projectId, int? residentId = null)
    {
        _api = api;
        _dialogs = dialogs;
        _projectId = projectId;

        // เปิดจากหน้ารายการค้างชำระจะรู้บ้านอยู่แล้ว จึงข้ามขั้นตอนเลือกบ้านไปได้เลย
        if (residentId is { } id)
        {
            PreselectedResidentId = id;
            Step = 2;
        }
    }

    public override double DialogWidth => Step switch { 1 => 520, 2 => 960, _ => 800 };

    public int? PreselectedResidentId { get; }

    /// <summary>ช่องชำระล่วงหน้ามีเฉพาะทางหน้าใบเสร็จ หน้ารายการค้างชำระของเว็บเดิมไม่มี</summary>
    public bool ShowAdvanceOption => PreselectedResidentId is null;

    /// <summary>ขั้นที่กำลังแสดง 1 ถึง 3</summary>
    [ObservableProperty]
    private int _step = 1;

    public bool IsStep1 => Step == 1;

    public bool IsStep2 => Step == 2;

    public bool IsStep3 => Step == 3;

    public string Title => Step switch
    {
        1 => "เลือกลูกบ้าน",
        2 => "เลือกใบแจ้งหนี้",
        _ => UseDiscount ? "ใบเสร็จการชำระเงินล่วงหน้า" : "ใบเสร็จการชำระเงิน",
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

    // ── ขั้นที่ 1: เลือกบ้าน ─────────────────────────────────────────────────

    public ObservableCollection<ResidentBrief> Residents { get; } = [];

    [ObservableProperty]
    private ResidentBrief? _selectedResident;

    [ObservableProperty]
    private string _residentSearch = string.Empty;

    partial void OnSelectedResidentChanged(ResidentBrief? value) => NextCommand.NotifyCanExecuteChanged();

    partial void OnResidentSearchChanged(string value) => ApplyResidentFilter();

    private List<ResidentBrief> _allResidents = [];

    private void ApplyResidentFilter()
    {
        var keyword = ResidentSearch.Trim();

        // ค้นด้วยชื่อเท่านั้น ไม่ใช่บ้านเลขที่
        //
        // ระบบเดิมส่งคำค้นไปเป็น full_name อย่างเดียว แล้วหลังบ้านเทียบด้วย
        // ILike('%คำค้น%') กับชื่อเท่านั้น ตรงนี้เคยเทียบบ้านเลขที่ให้ด้วยซึ่งสะดวกกว่า
        // แต่ทำให้ผลลัพธ์ไม่ตรงกับระบบเดิม จึงตัดออกตามที่ตกลงกันไว้ (ดูเอกสารข้อ ข15)
        var filtered = string.IsNullOrEmpty(keyword)
            ? _allResidents
            : _allResidents
                .Where(r => r.FullName.Contains(keyword, StringComparison.OrdinalIgnoreCase))
                .ToList();

        Residents.Clear();
        foreach (var r in filtered) Residents.Add(r);
    }

    // ── ขั้นที่ 2: เลือกใบแจ้งหนี้ ────────────────────────────────────────────

    public ObservableCollection<ReceiptInvoiceRow> Invoices { get; } = [];

    [ObservableProperty]
    private string _residentName = string.Empty;

    [ObservableProperty]
    private string _residentHouse = string.Empty;

    /// <summary>ช่อง "ชำระเงินล่วงหน้า 12 เดือน" ส่งเป็น have_discount เหมือนเว็บเดิม</summary>
    [ObservableProperty]
    private bool _useDiscount;

    public bool IsNotJanuary => ThaiFormat.NowBangkok.Month != 1;

    public bool HasNoInvoices => Invoices.Count == 0;

    public bool AllInvoicesSelected
    {
        get => Invoices.Any(i => i.CanSelectAny) && Invoices.Where(i => i.CanSelectAny).All(i => i.AllSelected);
        set { foreach (var i in Invoices) i.AllSelected = value; }
    }

    public bool AllFineSelected
    {
        get => Invoices.Any(i => i.CanSelectFine) && Invoices.Where(i => i.CanSelectFine).All(i => i.FineSelected);
        set { foreach (var i in Invoices) i.FineSelected = value; }
    }

    public bool AllCollectionSelected
    {
        get => Invoices.Any(i => i.CanSelectCollection) && Invoices.Where(i => i.CanSelectCollection).All(i => i.CollectionSelected);
        set { foreach (var i in Invoices) i.CollectionSelected = value; }
    }

    private void OnSelectionChanged()
    {
        OnPropertyChanged(nameof(AllInvoicesSelected));
        OnPropertyChanged(nameof(AllFineSelected));
        OnPropertyChanged(nameof(AllCollectionSelected));
        NextCommand.NotifyCanExecuteChanged();
    }

    // ── ขั้นที่ 3: สรุปยอด ──────────────────────────────────────────────────

    public ObservableCollection<ReceiptSummaryItem> SummaryItems { get; } = [];

    [ObservableProperty]
    private string _summaryDiscountText = "0";

    [ObservableProperty]
    private string _summaryTotalText = "0";

    [ObservableProperty]
    private bool _summaryHasDiscount;

    private decimal _summaryTotal;
    private decimal _summaryDiscount;

    // ── ขั้นที่ 4: วิธีชำระเงิน ───────────────────────────────────────────────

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
    private DateTime? _issueDate = ThaiFormat.NowBangkok.Date;

    /// <summary>รายชื่อธนาคารชุดเดียวกับที่เว็บเดิมให้เลือก รายการของเช็คไม่มีธนาคารอาคารสงเคราะห์</summary>
    private static readonly string[] TransferBanks =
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

    private static readonly string[] ChequeBanks = TransferBanks[..^1];

    public IReadOnlyList<string> Banks => NeedsChequeNo ? ChequeBanks : TransferBanks;

    public bool NeedsBankName => SelectedMethod?.Code is "TRANSFER" or "CHEQUE";

    public bool NeedsChequeNo => SelectedMethod?.Code == "CHEQUE";

    partial void OnSelectedMethodChanged(PaymentMethodResponse? value)
    {
        OnPropertyChanged(nameof(NeedsBankName));
        OnPropertyChanged(nameof(NeedsChequeNo));
        OnPropertyChanged(nameof(Banks));

        // เงินสดตั้งเป็นวันนี้ วิธีอื่นผู้ใช้ต้องเลือกวันเอง
        IssueDate = value?.Code == "CASH" ? ThaiFormat.NowBangkok.Date : null;
        NextCommand.NotifyCanExecuteChanged();
    }

    /// <summary>ไฟล์ของใบเสร็จที่เพิ่งออก หน้าเรียกใช้เปิดให้พิมพ์ต่อ</summary>
    public ReceiptResponse? Result { get; private set; }

    // ── การโหลดข้อมูลของแต่ละขั้น ────────────────────────────────────────────

    public async Task InitializeAsync()
    {
        await RunAsync(async () =>
        {
            if (PreselectedResidentId is { } id)
            {
                await LoadInvoicesAsync(id);
                return;
            }

            var path = new QueryBuilder($"api/v1/projects/{_projectId}/payments/residents")
                .Add("type", nameof(PaymentFilterType.RECEIPT))
                .Add("no_limit", true);

            var result = await _api.GetPagedAsync<ResidentBrief>(path);

            _allResidents = result.Items.ToList();
            ApplyResidentFilter();
        });
    }

    private async Task LoadInvoicesAsync(int residentId)
    {
        var data = await _api.GetAsync<SelectableInvoicesResponse>($"api/v1/receipts/residents/{residentId}");

        ResidentName = data.Resident?.Name ?? string.Empty;
        ResidentHouse = data.Resident is null ? string.Empty : $"บ้านเลขที่ {data.Resident.HouseNo}";
        UseDiscount = false;

        Invoices.Clear();
        foreach (var invoice in data.Invoices)
        {
            var row = new ReceiptInvoiceRow(invoice);
            row.SelectionChanged += (_, _) => OnSelectionChanged();
            Invoices.Add(row);
        }

        OnPropertyChanged(nameof(HasNoInvoices));
        Step = 2;
        OnSelectionChanged();
    }

    // ── คำสั่งของปุ่ม ───────────────────────────────────────────────────────

    private bool CanNext() => Step switch
    {
        1 => SelectedResident is not null,
        2 => Invoices.Any(i => i.HasSelection),
        _ => SelectedMethod is not null,
    };

    [RelayCommand(CanExecute = nameof(CanNext))]
    private async Task NextAsync()
    {
        ClearError();

        switch (Step)
        {
            case 1:
                await RunAsync(() => LoadInvoicesAsync(SelectedResident!.Id));
                return;

            case 2:
                await RunAsync(LoadSummaryAsync);
                return;

            default:
                await SubmitAsync();
                return;
        }
    }

    private List<ReceiptPaymentSelection> Selections() =>
        Invoices.Where(i => i.HasSelection).Select(i => i.ToSelection()).ToList();

    private async Task LoadSummaryAsync()
    {
        var residentId = CurrentResidentId();

        var preview = await _api.PostAsync<ReceiptPreviewResponse>(
            $"api/v1/receipts/residents/{residentId}",
            new CalculateReceiptPreviewRequest
            {
                HaveDiscount = UseDiscount,
                Payments = Selections(),
            });

        SummaryItems.Clear();
        foreach (var item in preview.Summary?.Items ?? []) SummaryItems.Add(item);

        SummaryHasDiscount = preview.Summary?.HaveDiscount ?? false;
        SummaryDiscountText = ThaiFormat.Money2(preview.Summary?.Discount ?? 0m);
        _summaryTotal = preview.Summary?.TotalAmount ?? 0m;
        _summaryDiscount = preview.Summary?.Discount ?? 0m;
        SummaryTotalText = ThaiFormat.Money2(_summaryTotal);

        if (PaymentMethods.Count == 0)
        {
            var path = new QueryBuilder("api/v1/payment_method").Add("no_limit", true).Add("active", true);
            var methods = await _api.GetPagedAsync<PaymentMethodResponse>(path);

            foreach (var method in methods.Items) PaymentMethods.Add(method);

            // เว็บเดิมตั้งต้นให้เป็นเงินสด
            SelectedMethod = PaymentMethods.FirstOrDefault(m => m.Code == "CASH");
        }

        Step = 3;
    }

    private async Task SubmitAsync()
    {
        if (SelectedMethod is null)
        {
            ErrorMessage = "กรุณาเลือกวิธีการชำระเงิน";
            return;
        }

        if (_summaryTotal <= 0m)
        {
            ErrorMessage = "จำนวนเงินต้องมากกว่า 0";
            return;
        }

        if (NeedsBankName && string.IsNullOrWhiteSpace(BankName))
        {
            ErrorMessage = "กรุณาเลือกธนาคาร";
            return;
        }

        if (NeedsChequeNo && string.IsNullOrWhiteSpace(ChequeNo))
        {
            ErrorMessage = "กรุณากรอกเลขที่เช็ค";
            return;
        }

        if (IssueDate is not { } issueDate)
        {
            ErrorMessage = "กรุณาเลือกวันที่ชำระเงิน";
            return;
        }

        if (issueDate.Date > ThaiFormat.NowBangkok.Date)
        {
            ErrorMessage = "วันที่ชำระเงินต้องไม่เกินวันนี้";
            return;
        }

        var ok = await RunAsync(async () =>
        {
            Result = await _api.PostAsync<ReceiptResponse>("api/v1/receipts", new CreateReceiptRequest
            {
                ProjectId = _projectId,
                IssueDate = DateOnly.FromDateTime(issueDate),
                ResidentId = CurrentResidentId(),

                // คอลัมน์ payment_ids ของระบบเดิมเก็บชื่อเดือนภาษาอังกฤษ ไม่ใช่รหัสงวด
                Months = Invoices.Where(i => i.HasSelection).Select(i => i.Invoice.MonthEn).ToList(),
                TotalAmount = _summaryTotal,
                PaymentMethodId = SelectedMethod.Id,
                BankName = NeedsBankName ? BankName : null,
                ChequeNo = NeedsChequeNo ? ChequeNo.Trim() : null,
                Note = string.IsNullOrWhiteSpace(Note) ? null : Note.Trim(),
                HaveDiscount = UseDiscount,
                // หน้าเว็บส่งจำนวนเงินส่วนลดในช่องนี้ และใบพิมพ์อ่านกลับมาแสดง
                DiscountRate = UseDiscount ? _summaryDiscount : null,
                Payments = Selections(),
            });
        });

        if (ok) Close(true);
    }

    [RelayCommand]
    private void Back()
    {
        ClearError();

        // บ้านที่ถูกเลือกมาจากหน้าก่อนแล้ว ย้อนกลับไปขั้นเลือกบ้านไม่ได้ จึงปิดหน้าต่าง
        var minimum = PreselectedResidentId is null ? 1 : 2;

        if (Step > minimum) Step--;
        else Close(false);
    }

    private int CurrentResidentId() => PreselectedResidentId ?? SelectedResident!.Id;
}
