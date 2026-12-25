using System.Windows;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.Input;

namespace AstarLiving.Client.Common.Dialogs;

/// <summary>ดูเอกสาร PDF ในโปรแกรม — พอร์ตจาก Modal แสดง PDF ของเว็บเดิม</summary>
public sealed partial class PdfPreviewDialogViewModel(IReadOnlyList<BitmapSource> pages) : DialogViewModel<bool>
{
    public IReadOnlyList<BitmapSource> Pages { get; } = pages;

    public override double DialogWidth => 900;

    public override bool CanDismissByBackdrop => true;

    /// <summary>สูงราว 70% ของหน้าต่าง โดยยังเหลือที่ให้ปุ่มด้านล่างภายในกรอบกล่องซ้อน</summary>
    public double ViewerHeight { get; } =
        Math.Clamp((Application.Current?.MainWindow?.ActualHeight ?? 800) * 0.7, 480, 730);

    [RelayCommand]
    private void Back() => Close(true);
}

/// <summary>ข้อความแจ้งสั้น ๆ ปุ่มเดียว "ตกลง"</summary>
public sealed partial class MessageDialogViewModel(string message) : DialogViewModel<bool>
{
    public string Message { get; } = message;

    public override double DialogWidth => 460;

    public override bool CanDismissByBackdrop => true;

    [RelayCommand]
    private void Confirm() => Close(true);
}
