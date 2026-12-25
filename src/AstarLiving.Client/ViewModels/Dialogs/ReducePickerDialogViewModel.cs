using System.Collections.ObjectModel;
using AstarLiving.Client.Common;
using AstarLiving.Client.Common.Dialogs;
using AstarLiving.Client.Services;
using AstarLiving.Client.ViewModels.Pages;
using AstarLiving.Domain.Enums;
using AstarLiving.Shared.Contracts;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AstarLiving.Client.ViewModels.Dialogs;

/// <summary>แถวในตารางเลือกใบแจ้งหนี้ ยอดเงินอ่านจากงวด (payment) เหมือน CreditNoteSelectModal.tsx</summary>
public sealed partial class ReducePickerRow(CreditNoteRow row, int number) : ObservableObject
{
    public CreditNoteRow Row { get; } = row;

    public int Number { get; } = number;

    [ObservableProperty]
    private bool _isChosen;

    private PaymentResponse? Payment => Row.Notice.Payment;

    public string InvNo => Row.InvNo;

    public string HouseNo => Row.HouseNo;

    public string FullName => Row.FullName;

    public string AmountDueText => ThaiFormat.Money2(Payment?.AmountDue ?? 0m);

    public string FineText => ThaiFormat.Money2(Payment?.Fine ?? 0m);

    public string CollectionText => ThaiFormat.Money2(Payment?.CollectionFee ?? 0m);

    public string TotalDueText => ThaiFormat.Money2(Payment?.TotalDue ?? 0m);

    public string PeriodText => Row.PeriodText;
}

/// <summary>บรรทัดในตารางของหน้ากรอกหมายเหตุ ค่าทวงถามและเบี้ยปรับเป็นแถวแดงยอด 0</summary>
public sealed record ReduceLine(string Name, int Unit, decimal Price, bool IsRed)
{
    public string PriceText => ThaiFormat.Money2(Price);

    public string TotalText => ThaiFormat.Money2(Price * Unit);
}

/// <summary>
/// ขั้นตอนลดหนี้ — พอร์ตจาก CreditNoteSelectModal.tsx, PaymentMethodModal.tsx และ ConfirmModal.tsx
///
/// 1. เลือกใบแจ้งหนี้ (ตรวจยอดค้างเดือนก่อน)  2. กรอกหมายเหตุ  3. ยืนยัน
/// </summary>
public sealed partial class ReducePickerDialogViewModel(ApiClient api, DialogService dialogs) : DialogViewModel<bool>
{
    private const int PickerPageSize = 10;
    private const int NoteLimit = 50;

    /// <summary>คำขอล่าสุด ผลของคำค้นก่อนหน้าที่กลับมาช้าจะถูกทิ้ง</summary>
    private int _request;

    public override double DialogWidth => Step switch { 1 => 1360, 2 => 1100, _ => 400 };

    [ObservableProperty]
    private int _step = 1;

    public bool IsStep1 => Step == 1;

    public bool IsStep2 => Step == 2;

    public bool IsStep3 => Step == 3;

    partial void OnStepChanged(int value)
    {
        ClearError();
        OnPropertyChanged(nameof(IsStep1));
        OnPropertyChanged(nameof(IsStep2));
        OnPropertyChanged(nameof(IsStep3));
        OnPropertyChanged(nameof(DialogWidth));
    }

    // ── ขั้นที่ 1: เลือกใบแจ้งหนี้ ────────────────────────────────────────────

    public ObservableCollection<ReducePickerRow> Rows { get; } = [];

    /// <summary>ใบที่เลือกไว้ คงอยู่แม้เปลี่ยนหน้าหรือค้นหาใหม่</summary>
    public CreditNoteRow? Chosen { get; private set; }

    [ObservableProperty]
    private ReducePickerRow? _current;

    partial void OnCurrentChanged(ReducePickerRow? value)
    {
        if (value is null) return;

        Chosen = value.Row;
        foreach (var row in Rows) row.IsChosen = ReferenceEquals(row, value);
    }

    [ObservableProperty]
    private string _search = string.Empty;

    partial void OnSearchChanged(string value)
    {
        Page = 1;
        _ = LoadPageAsync();
    }

    // ชื่อสมาชิกชุดนี้ตรงกับ ListPageViewModel เพื่อใช้ PaginationBar ตัวเดิมได้
    public ObservableCollection<int> PageNumbers { get; } = [];

    [ObservableProperty]
    private int _page = 1;

    [ObservableProperty]
    private int _totalPages;

    public bool HasPreviousPage => Page > 1;

    public bool HasNextPage => Page < TotalPages;

    [RelayCommand]
    private Task GoToPageAsync(int page)
    {
        if (page < 1 || page > Math.Max(TotalPages, 1) || page == Page) return Task.CompletedTask;

        Page = page;
        return LoadPageAsync();
    }

    [RelayCommand]
    private Task PreviousPageAsync() => GoToPageAsync(Page - 1);

    [RelayCommand]
    private Task NextPageAsync() => GoToPageAsync(Page + 1);

    public Task InitializeAsync() => LoadPageAsync();

