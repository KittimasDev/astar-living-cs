using System.Collections.ObjectModel;
using System.Globalization;
using AstarLiving.Client.Common;
using AstarLiving.Client.Common.Dialogs;
using AstarLiving.Client.Services;
using AstarLiving.Shared.Contracts;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AstarLiving.Client.ViewModels.Dialogs;

/// <summary>หนึ่งบรรทัดของใบเสร็จรายรับอื่น ๆ ที่ผู้ใช้กรอกเอง</summary>
public sealed partial class RevenueItemRow : ObservableObject
{
    [ObservableProperty]
    private string _description = string.Empty;

    [ObservableProperty]
    private int _no;

    [ObservableProperty]
    private string _quantity = "1";

    [ObservableProperty]
    private string _unitPrice = string.Empty;

    partial void OnQuantityChanged(string value) => RaiseTotalChanged();

    partial void OnUnitPriceChanged(string value) => RaiseTotalChanged();

    /// <summary>ยอดของบรรทัดนี้ = จำนวน x ราคาต่อหน่วย</summary>
    public decimal Total => (ParseNumber(Quantity) ?? 0m) * (ParseNumber(UnitPrice) ?? 0m);

    public string TotalText => ThaiFormat.Money2(Total);

    public string UnitPriceText => ThaiFormat.Money2(ParseNumber(UnitPrice) ?? 0m);

    public bool IsFilled => !string.IsNullOrWhiteSpace(Description) && ParseNumber(UnitPrice) is not null;

    public event EventHandler? TotalChanged;

    private void RaiseTotalChanged()
    {
        OnPropertyChanged(nameof(Total));
        OnPropertyChanged(nameof(TotalText));
        TotalChanged?.Invoke(this, EventArgs.Empty);
    }

    public static decimal? ParseNumber(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;

        var cleaned = text.Replace(",", string.Empty, StringComparison.Ordinal).Trim();

        return decimal.TryParse(cleaned, NumberStyles.Number, CultureInfo.InvariantCulture, out var value)
            ? value
            : null;
    }
}

/// <summary>
/// ใบเสร็จรายรับอื่น ๆ — พอร์ตจาก OtherReceiptFormModal.tsx
/// ใช้กับรายรับที่ไม่ใช่ค่าส่วนกลาง เช่น ค่าทำบัตรจอดรถหรือค่าคีย์การ์ด
/// </summary>
public sealed partial class RevenueFormDialogViewModel : DialogViewModel<bool>
{
    private readonly ApiClient _api;
    private readonly DialogService _dialogs;
    private readonly int _projectId;

    public RevenueFormDialogViewModel(ApiClient api, DialogService dialogs, int projectId)
    {
        _api = api;
        _dialogs = dialogs;
        _projectId = projectId;

        AddItem();
    }

    public override double DialogWidth => Step switch { 1 => 520, 2 => 720, _ => 900 };

    [ObservableProperty]
    private int _step = 1;

    public bool IsStep1 => Step == 1;

    public bool IsStep2 => Step == 2;

    public bool IsStep3 => Step == 3;

    public string Title => Step switch { 1 => "เลือกลูกบ้าน", 2 => "รายการรายรับ", _ => "ใบเสร็จรายรับอื่นๆ" };

