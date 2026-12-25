using AstarLiving.Client.Common;
using AstarLiving.Client.Services;
using AstarLiving.Client.ViewModels.Dialogs;
using AstarLiving.Domain.Enums;
using AstarLiving.Shared.Contracts;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AstarLiving.Client.ViewModels.Pages;

/// <summary>แถวในตารางใบแจ้งหนี้</summary>
public sealed class InvoiceRow(PaymentResponse payment)
{
    public PaymentResponse Payment { get; } = payment;

    public int Id => Payment.Id;

    public string InvNo => Payment.InvNo ?? "-";

    public string HouseNo => Payment.Resident?.HouseNo ?? "-";

    public string FullName => Payment.Resident?.FullName ?? "-";

    public string PeriodText => ThaiFormat.MonthYear(Payment.Month, Payment.Year);

    public string MonthText => Payment.Month is >= 1 and <= 12 ? ThaiFormat.ShortMonths[Payment.Month - 1] : "-";

    public string YearText => Payment.Year.ToString();

    public string AmountDueText => ThaiFormat.Money2(Payment.AmountDue);

    public string FineText => ThaiFormat.Money2(Payment.Fine ?? 0m);

    public string CollectionFeeText => ThaiFormat.Money2(Payment.CollectionFee ?? 0m);

    public string TotalDueText => ThaiFormat.Money2(Payment.TotalDue);

    public string IssueDateText => ThaiFormat.DocumentDate(Payment.PaymentDate);

    public string StatusText => Payment.Status switch
    {
        PaymentStatus.PAID => "ชำระแล้ว",
        PaymentStatus.PARTIAL_PAY => "ชำระบางส่วน",
        PaymentStatus.CANCELLED => "ยกเลิก",
        _ => "ยังไม่ชำระ",
    };

    /// <summary>งวดที่เกิดจากใบแจ้งหนี้ล่วงหน้า แสดงป้ายกำกับไว้ให้เห็นชัด</summary>
    public string KindText => Payment.Advance ? "ล่วงหน้า" : "ปกติ";

    public bool IsAdvance => Payment.Advance;
}

