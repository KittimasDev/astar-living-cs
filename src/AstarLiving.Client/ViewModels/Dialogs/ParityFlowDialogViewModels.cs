using AstarLiving.Client.Common.Dialogs;
using AstarLiving.Client.Services;
using CommunityToolkit.Mvvm.Input;

namespace AstarLiving.Client.ViewModels.Dialogs;

/// <summary>ลดหนี้สำเร็จ — พอร์ตจาก credit-note/SuccessModal.tsx</summary>
public sealed partial class CreditNoteSuccessDialogViewModel(
    DocumentService documents, int? projectId, int? paymentId, string fileName) : DialogViewModel<bool>
{
    /// <summary>พิมพ์แล้วกล่องยังเปิดอยู่</summary>
    [RelayCommand]
    private Task PrintInvoiceAsync() =>
        projectId is null || paymentId is null
            ? Task.CompletedTask
            : documents.OpenAsync(
                $"api/v1/projects/{projectId}/payments/invoices/pdf/{paymentId}", new { }, fileName);

    [RelayCommand]
    private void Back() => Close(true);
}

/// <summary>ออกใบเสร็จจากหน้ารายการค้างชำระสำเร็จ — พอร์ตจาก overdue/SuccessModal.tsx</summary>
public sealed partial class OverdueReceiptSuccessDialogViewModel(
    ApiClient api, DocumentService documents, int receiptId) : DialogViewModel<bool>
{
    private string Path => $"api/v1/receipts/{receiptId}/print";

    private static string FileName => $"ใบเสร็จ_{DateTime.UtcNow.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)}";

    [RelayCommand]
    private Task DownloadAsync() => documents.SaveAsync(() => api.GetFileAsync(Path), FileName);

    [RelayCommand]
    private Task PrintAsync() => documents.OpenAsync(Path, FileName);

    [RelayCommand]
    private void Back() => Close(true);
}
