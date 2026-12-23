using System.Globalization;
using System.IO;
using AstarLiving.Client.Common;
using AstarLiving.Client.Services;
using AstarLiving.Shared.Contracts;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AstarLiving.Client.ViewModels.Pages;

/// <summary>แถวหนึ่งในตารางสถานะระบบ</summary>
public sealed record StatusRow(string Label, string Value);

/// <summary>
/// หน้าสำรองฐานข้อมูล — เห็นได้เฉพาะผู้ดูแลระบบสูงสุด
///
/// ก่อนมีหน้านี้ ระบบสำรองฐานข้อมูลให้เฉพาะตอนอัปเดตเวอร์ชันและตอนถอนการติดตั้ง
/// ไฟล์ที่ได้ก็ค้างอยู่บนเครื่องแม่ ดึงออกมาไม่ได้ ถ้าเครื่องแม่พังก็หายไปพร้อมกัน
/// </summary>
public sealed partial class DatabaseBackupPageViewModel(
    BackupApi backups, DialogService dialogs, ServerReadiness readiness) : PageViewModel
{
    private CancellationTokenSource? _running;

    public override string Title => "สำรองฐานข้อมูล";

    public System.Collections.ObjectModel.ObservableCollection<StatusRow> StatusRows { get; } = [];

    [ObservableProperty]
    private string _projectName = string.Empty;

    [ObservableProperty]
    private string? _rowCountNote;

    /// <summary>ข้อความบอกว่ากำลังทำอะไรอยู่ ว่างเมื่อไม่ได้ทำอะไร</summary>
    [ObservableProperty]
    private string? _progressMessage;

    [ObservableProperty]
    private bool _isWorking;

    /// <summary>เตือนล่วงหน้าเมื่อเครื่องแม่ยังไม่พร้อมสำรอง จะได้ไม่ต้องกดแล้วค่อยรู้</summary>
    [ObservableProperty]
    private string? _blockingWarning;

    public bool CanBackup => !IsWorking && BlockingWarning is null;

    // ต้องสั่ง NotifyCanExecuteChanged เอง การแจ้งว่า CanBackup เปลี่ยนอย่างเดียว
    // ไม่ทำให้ปุ่มที่ผูก CanExecute ไว้รู้ตัว ปุ่มจะค้างสถานะเดิมไว้
    partial void OnIsWorkingChanged(bool value) => RefreshCanBackup();

    partial void OnBlockingWarningChanged(string? value) => RefreshCanBackup();

    private void RefreshCanBackup()
    {
        OnPropertyChanged(nameof(CanBackup));
        BackupCommand.NotifyCanExecuteChanged();
        RestoreCommand.NotifyCanExecuteChanged();
    }

    public override Task OnNavigatedToAsync() => RefreshAsync();

    [RelayCommand]
    private async Task RefreshAsync()
    {
        await RunAsync(async () =>
        {
            var status = await backups.GetStatusAsync();
            Apply(status);
        });
    }

    private void Apply(SystemStatusResponse status)
    {
        ProjectName = status.ProjectName;

        BlockingWarning = string.IsNullOrWhiteSpace(status.PgDumpVersion)
            ? "ไม่พบเครื่องมือสำรองฐานข้อมูลบนเครื่องแม่ข่าย กรุณาติดต่อผู้ดูแลระบบ"
            : null;

        RowCountNote = status.RowCountsAreEstimated
            ? "จำนวนแถวเป็นค่าโดยประมาณ เพราะตารางใหญ่เกินกว่าจะนับทันที"
            : null;

        StatusRows.Clear();

        StatusRows.Add(new StatusRow("ขนาดฐานข้อมูล", FormatBytes(status.DatabaseSizeBytes)));
        StatusRows.Add(new StatusRow("พื้นที่ว่างบนเครื่องแม่ข่าย", FormatBytes(status.AvailableDiskBytes)));

        foreach (var row in status.RowCounts)
        {
            StatusRows.Add(new StatusRow(row.Label, row.Rows.ToString("N0", ThaiCulture)));
        }

        StatusRows.Add(new StatusRow("สำรองล่าสุด", FormatLastBackup(status.LastBackupAt)));
        StatusRows.Add(new StatusRow("เวอร์ชันบริการเบื้องหลัง", status.ServerVersion));
        StatusRows.Add(new StatusRow("รุ่นโครงสร้างฐานข้อมูล", status.SchemaVersion));
        StatusRows.Add(new StatusRow("เวอร์ชัน PostgreSQL", status.PostgresVersion));

        StatusRows.Add(new StatusRow(
            "เครื่องมือสำรอง",
            string.IsNullOrWhiteSpace(status.PgDumpVersion) ? "ไม่พบ" : status.PgDumpVersion));
    }

    /// <summary>
    /// สำรองแล้วดาวน์โหลด
    ///
    /// ถามที่เก็บก่อนสั่งสำรอง ไม่ใช่หลัง เพราะบัตรผ่านมีอายุสั้น
    /// ถ้าถามทีหลังแล้วผู้ใช้เลือกช้า บัตรจะหมดอายุก่อนได้ใช้
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanBackup))]
    private async Task BackupAsync()
    {
        var confirmed = await dialogs.ConfirmAsync(
            "สำรองฐานข้อมูล",
            "ไฟล์ที่ได้มีข้อมูลส่วนบุคคลของลูกบ้านทั้งโครงการ กรุณาเก็บไว้ในที่ปลอดภัย\n" +
            "ระหว่างสำรองระบบยังใช้งานได้ตามปกติ แต่อาจช้าลงบ้าง",
            confirmText: "สำรองข้อมูล");

        if (!confirmed) return;

        var target = AskWhereToSave();
        if (target is null) return;

        _running = new CancellationTokenSource();

        try
        {
            IsWorking = true;
            ClearError();

            ProgressMessage = "กำลังสำรองฐานข้อมูล อาจใช้เวลาหลายนาที...";
            var created = await backups.CreateAsync(_running.Token);

            ProgressMessage = $"กำลังดาวน์โหลด {FormatBytes(created.SizeBytes)}...";

            var progress = new Progress<long>(written =>
                ProgressMessage = $"กำลังดาวน์โหลด {FormatBytes(written)} จาก {FormatBytes(created.SizeBytes)}");

            var size = await backups.DownloadToFileAsync(
                created.Token, target, progress, _running.Token);

            ProgressMessage = null;

            await dialogs.SuccessAsync(
                $"สำรองข้อมูลเรียบร้อย\n{target}\nขนาด {FormatBytes(size)}");

            await RefreshAsync();
        }
        catch (OperationCanceledException)
        {
            ProgressMessage = null;
            await dialogs.ErrorAsync("ยกเลิกการสำรองข้อมูลแล้ว");
        }
        catch (ApiException ex)
        {
            ProgressMessage = null;
            await dialogs.ErrorAsync("สำรองข้อมูลไม่สำเร็จ", ex.Message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ProgressMessage = null;
            await dialogs.ErrorAsync("บันทึกไฟล์ไม่สำเร็จ", ex.Message);
        }
        finally
        {
            IsWorking = false;
            _running?.Dispose();
            _running = null;
        }
    }

    /// <summary>
    /// กู้คืนฐานข้อมูลจากไฟล์สำรอง
    ///
    /// ด่านกันพลาดสี่ชั้น เพราะกดผิดครั้งเดียวข้อมูลจริงหายทั้งโครงการ
    ///   1. เตือนให้อ่านก่อนว่าจะเกิดอะไรขึ้น
    ///   2. เครื่องแม่เปิดไฟล์อ่านสารบัญให้ดูว่ามีตารางอะไรบ้าง หยิบไฟล์ถูกตัวไหม
    ///   3. ต้องพิมพ์ชื่อโครงการให้ตรงเป๊ะ กดผ่านรัว ๆ โดยไม่อ่านไม่ได้
    ///   4. เครื่องแม่สำรองของเดิมไว้ก่อนทับเสมอ
    ///
    /// ระหว่างกู้คืนบริการจะหยุดลงชั่วคราว หน้าจอจึงต้องรอจนกลับมาแล้วไปอ่านผล
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanBackup))]
    private async Task RestoreAsync()
    {
        var source = AskWhichFileToRestore();
        if (source is null) return;

        _running = new CancellationTokenSource();

        try
        {
            IsWorking = true;
            ClearError();

            ProgressMessage = "กำลังตรวจไฟล์สำรอง...";

            // ขั้นนี้ยังไม่แตะข้อมูลของจริง ถ้าไฟล์ผิดจะรู้ตั้งแต่ตรงนี้
            var preview = await backups.PreviewRestoreAsync(source, _running.Token);

            ProgressMessage = null;

            if (!await ConfirmRestoreAsync(preview)) return;

            ProgressMessage = "กำลังสำรองข้อมูลเดิมไว้ก่อน...";

            var started = await backups.StartRestoreAsync(
                preview.Token, preview.ConfirmationPhrase, _running.Token);

            await WaitForServerAsync(started);
        }
        catch (OperationCanceledException)
        {
            ProgressMessage = null;
            await dialogs.ErrorAsync("ยกเลิกการกู้คืนแล้ว");
        }
        catch (ApiException ex)
        {
            ProgressMessage = null;
            await dialogs.ErrorAsync("กู้คืนข้อมูลไม่สำเร็จ", ex.Message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ProgressMessage = null;
            await dialogs.ErrorAsync("อ่านไฟล์ไม่สำเร็จ", ex.Message);
        }
        finally
        {
            IsWorking = false;
            _running?.Dispose();
            _running = null;
        }
    }

    /// <summary>
    /// ด่านสุดท้าย ผู้ใช้ต้องพิมพ์ชื่อโครงการเอง
    ///
    /// ตั้งใจให้ลำบากกว่าการกดปุ่ม เพราะผลของการกดผิดคือข้อมูลจริงหายทั้งโครงการ
    /// </summary>
    private async Task<bool> ConfirmRestoreAsync(RestorePreviewResponse preview)
    {
        var tables = preview.Tables.Count > 6
            ? string.Join(", ", preview.Tables.Take(6)) + $" และอีก {preview.Tables.Count - 6} ตาราง"
            : string.Join(", ", preview.Tables);

        var confirmed = await dialogs.ConfirmAsync(
            "กู้คืนฐานข้อมูล",
            $"ไฟล์ {preview.FileName} ({FormatBytes(preview.SizeBytes)})\n" +
            $"มีข้อมูล {preview.TableCount} ตาราง: {tables}\n\n" +
            "ข้อมูลทั้งหมดในระบบตอนนี้จะถูกแทนที่ด้วยข้อมูลในไฟล์นี้ รวมถึงบัญชีผู้ใช้ทุกบัญชี " +
            "หากรหัสผ่านในไฟล์ต่างจากที่ใช้อยู่ ต้องเข้าสู่ระบบด้วยรหัสเดิมของไฟล์\n\n" +
            "ระบบจะสำรองข้อมูลปัจจุบันไว้ก่อนโดยอัตโนมัติ และจะหยุดให้บริการราวหนึ่งถึงสองนาที " +
            "ผู้ใช้คนอื่นที่กำลังใช้งานอยู่จะหลุดออกจากระบบ",
            confirmText: "ดำเนินการต่อ",
            isDestructive: true);

        if (!confirmed) return false;

        var typed = await dialogs.PromptAsync(
            "ยืนยันการกู้คืน",
            $"พิมพ์ \"{preview.ConfirmationPhrase}\" เพื่อยืนยัน",
            placeholder: preview.ConfirmationPhrase,
            maxLength: 200);

        if (typed is null) return false;

        if (!string.Equals(typed.Trim(), preview.ConfirmationPhrase, StringComparison.Ordinal))
        {
            await dialogs.ErrorAsync(
                "ข้อความยืนยันไม่ตรง", "ยกเลิกการกู้คืนแล้ว ข้อมูลเดิมยังอยู่ครบ");

            return false;
        }

        return true;
    }

    /// <summary>
    /// รอให้บริการกลับมาแล้วไปอ่านผล
    ///
    /// ระหว่างนี้เครื่องแม่จะต่อไม่ติดอยู่พักหนึ่ง ซึ่งเป็นเรื่องปกติ ไม่ใช่ความผิดพลาด
    /// จึงต้องบอกผู้ใช้ให้ชัดว่ากำลังรออะไรอยู่ ไม่ใช่ปล่อยให้เห็นข้อความต่อไม่ติดเฉย ๆ
    /// </summary>
    private async Task WaitForServerAsync(RestoreStartedResponse started)
    {
        ProgressMessage = "กำลังกู้คืนข้อมูล ระบบจะหยุดให้บริการชั่วคราว กรุณาอย่าปิดโปรแกรม...";

        // ให้เวลาเครื่องแม่หยุดบริการก่อน ไม่งั้นจะเจอว่ายังต่อติดอยู่
        // แล้วเข้าใจผิดว่ากู้คืนเสร็จแล้วทั้งที่ยังไม่เริ่ม
        await Task.Delay(TimeSpan.FromSeconds(8));

        var status = await readiness.WaitAsync(
            timeout: TimeSpan.FromMinutes(5), ct: CancellationToken.None);

        ProgressMessage = null;

        if (status.State != ServerState.Ready)
        {
            await dialogs.ErrorAsync(
                "ระบบยังไม่กลับมาทำงาน",
                $"{status.Message}\n\nข้อมูลเดิมถูกสำรองไว้ที่เครื่องแม่ข่ายแล้วที่\n{started.SafetyBackupPath}\n\n" +
                "กรุณาติดต่อผู้ดูแลระบบ");

            return;
        }

        var result = await backups.GetRestoreResultAsync();

        if (result.Status == "success")
        {
            await dialogs.SuccessAsync(
                $"{result.Message}\n\nกรุณาเข้าสู่ระบบใหม่ด้วยบัญชีที่อยู่ในไฟล์สำรอง");
        }
        else
        {
            await dialogs.ErrorAsync(
                "กู้คืนข้อมูลไม่สำเร็จ",
                $"{result.Message}\n\nข้อมูลเดิมถูกสำรองไว้ที่\n{started.SafetyBackupPath}");
        }

        await RefreshAsync();
    }

    /// <summary>
    /// ตั้งต้นที่โฟลเดอร์เอกสาร ซึ่งเป็นที่เดียวกับที่ปุ่มสำรองเสนอให้เก็บ
    /// คนส่วนใหญ่จะหาไฟล์เจอตรงนั้น
    /// </summary>
    private static string? AskWhichFileToRestore()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "เลือกไฟล์สำรองที่จะกู้คืน",
            Filter = "ไฟล์สำรองฐานข้อมูล (*.dump)|*.dump",
            DefaultExt = ".dump",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            CheckFileExists = true,
            Multiselect = false,
        };

        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    [RelayCommand]
    private void Cancel() => _running?.Cancel();

    /// <summary>
    /// ตั้งต้นที่โฟลเดอร์เอกสารของผู้ใช้ ไม่ใช่โฟลเดอร์ล่าสุดที่เคยใช้
    /// เพราะโฟลเดอร์ที่ซิงก์ขึ้นคลาวด์จะทำให้ข้อมูลลูกบ้านออกนอกองค์กรโดยไม่ตั้งใจ
    /// </summary>
    private static string? AskWhereToSave()
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "บันทึกไฟล์สำรองฐานข้อมูล",
            Filter = "ไฟล์สำรองฐานข้อมูล (*.dump)|*.dump",
            DefaultExt = ".dump",
            FileName = $"astarliving-{DateTime.Now:yyyyMMdd-HHmmss}.dump",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            OverwritePrompt = true,
        };

        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    private static readonly CultureInfo ThaiCulture = CultureInfo.GetCultureInfo("th-TH");

    private static string FormatBytes(long bytes)
    {
        string[] units = ["ไบต์", "กิโลไบต์", "เมกะไบต์", "กิกะไบต์", "เทระไบต์"];

        double value = bytes;
        var unit = 0;

        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return unit == 0
            ? $"{bytes:N0} {units[0]}"
            : $"{value.ToString("N1", ThaiCulture)} {units[unit]}";
    }

    private static string FormatLastBackup(DateTimeOffset? at) =>
        at is null
            ? "ยังไม่เคยสำรอง"
            : at.Value.ToLocalTime().ToString("dd/MM/yyyy HH:mm น.", ThaiCulture);
}