/// <summary>
/// ใบแจ้งหนี้ — พอร์ตจาก PaymentContent.tsx
///
/// งวดที่จะออกถัดไปถูกตัดสินโดยฝั่ง API เสมอ (InvoicePeriodResolver)
/// ฝั่งหน้าจอห้ามเดาเอง ไม่อย่างนั้นจะออกซ้ำหรือข้ามงวดได้
/// </summary>
public sealed partial class InvoicePageViewModel(
    ApiClient api,
    AuthSession session,
    DialogService dialogs,
    DocumentService documents) : ListPageViewModel<InvoiceRow>(api, session, dialogs)
{
    public override string Title => "ใบแจ้งหนี้";

    protected override bool UsesHouseFilter => true;

    public bool CanDeletePeriod => Filters.Applied is { Year: not null, Month: not null };

    protected override async Task<PagedResult<InvoiceRow>> FetchAsync(CancellationToken ct)
    {
        if (ProjectId is null) return PagedResult<InvoiceRow>.Empty;

        var path = new QueryBuilder($"api/v1/projects/{ProjectId}/payments")
            .Add("page", Page)
            .Add("limit", PageSize)
            .Add("resident_id", Filters.Applied.ResidentId)
            .Add("inv_no", Filters.Applied.InvoiceNo)
            .Add("year", Filters.Applied.Year)
            .Add("month", Filters.Applied.Month)
            // หน้าเว็บเดิมแสดงเฉพาะใบแจ้งหนี้ปกติ ใบล่วงหน้าไม่ขึ้นในรายการนี้
            .Add("advance", false)
            .Add("order_field", OrderField)
            .Add("order_type", OrderType);

        var result = await Api.GetPagedAsync<PaymentResponse>(path, ct);

        return new PagedResult<InvoiceRow>(result.Items.Select(p => new InvoiceRow(p)).ToList(), result.Page);
    }

    /// <summary>ออกใบแจ้งหนี้ทั้งงวด</summary>
    [RelayCommand]
    private async Task CreateAsync()
    {
        if (ProjectId is null)
        {
            await Dialogs.ErrorAsync("บัญชีนี้ยังไม่ได้ผูกกับโครงการ");
            return;
        }

        var wizard = new InvoiceWizardDialogViewModel(Api, Dialogs, ProjectId.Value);
        _ = wizard.InitializeAsync();

        if (!await Dialogs.ShowAsync(wizard)) return;

        await LoadAsync();

        // เว็บเดิมเปิดหน้าสำเร็จที่พิมพ์ใบแจ้งหนี้ของงวดนี้ได้ทันที
        var print = await Dialogs.ConfirmAsync(
            "ออกใบแจ้งหนี้สำเร็จ",
            "ต้องการเปิดไฟล์ PDF เพื่อพิมพ์หรือบันทึกหรือไม่",
            confirmText: "พิมพ์ไฟล์ PDF",
            cancelText: "ย้อนกลับ");

        if (!print || wizard.Result is not { } result) return;

        await documents.OpenAsync(
            $"api/v1/projects/{ProjectId}/payments/invoices/pdf",
            new { month = result.Month, year = result.Year, payment_ids = result.PaymentIds },
            $"ใบแจ้งหนี้-{result.Month:00}-{result.Year}");
    }

    /// <summary>ออกใบแจ้งหนี้ล่วงหน้าให้บ้านเดียวหลายเดือน</summary>
    [RelayCommand]
    private async Task CreateAdvanceAsync()
    {
        if (ProjectId is null) return;

        var dialog = new AdvanceInvoiceDialogViewModel(Api, Dialogs, ProjectId.Value);
        await dialog.InitializeAsync();

        if (!await Dialogs.ShowAsync(dialog)) return;

        await LoadAsync();

        var print = await Dialogs.ConfirmAsync(
            "ออกใบเสร็จสำเร็จ",
            "ต้องการเปิดไฟล์ PDF เพื่อพิมพ์หรือบันทึกหรือไม่",
            confirmText: "พิมพ์ไฟล์ PDF",
            cancelText: "ย้อนกลับ");

        if (print && dialog.InvNo is { } invNo)
        {
            await documents.OpenAsync(
                $"api/v1/projects/{ProjectId}/payments/advance-invoices/pdf",
                new { inv_no = invNo },
                $"ใบเสร็จล่วงหน้า-{invNo}");
        }
    }

    /// <summary>ชื่อไฟล์แบบเดียวกับที่เว็บเดิมตั้งให้ตอนดาวน์โหลด</summary>
    private static string FileNameOf(InvoiceRow row) =>
        $"ใบแจ้งหนี้ {row.FullName} {row.Payment.Month:00}-{row.Payment.Year}";

    [RelayCommand]
    private Task ViewAsync(InvoiceRow? row) =>
        row is null || ProjectId is null
            ? Task.CompletedTask
            : documents.PreviewAsync($"api/v1/projects/{ProjectId}/payments/invoices/pdf/{row.Id}", new { });

    [RelayCommand]
    private Task DownloadAsync(InvoiceRow? row) =>
        row is null || ProjectId is null
            ? Task.CompletedTask
            : documents.SaveAsync(
                () => Api.PostFileAsync($"api/v1/projects/{ProjectId}/payments/invoices/pdf/{row.Id}", new { }),
                FileNameOf(row));

    // เส้นทางพิมพ์เป็น POST ที่บังคับให้มี body จึงต้องส่ง object ว่างไปแม้ไม่มีเงื่อนไขเพิ่ม
    [RelayCommand]
    private Task PrintAsync(InvoiceRow? row) =>
        row is null || ProjectId is null
            ? Task.CompletedTask
            : documents.OpenAsync(
                $"api/v1/projects/{ProjectId}/payments/invoices/pdf/{row.Id}",
                new { },
                $"ใบแจ้งหนี้-{row.HouseNo}-{row.PeriodText}");

    /// <summary>พิมพ์ใบแจ้งหนี้ทั้งงวดรวมเป็นไฟล์เดียว ต้องเลือกเดือนและปีก่อน</summary>
    [RelayCommand]
    private async Task PrintPeriodAsync()
    {
        if (ProjectId is null) return;

        if (!CanDeletePeriod)
        {
            await Dialogs.ErrorAsync("กรุณาเลือกเดือนและปี แล้วกดค้นหาก่อน", "การพิมพ์ทั้งงวดต้องระบุงวดที่ต้องการ");
            return;
        }

        await documents.OpenAsync(
            $"api/v1/projects/{ProjectId}/payments/invoices/pdf",
            new { month = Filters.Applied.Month!.Value, year = Filters.Applied.Year },
            $"ใบแจ้งหนี้-{ThaiFormat.FullMonths[Filters.Applied.Month!.Value - 1]}-{Filters.Applied.Year}");
    }

    /// <summary>
    /// ลบใบแจ้งหนี้ทั้งงวด ใช้เมื่อออกผิดงวดแล้วต้องการเริ่มใหม่
    /// เป็นคำสั่งที่ย้อนกลับไม่ได้ จึงให้ยืนยันสองชั้นเหมือนระบบเดิม
    /// </summary>
    [RelayCommand]
    private async Task DeletePeriodAsync()
    {
        if (ProjectId is null) return;

        if (!CanDeletePeriod)
        {
            await Dialogs.ErrorAsync("กรุณาเลือกเดือนและปี แล้วกดค้นหาก่อน", "การลบทั้งงวดต้องระบุงวดที่ต้องการลบ");
            return;
        }

        var confirmed = await Dialogs.ConfirmAsync(
            $"ยืนยันการลบใบแจ้งหนี้งวด {ThaiFormat.FullMonths[Filters.Applied.Month!.Value - 1]} {Filters.Applied.Year}",
            "ใบแจ้งหนี้ทุกใบของงวดนี้จะถูกลบ และย้อนกลับไม่ได้",
            confirmText: "ลบทั้งงวด",
            isDestructive: true);

        if (!confirmed) return;

        var done = await RunAsync(async () =>
        {
            var result = await Api.DeleteAsync<DeleteByMonthResult>(
                $"api/v1/projects/{ProjectId}/payments/month/{Filters.Applied.Month}/{Filters.Applied.Year}");

            await Dialogs.SuccessAsync($"ลบใบแจ้งหนี้แล้ว {result.Deleted} ใบ");
        });

        if (done) await LoadAsync();
    }
}
