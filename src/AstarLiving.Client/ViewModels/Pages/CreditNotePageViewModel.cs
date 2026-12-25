using AstarLiving.Client.Common;
using AstarLiving.Client.Services;
using AstarLiving.Client.ViewModels.Dialogs;
using AstarLiving.Domain.Enums;
using AstarLiving.Shared.Contracts;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AstarLiving.Client.ViewModels.Pages;

/// <summary>แถวในตารางลดหนี้</summary>
public sealed class CreditNoteRow(ReduceNoticeResponse notice)
{
    public ReduceNoticeResponse Notice { get; } = notice;

    public int Id => Notice.Id;

    public string HouseNo => Notice.Resident?.HouseNo ?? "-";

    public string FullName => Notice.Resident?.FullName ?? "-";

    public string InvNo => Notice.Payment?.InvNo ?? "-";

    /// <summary>"ม.ค. 2568" ปีเต็มแบบคอลัมน์ "เดือนและปี" ของเว็บเดิม</summary>
    public string PeriodText => $"{MonthText} {Notice.Year}";

    public string MonthText => Notice.Month is >= 1 and <= 12 ? ThaiFormat.ShortMonths[Notice.Month - 1] : "-";

    public string YearText => Notice.Year.ToString();

    public string AmountDueText => ThaiFormat.Money2(Notice.Payment?.AmountDue ?? 0m);

    public string FineText => ThaiFormat.Money2(Notice.FeeAmountFine ?? 0m);

    public string CollectionText => ThaiFormat.Money2(Notice.FeeAmountCollection ?? 0m);

    public string TotalText => ThaiFormat.Money2(Notice.FeeAmountTotal ?? 0m);

    public string StatusText => Notice.Status switch
    {
        NoticeStatus.PAID => "ชำระแล้ว",
        NoticeStatus.CANCELLED => "ลดหนี้แล้ว",
        _ => "รอดำเนินการ",
    };

    public string DeductedReason => Notice.DeductedReason ?? "-";

    public string DeductedName => Notice.DeductedName ?? "-";
}

/// <summary>
/// ลดหนี้ — พอร์ตจาก CreditNoteContent.tsx
///
/// ขั้นตอนของระบบเดิม: เลือกใบแจ้งหนี้ → reduce-check → กรอกหมายเหตุ → ยืนยัน → สำเร็จ
/// </summary>
public sealed partial class CreditNotePageViewModel(
    ApiClient api,
    AuthSession session,
    DialogService dialogs,
    DocumentService documents) : ListPageViewModel<CreditNoteRow>(api, session, dialogs)
{
    public override string Title => "ลดหนี้";

    protected override bool UsesHouseFilter => true;

    protected override async Task<PagedResult<CreditNoteRow>> FetchAsync(CancellationToken ct)
    {
        var path = new QueryBuilder("api/v1/reduce")
            .Add("page", Page)
            .Add("limit", PageSize)
            .Add("status", nameof(NoticeStatus.CANCELLED))
            .Add("resident_id", Filters.Applied.ResidentId)
            .Add("inv_no", Filters.Applied.InvoiceNo)
            .Add("year", Filters.Applied.Year)
            .Add("month", Filters.Applied.Month)
            .Add("order_field", OrderField)
            .Add("order_type", OrderType);

        var result = await Api.GetPagedAsync<ReduceNoticeResponse>(path, ct);

        return new PagedResult<CreditNoteRow>(
            result.Items.Select(n => new CreditNoteRow(n)).ToList(),
            result.Page);
    }

    /// <summary>ปุ่ม "ลดหนี้": ขั้นตอนทั้งหมดอยู่ในกล่องเดียว สำเร็จแล้วจึงขึ้นกล่องพิมพ์ใบแจ้งหนี้</summary>
    [RelayCommand]
    private async Task CreateAsync()
    {
        var wizard = new ReducePickerDialogViewModel(Api, Dialogs);
        _ = wizard.InitializeAsync();

        if (!await Dialogs.ShowAsync(wizard) || wizard.Chosen is not { } chosen) return;

        await LoadAsync();

        var notice = chosen.Notice;

        await Dialogs.ShowAsync(new CreditNoteSuccessDialogViewModel(
            documents,
            ProjectId,
            notice.Payment?.Id ?? notice.PaymentId,
            $"ใบแจ้งหนี้-{chosen.HouseNo}-{chosen.PeriodText}"));
    }
}
