using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Windows.Media.Imaging;
using AstarLiving.Client.Common.Dialogs;
using Microsoft.Extensions.Logging;
using Windows.Data.Pdf;
using Windows.Storage.Streams;

namespace AstarLiving.Client.Services;

/// <summary>
/// ข้อความแจ้งเมื่อทำเอกสารไม่สำเร็จ ใช้แทนข้อความกลางของ <see cref="DocumentService"/>
/// ไม่ใส่ Detail = กล่องข้อความสั้นที่มีปุ่ม "ตกลง" เหมือนเว็บเดิม
/// </summary>
public sealed record DocumentError(string Title, string? Detail = null);

/// <summary>
/// ขอเอกสาร PDF จากเครื่องแม่ข่ายแล้วแสดงในโปรแกรม บันทึกลงไฟล์ หรือเปิดด้วยโปรแกรมอ่าน PDF ของเครื่อง
///
/// การดูในโปรแกรมใช้ตัววาด PDF ที่มากับ Windows (Windows.Data.Pdf) จึงใช้งานได้โดยไม่ต้องต่ออินเทอร์เน็ต
/// ส่วนการสั่งพิมพ์จริงทำจากโปรแกรมอ่าน PDF ของเครื่อง
///
/// ไฟล์ถูกเขียนลงโฟลเดอร์ชั่วคราวของผู้ใช้ ไม่ใช่โฟลเดอร์ติดตั้ง
/// </summary>
public sealed class DocumentService(ApiClient api, DialogService dialogs, ILogger<DocumentService> logger)
{
    /// <summary>ดึง PDF ด้วย GET แล้วเปิดให้ดู</summary>
    public Task<bool> OpenAsync(string path, string fileName, CancellationToken ct = default) =>
        FetchAndOpenAsync(() => api.GetFileAsync(path, ct), fileName);

    /// <summary>ดึง PDF ด้วย POST (เส้นทางพิมพ์ที่ต้องส่งเงื่อนไขไปด้วย) แล้วเปิดให้ดู</summary>
    public Task<bool> OpenAsync(string path, object? body, string fileName, CancellationToken ct = default) =>
        FetchAndOpenAsync(() => api.PostFileAsync(path, body, ct), fileName);

    /// <summary>ดูเอกสารในโปรแกรม (ปุ่มรูปตา) ดึงด้วย GET</summary>
    public Task<bool> PreviewAsync(string path, DocumentError? error = null) =>
        ShowPreviewAsync(() => api.GetFileAsync(path), error);

    /// <summary>ดูเอกสารในโปรแกรม สำหรับเส้นทางที่ต้องส่งด้วย POST</summary>
    public Task<bool> PreviewAsync(string path, object? body, DocumentError? error = null) =>
        ShowPreviewAsync(() => api.PostFileAsync(path, body), error);

    /// <summary>ดาวน์โหลด: ให้ผู้ใช้เลือกที่เก็บแล้วบันทึก PDF ลงไป</summary>
    public Task<bool> SaveAsync(Func<Task<byte[]>> fetch, string fileName) => SaveAsync(fetch, fileName, null);

    /// <summary>ดาวน์โหลด พร้อมข้อความแจ้งเมื่อไม่สำเร็จที่ผู้เรียกกำหนดเอง</summary>
    public async Task<bool> SaveAsync(Func<Task<byte[]>> fetch, string fileName, DocumentError? error)
    {
        var picker = new Microsoft.Win32.SaveFileDialog
        {
            FileName = string.Join("_", fileName.Split(Path.GetInvalidFileNameChars())) + ".pdf",
            Filter = "PDF (*.pdf)|*.pdf",
        };

        if (picker.ShowDialog() != true) return false;

        try
        {
            await File.WriteAllBytesAsync(picker.FileName, await fetch());
            return true;
        }
        catch (ApiException ex)
        {
            await ShowErrorAsync(error ?? new DocumentError("ดาวน์โหลดไม่สำเร็จ", ex.Message));
        }
        catch (IOException ex)
        {
            logger.LogWarning(ex, "บันทึกไฟล์ {File} ไม่สำเร็จ", picker.FileName);
            await dialogs.ErrorAsync("ดาวน์โหลดไม่สำเร็จ", "เขียนไฟล์ไม่ได้ ไฟล์อาจเปิดค้างอยู่");
        }

        return false;
    }