    private async Task LoadPageAsync()
    {
        var request = ++_request;

        try
        {
            // ส่ง payment_status ซ้ำสองครั้ง ซึ่ง API รับเป็นรายการได้แน่นอน
            var path = new QueryBuilder("api/v1/reduce")
                .Add("payment_status", nameof(PaymentStatus.NOT_PAY))
                .Add("payment_status", nameof(PaymentStatus.PARTIAL_PAY))
                .Add("inv_no", Search.Trim())
                .Add("page", Page)
                .Add("limit", PickerPageSize);

            var result = await api.GetPagedAsync<ReduceNoticeResponse>(path);

            if (request != _request) return;

            ClearError();
            Rows.Clear();

            var number = (Page - 1) * PickerPageSize;
            foreach (var notice in result.Items) Rows.Add(new ReducePickerRow(new CreditNoteRow(notice), ++number));

            Current = Rows.FirstOrDefault(r => r.Row.Id == Chosen?.Id);

            TotalPages = result.TotalPage;
            RebuildPageNumbers();
        }
        catch (ApiException ex)
        {
            if (request == _request) ErrorMessage = ex.Message;
        }
    }

    private void RebuildPageNumbers()
    {
        const int window = 7;

        var first = Math.Max(1, Page - (window / 2));
        var last = Math.Min(TotalPages, first + window - 1);
        first = Math.Max(1, last - window + 1);

        PageNumbers.Clear();
        for (var i = first; i <= last; i++) PageNumbers.Add(i);

        OnPropertyChanged(nameof(HasPreviousPage));
        OnPropertyChanged(nameof(HasNextPage));
    }

    /// <summary>มียอดค้างเดือนก่อน หรือตรวจไม่ได้ จบขั้นตอนทันทีเหมือนเว็บเดิม</summary>
    [RelayCommand]
    private async Task NextAsync()
    {
        if (Chosen is not { } chosen)
        {
            await dialogs.ErrorAsync("กรุณาเลือกใบแจ้งหนี้");
            return;
        }

        ReduceCheckResponse? check = null;

        var checkedOk = await RunAsync(async () =>
            check = await api.GetAsync<ReduceCheckResponse>($"api/v1/reduce-check/{chosen.Id}"));

        if (!checkedOk || check is null || check.PreviousMonthHasOutstanding)
        {
            await dialogs.ErrorAsync("ไม่สามารถลดหนี้ได้", "เนี่องจากลูกบ้านมียอดค้างชำระในเดือนก่อน");
            Close(false);
            return;
        }

        await OpenReasonAsync();
    }

    // ── ขั้นที่ 2: หมายเหตุ ───────────────────────────────────────────────────

    public ObservableCollection<ReduceLine> Lines { get; } = [];

    [ObservableProperty]
    private string _invNoLine = string.Empty;

    [ObservableProperty]
    private string _nameLine = string.Empty;

    [ObservableProperty]
    private string _houseLine = string.Empty;

    [ObservableProperty]
    private string _oldTotalText = string.Empty;

    [ObservableProperty]
    private string _totalText = string.Empty;

    [ObservableProperty]
    private string _note = string.Empty;

    [ObservableProperty]
    private string? _noteError;

    partial void OnNoteChanged(string value) => NoteError = null;

    private async Task OpenReasonAsync()
    {
        Note = string.Empty;
        NoteError = null;
        Lines.Clear();
        Fill(null);
        Step = 2;

        await RunAsync(async () =>
            Fill(await api.GetAsync<ReduceNoticeResponse>($"api/v1/reduce/{Chosen!.Id}")));
    }

    private void Fill(ReduceNoticeResponse? detail)
    {
        var payment = detail?.Payment;

        InvNoLine = $"เลขที่ใบแจ้งหนี้: {payment?.InvNo ?? "-"}";
        NameLine = $"ชื่อ: {detail?.Resident?.FullName ?? "-"}";
        HouseLine = $"บ้านเลขที่: {detail?.Resident?.HouseNo ?? "-"}";
        OldTotalText = ThaiFormat.Money2(payment?.TotalDue ?? 0m);
        TotalText = ThaiFormat.Money2(payment?.AmountDue ?? 0m);

        Lines.Clear();
        if (detail is null) return;

        int month = payment?.Month ?? 0;
        int year = payment?.Year ?? 0;

        var current = Label(month, year);
        var previous = month == 1 ? Label(12, year - 1) : Label(month - 1, year);

        Lines.Add(new ReduceLine($"ค่าส่วนกลาง{current}", 1, payment?.AmountDue ?? 0m, false));
        Lines.Add(new ReduceLine($"ค่าทวงถาม{previous}", 1, 0m, true));
        Lines.Add(new ReduceLine($"ค่าเบี้ยปรับ{previous}", 1, 0m, true));

        static string Label(int month, int year) =>
            month is >= 1 and <= 12 && year > 0 ? $" ({ThaiFormat.MonthYear(month, year)})" : string.Empty;
    }

    [RelayCommand]
    private void SubmitReason()
    {
        if (string.IsNullOrEmpty(Note))
        {
            NoteError = "กรุณากรอกหมายเหตุ";
            return;
        }

        if (Note.Length > NoteLimit)
        {
            NoteError = "หมายเหตุต้องไม่เกิน 50 ตัวอักษร";
            return;
        }

        Step = 3;
    }

    // ── ขั้นที่ 3: ยืนยัน ─────────────────────────────────────────────────────

    [RelayCommand]
    private async Task ConfirmAsync()
    {
        var ok = await RunAsync(async () =>
            await api.PatchAsync<CancelReduceResponse>(
                $"api/v1/reduce/{Chosen!.Id}",
                new CancelReduceRequest { DeductedReason = Note }));

        if (ok) Close(true);
    }

    [RelayCommand]
    private async Task BackAsync()
    {
        if (IsBusy) return;

        switch (Step)
        {
            case 1:
                Close(false);
                return;

            case 2:
                Step = 1;
                return;

            default:
                // เว็บเดิมโหลดหน้าหมายเหตุใหม่ทุกครั้งที่ย้อนกลับมา
                await OpenReasonAsync();
                return;
        }
    }
}
