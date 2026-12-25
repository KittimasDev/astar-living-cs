using System.Windows;
using AstarLiving.Client.ViewModels;

namespace AstarLiving.Client.Views;

public partial class LoginWindow : Window
{
    public LoginWindow(LoginViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;

        ViewModel = viewModel;
        viewModel.SignedIn += OnSignedIn;

        // ให้เคอร์เซอร์อยู่ที่ช่องแรกทันที ผู้ใช้จะได้พิมพ์ได้เลยโดยไม่ต้องคลิก
        // แล้วรอเครื่องแม่ข่ายเบื้องหลัง เผื่อผู้ใช้เพิ่งเปิดเครื่องแล้วกดโปรแกรมทันที
        Loaded += (_, _) =>
        {
            UsernameBox.Focus();
            _ = viewModel.WaitForServerAsync(_closing.Token);
        };

        Closed += (_, _) => _closing.Cancel();
    }

    /// <summary>แทน message ของเว็บเดิมที่ค้างอยู่สามวินาที</summary>
    public void ShowNotice(string text, bool warning)
    {
        NoticeText.Text = text;
        NoticeBar.SetResourceReference(
            System.Windows.Controls.Border.BorderBrushProperty, warning ? "WarningBrush" : "BorderSubtleBrush");
        NoticeBar.Visibility = Visibility.Visible;

        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            NoticeBar.Visibility = Visibility.Collapsed;
        };
        timer.Start();
    }

    private void OnRevealClick(object sender, RoutedEventArgs e)
    {
        var show = RevealToggle.IsChecked == true;

        if (show) RevealBox.Text = PasswordBox.Password;
        RevealBox.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        PasswordBox.Visibility = show ? Visibility.Collapsed : Visibility.Visible;

        // ไม่ทิ้งรหัสผ่านเป็นตัวอักษรค้างไว้ในช่องที่ซ่อนอยู่
        if (!show) RevealBox.Clear();
    }

    private void OnRevealChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (RevealToggle.IsChecked == true) PasswordBox.Password = RevealBox.Text;
    }

    private readonly CancellationTokenSource _closing = new();

    public LoginViewModel ViewModel { get; }

    /// <summary>true เมื่อปิดหน้าต่างเพราะเข้าสู่ระบบสำเร็จ ไม่ใช่เพราะผู้ใช้กดปิด</summary>
    public bool SignedIn { get; private set; }

    private void OnSignedIn(object? sender, EventArgs e)
    {
        // ตั้งธงก่อนปิดเสมอ ตัวจัดการเหตุการณ์ Closed ใช้ค่านี้ตัดสินว่าจะไปหน้าหลักหรือปิดโปรแกรม
        // (ห้ามใช้ DialogResult เพราะหน้าต่างนี้เปิดด้วย Show ไม่ใช่ ShowDialog)
        SignedIn = true;
        Close();
    }
}