    private async Task<bool> ShowPreviewAsync(Func<Task<byte[]>> fetch, DocumentError? error)
    {
        IReadOnlyList<BitmapSource> pages;

        try
        {
            pages = await RenderAsync(await fetch());
        }
        catch (ApiException ex)
        {
            await ShowErrorAsync(error ?? new DocumentError("เปิดเอกสารไม่สำเร็จ", ex.Message));
            return false;
        }
        catch (Exception ex)
        {
            // ไฟล์ที่ได้มาไม่ใช่ PDF หรือตัววาดของ Windows อ่านไม่ได้
            logger.LogWarning(ex, "แสดงเอกสารในโปรแกรมไม่ได้");
            await ShowErrorAsync(error ?? new DocumentError("เปิดเอกสารไม่สำเร็จ", "แสดงไฟล์ PDF ไม่ได้"));
            return false;
        }

        await dialogs.ShowAsync(new PdfPreviewDialogViewModel(pages));
        return true;
    }

    /// <summary>แปลง PDF ทุกหน้าเป็นภาพ ความกว้างเผื่อจอที่ขยายสัดส่วนไว้ให้ตัวหนังสือยังคม</summary>
    private static async Task<IReadOnlyList<BitmapSource>> RenderAsync(byte[] bytes)
    {
        using var input = new InMemoryRandomAccessStream();
        await input.WriteAsync(bytes.AsBuffer());
        input.Seek(0);

        var document = await PdfDocument.LoadFromStreamAsync(input);
        var pages = new List<BitmapSource>();

        for (uint index = 0; index < document.PageCount; index++)
        {
            using var page = document.GetPage(index);
            using var output = new InMemoryRandomAccessStream();
            await page.RenderToStreamAsync(output, new PdfPageRenderOptions { DestinationWidth = 1280 });
            output.Seek(0);

            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = output.AsStream();
            image.EndInit();
            image.Freeze();
            pages.Add(image);
        }

        return pages;
    }

    private Task ShowErrorAsync(DocumentError error) =>
        error.Detail is null
            ? dialogs.ShowAsync(new MessageDialogViewModel(error.Title))
            : dialogs.ErrorAsync(error.Title, error.Detail);

    private async Task<bool> FetchAndOpenAsync(Func<Task<byte[]>> fetch, string fileName)
    {
        try
        {
            var bytes = await fetch();

            AppPaths.EnsureUserDirectories();

            // ใส่เวลาไว้ในชื่อไฟล์ เพื่อไม่ให้ทับไฟล์ที่ผู้ใช้ยังเปิดค้างอยู่
            var safeName = string.Join("_", fileName.Split(Path.GetInvalidFileNameChars()));
            var target = Path.Combine(
                AppPaths.DocumentCache,
                $"{Path.GetFileNameWithoutExtension(safeName)}-{DateTime.Now:HHmmss}.pdf");

            await File.WriteAllBytesAsync(target, bytes);

            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
            return true;
        }
        catch (ApiException ex)
        {
            await dialogs.ErrorAsync("พิมพ์เอกสารไม่สำเร็จ", ex.Message);
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "เขียนไฟล์เอกสารไม่ได้");
            await dialogs.ErrorAsync("บันทึกไฟล์เอกสารไม่ได้", "กรุณาตรวจสอบพื้นที่ว่างในเครื่อง");
            return false;
        }
        catch (Exception ex)
        {
            // ไม่มีโปรแกรมอ่าน PDF ติดตั้งอยู่ ซึ่งเกิดได้บน Windows ที่เพิ่งลงใหม่
            logger.LogWarning(ex, "เปิดไฟล์เอกสารไม่ได้");
            await dialogs.ErrorAsync(
                "เปิดไฟล์เอกสารไม่ได้",
                $"ไฟล์ถูกบันทึกไว้ที่ {AppPaths.DocumentCache} กรุณาเปิดด้วยโปรแกรมอ่าน PDF");
            return false;
        }
    }
}