    partial void OnStepChanged(int value)
    {
        OnPropertyChanged(nameof(IsStep1));
        OnPropertyChanged(nameof(IsStep2));
        OnPropertyChanged(nameof(IsStep3));
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(DialogWidth));
        NextCommand.NotifyCanExecuteChanged();
    }

    private const int MaxItems = 6;

    private List<ResidentBrief> _allResidents = [];

    public ObservableCollection<ResidentBrief> Residents { get; } = [];

    public ObservableCollection<PaymentMethodResponse> PaymentMethods { get; } = [];

    public ObservableCollection<RevenueItemRow> Items { get; } = [];

    [ObservableProperty]
    private ResidentBrief? _selectedResident;

    [ObservableProperty]
    private string _residentSearch = string.Empty;

    [ObservableProperty]
    private PaymentMethodResponse? _selectedMethod;

    [ObservableProperty]
    private DateTime _issueDate = ThaiFormat.NowBangkok.Date;

    [ObservableProperty]
    private string? _bankName;

    [ObservableProperty]
    private string _chequeNo = string.Empty;

    [ObservableProperty]
    private string _note = string.Empty;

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

    public string ResidentName => SelectedResident?.FullName ?? string.Empty;

    public string ResidentHouse => $"บ้านเลขที่ {SelectedResident?.HouseNo}";

    public bool NeedsBankName => SelectedMethod?.Code is "TRANSFER" or "CHEQUE";

    public bool NeedsChequeNo => SelectedMethod?.Code == "CHEQUE";

    public decimal GrandTotal => Items.Sum(i => i.Total);

    public string GrandTotalText => ThaiFormat.Money2(GrandTotal);

    public string AddItemText => $"เพิ่มรายการ ({Items.Count}/{MaxItems})";

    partial void OnSelectedResidentChanged(ResidentBrief? value)
    {
        OnPropertyChanged(nameof(ResidentName));
        OnPropertyChanged(nameof(ResidentHouse));
        NextCommand.NotifyCanExecuteChanged();
    }

    partial void OnSelectedMethodChanged(PaymentMethodResponse? value)
    {
        OnPropertyChanged(nameof(NeedsBankName));
        OnPropertyChanged(nameof(NeedsChequeNo));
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

    public async Task InitializeAsync()
    {
        await RunAsync(async () =>
        {
            var residentPath = new QueryBuilder($"api/v1/projects/{_projectId}/residents/all").Add("no_limit", true);
            var residents = await _api.GetPagedAsync<ResidentResponse>(residentPath);

            _allResidents = residents.Items.Select(r => new ResidentBrief
            {
                Id = r.Id,
                ProjectId = r.ProjectId,
                HouseNo = r.HouseNo,
                FullName = r.FullName,
                Address = r.Address,
            }).ToList();
            FilterResidents();

            var methodPath = new QueryBuilder("api/v1/payment_method").Add("no_limit", true).Add("active", true);
            var methods = await _api.GetPagedAsync<PaymentMethodResponse>(methodPath);

            PaymentMethods.Clear();
            foreach (var m in methods.Items) PaymentMethods.Add(m);

            SelectedMethod = PaymentMethods.FirstOrDefault(m => m.Code == "CASH");
        });
    }

    private void RefreshItems()
    {
        for (var i = 0; i < Items.Count; i++) Items[i].No = i + 1;

        OnPropertyChanged(nameof(GrandTotal));
        OnPropertyChanged(nameof(GrandTotalText));
        OnPropertyChanged(nameof(AddItemText));
        AddItemCommand.NotifyCanExecuteChanged();
    }

    private bool CanAddItem() => Items.Count < MaxItems;

    [RelayCommand(CanExecute = nameof(CanAddItem))]
    private void AddItem()
    {
        var row = new RevenueItemRow();
        row.TotalChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(GrandTotal));
            OnPropertyChanged(nameof(GrandTotalText));
        };

        Items.Add(row);
        RefreshItems();
    }

    [RelayCommand]
    private void RemoveItem(RevenueItemRow? row)
    {
        // เหลือบรรทัดเดียวแล้วลบไม่ได้ ไม่งั้นฟอร์มจะว่างจนกรอกต่อไม่ได้
        if (row is null || Items.Count <= 1) return;

        Items.Remove(row);
        RefreshItems();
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
                Step = 2;
                return;

            case 2:
                // กติกาเดียวกับเว็บเดิม: ครบทุกช่อง ชื่อไม่เกิน 70 ตัว จำนวนและราคาตั้งแต่ 1 ขึ้นไป
                if (Items.Any(i => string.IsNullOrWhiteSpace(i.Description)))
                    ErrorMessage = "กรุณากรอกชื่อรายการค่าใช้จ่าย";
                else if (Items.Any(i => i.Description.Trim().Length > 70))
                    ErrorMessage = "ชื่อรายการต้องไม่เกิน 70 ตัวอักษร";
                else if (Items.Any(i => RevenueItemRow.ParseNumber(i.Quantity) is not >= 1m))
                    ErrorMessage = "กรุณากรอกจำนวนหน่วย (ต้องมากกว่า 0)";
                else if (Items.Any(i => RevenueItemRow.ParseNumber(i.UnitPrice) is not >= 1m))
                    ErrorMessage = "กรุณากรอกราคาต่อหน่วย (ต้องมากกว่า 0)";
                else
                    Step = 3;
                return;

            default:
                await SubmitAsync();
                return;
        }
    }

    /// <summary>ใบที่เพิ่งออก หน้าเรียกใช้เปิดให้พิมพ์ต่อ</summary>
    public RevenueTransactionResponse? Result { get; private set; }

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

        var issueDate = DateOnly.FromDateTime(IssueDate);

        var ok = await RunAsync(async () =>
        {
            Result = await _api.PostAsync<RevenueTransactionResponse>("api/transactions", new CreateRevenueTransactionRequest
            {
                ProjectId = _projectId,
                IssueDate = issueDate,
                ResidentId = SelectedResident!.Id,
                PaymentDetail = new RevenuePaymentDetailContract
                {
                    Items = Items.Select((item, index) => new RevenueItemContract
                    {
                        ItemNo = index + 1,
                        Description = item.Description.Trim(),
                        Quantity = RevenueItemRow.ParseNumber(item.Quantity) ?? 1m,
                        UnitPrice = RevenueItemRow.ParseNumber(item.UnitPrice) ?? 0m,
                        Total = item.Total,
                    }).ToList(),
                    GrandTotal = GrandTotal,
                },
                TotalAmount = GrandTotal,
                PaymentMethodId = SelectedMethod!.Id,
                BankName = NeedsBankName ? BankName : null,
                // เว็บเดิมส่ง "-" เมื่อไม่ได้จ่ายด้วยเช็ค
                ChequeNo = NeedsChequeNo ? ChequeNo.Trim() : "-",
                Note = string.IsNullOrWhiteSpace(Note) ? null : Note.Trim(),
                PaymentDate = issueDate,
            });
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
