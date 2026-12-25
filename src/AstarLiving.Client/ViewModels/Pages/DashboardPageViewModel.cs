using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Media;
using AstarLiving.Client.Common;
using AstarLiving.Client.Services;
using AstarLiving.Shared.Contracts;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AstarLiving.Client.ViewModels.Pages;

/// <summary>การ์ดตัวเลขหนึ่งใบบนหัวแดชบอร์ด</summary>
public sealed record SummaryCard(string Label, string Value);

/// <summary>ขีดบนแกนตั้งของกราฟแท่ง</summary>
public sealed record AxisTick(string Text, double Top);

/// <summary>หนึ่งเดือนบนกราฟแท่ง — ระบบเดิมยุบสามคีย์ (billed/paid/unpaid) ของเดือนเดียวกันเป็นแถวเดียว</summary>
public sealed class MonthlyTrendPoint
{
    /// <summary>ความสูงของพื้นที่วาดกราฟเป็นพิกเซล ใช้แปลงยอดเงินเป็นความสูงของแท่ง</summary>
    public const double PlotHeight = 210;

    public string Label { get; init; } = string.Empty;

    public decimal Billed { get; set; }

    public decimal Paid { get; set; }

    public decimal Unpaid { get; set; }

    public double PaidHeight { get; private set; }

    public double UnpaidHeight { get; private set; }

    public string PaidText => Math.Round(Paid).ToString("0", ThaiFormat.Culture);

    public string UnpaidText => Math.Round(Unpaid).ToString("0", ThaiFormat.Culture);

    /// <summary>
    /// แปลงยอดเป็นความสูงเทียบกับยอดสูงสุดของทั้งกราฟ
    /// แท่งที่มียอดแต่เตี้ยมากจะถูกดันให้สูงอย่างน้อย 2 พิกเซล เพื่อไม่ให้ดูเหมือนไม่มีข้อมูล
    /// </summary>
    public void Scale(decimal maximum)
    {
        PaidHeight = ScaleOne(Paid, maximum);
        UnpaidHeight = ScaleOne(Unpaid, maximum);
    }

    private static double ScaleOne(decimal value, decimal maximum)
    {
        if (value <= 0 || maximum <= 0) return 0;

        var height = (double)(value / maximum) * PlotHeight;
        return Math.Max(height, 2);
    }
}

/// <summary>หนึ่งชิ้นของกราฟวงแหวนวิธีชำระเงิน</summary>
public sealed class PaymentMethodSlice
{
    public required string Key { get; init; }

    public required string Label { get; init; }

    public required Brush Color { get; init; }

    public decimal Value { get; init; }

    /// <summary>สัดส่วนเป็นเปอร์เซ็นต์ ทศนิยมหนึ่งตำแหน่ง</summary>
    public decimal Share { get; init; }

    /// <summary>รูปร่างของชิ้นบนวงแหวน ว่างเมื่อวิธีนี้ไม่มียอด</summary>
    public Geometry Slice { get; init; } = Geometry.Empty;

    /// <summary>จุดวางตัวเลขกำกับกลางชิ้น</summary>
    public Point LabelPoint { get; init; }

    public bool HasValue => Value > 0;

    public string ValueText => ThaiFormat.Money(Value);

    public string ShareText => $"{Share.ToString("0.#", ThaiFormat.Culture)}%";
}

/// <summary>
/// แดชบอร์ด — พอร์ตจาก DashboardContent.tsx
///
/// ตัวกรองของระบบเดิมมีสองชั้นที่ซ้อนกันอยู่: ช่วงวันที่ (ซึ่งฝั่ง API ใช้แค่ "เดือน")
/// และปี พ.ศ. ที่ส่งแยกต่างหาก พฤติกรรมนี้ถูกคงไว้ทั้งสองฝั่ง
/// </summary>
public sealed partial class DashboardPageViewModel(ApiClient api, AuthSession session) : PageViewModel
{
    /// <summary>สีของแต่ละวิธีชำระ — ตรงกับ PAYMENT_COLORS ของเว็บเดิม</summary>
    private static readonly (string Key, string Label, string Color)[] MethodLegend =
    [
        ("TRANSFER", "โอนธนาคาร", "#74BA3D"),
        ("CASH", "เงินสด", "#EB6142"),
        ("CHEQUE", "เช็ค", "#F4B740"),
    ];

    public override string Title => "แดชบอร์ด";

    public ObservableCollection<SummaryCard> SummaryCards { get; } = [];

    public ObservableCollection<MonthlyTrendPoint> MonthlyTrend { get; } = [];

    public ObservableCollection<PaymentMethodSlice> PaymentMethods { get; } = [];

    public ObservableCollection<DashboardOutstandingResponse> Outstandings { get; } = [];

    /// <summary>ปี พ.ศ. ที่เลือกอยู่</summary>
    [ObservableProperty]
    private int _selectedYear = ThaiFormat.CurrentBuddhistYear;

    /// <summary>ปีให้เลือกย้อนหลัง 5 ปีและล่วงหน้า 1 ปี</summary>
    public IReadOnlyList<int> AvailableYears { get; } =
        Enumerable.Range(ThaiFormat.CurrentBuddhistYear - 5, 7).Reverse().ToList();

    /// <summary>วันเริ่มของช่วง ฝั่ง API อ่านเฉพาะเดือน</summary>
    [ObservableProperty]
    private DateTime? _startDate = new DateTime(ThaiFormat.NowBangkok.Year, 1, 1);

    [ObservableProperty]
    private DateTime? _endDate = new DateTime(ThaiFormat.NowBangkok.Year, 12, 31);

    [ObservableProperty]
    private bool _isRangeOpen;

    public string StartDateText => RangeText(StartDate);

    public string EndDateText => RangeText(EndDate);

    // ปีที่แสดงในช่องช่วงวันที่ตามช่องเลือกปีเสมอ เหมือนเว็บเดิม
    private string RangeText(DateTime? date) =>
        date is null ? string.Empty : $"{date.Value.Day:00} {ThaiFormat.ShortMonths[date.Value.Month - 1]} {SelectedYear}";

    private int StartMonth => StartDate?.Month ?? 1;

    private int EndMonth => EndDate?.Month ?? 12;

    /// <summary>ค่าสูงสุดบนแกนตั้ง ใช้คำนวณความสูงของแท่งเองเพราะวาดกราฟด้วย XAML ล้วน</summary>
    [ObservableProperty]
    private decimal _trendMaximum = 1;

    public override Task OnNavigatedToAsync() => LoadAsync();

    partial void OnSelectedYearChanged(int value) => RangeChanged();

    partial void OnStartDateChanged(DateTime? value) => RangeChanged();

    partial void OnEndDateChanged(DateTime? value) => RangeChanged();

    private void RangeChanged()
    {
        OnPropertyChanged(nameof(StartDateText));
        OnPropertyChanged(nameof(EndDateText));
        _ = LoadAsync();
    }

    [RelayCommand]
    private async Task LoadAsync()
    {
        var projectId = session.ProjectId;
        if (projectId is null) return;

        await RunAsync(async () =>
        {
            // API อ่านเฉพาะส่วนเดือนของ start_date/end_date ส่วนปีใช้จากคีย์ year ที่เป็น พ.ศ.
            var gregorianYear = ThaiFormat.ToGregorianYear(SelectedYear);

            var path = new QueryBuilder("api/v1/dashboard")
                .Add("project_id", projectId)
                .Add("year", SelectedYear)
                .Add("start_date", $"{gregorianYear:0000}-{StartMonth:00}-01")
                .Add("end_date", $"{gregorianYear:0000}-{EndMonth:00}-28");

            var data = await api.GetAsync<DashboardResponse>(path);
            Apply(data);
        });
    }

    private void Apply(DashboardResponse data)
    {
        SummaryCards.Clear();
        SummaryCards.Add(new SummaryCard("จำนวนลูกบ้าน", ThaiFormat.Integer(data.Summary.TotalResident)));
        SummaryCards.Add(new SummaryCard("ยอดรวมค่าส่วนกลาง (บาท)", ThaiFormat.Number(data.Summary.TotalBilled)));
        SummaryCards.Add(new SummaryCard("ยอดที่ชำระแล้ว (บาท)", ThaiFormat.Number(data.Summary.TotalPaid)));
        SummaryCards.Add(new SummaryCard("ยอดค้างชำระ (บาท)", ThaiFormat.Number(data.Summary.TotalUnpaid)));
        SummaryCards.Add(new SummaryCard("อัตราการชำระ (%)", ThaiFormat.Percent(data.Summary.PaymentRate)));

        ApplyTrend(data.MonthlyTrend);
        ApplyPaymentMethods(data.PaymentMethod);

        _allOutstandings = data.Outstandings.ToList();
        ShowPage(1);
    }

    // ── แบ่งหน้าตารางค้างชำระ หน้าละสิบแถวเหมือนเว็บเดิม ──────────────

    private List<DashboardOutstandingResponse> _allOutstandings = [];

    public ObservableCollection<int> PageNumbers { get; } = [];

    [ObservableProperty]
    private int _page = 1;

    [ObservableProperty]
    private int _totalPages;

    public int TotalItems => _allOutstandings.Count;

    public bool HasPreviousPage => Page > 1;

    public bool HasNextPage => Page < TotalPages;

    [RelayCommand]
    private void GoToPage(int page)
    {
        if (page >= 1 && page <= TotalPages) ShowPage(page);
    }

    [RelayCommand]
    private void PreviousPage() => GoToPage(Page - 1);

    [RelayCommand]
    private void NextPage() => GoToPage(Page + 1);

    private void ShowPage(int page)
    {
        TotalPages = (_allOutstandings.Count + ListPage.PageSize - 1) / ListPage.PageSize;
        Page = page;

        Outstandings.Clear();
        foreach (var row in _allOutstandings.Skip((page - 1) * ListPage.PageSize).Take(ListPage.PageSize))
        {
            Outstandings.Add(row);
        }

        PageNumbers.Clear();
        for (var i = 1; i <= TotalPages; i++) PageNumbers.Add(i);

        OnPropertyChanged(nameof(HasPreviousPage));
        OnPropertyChanged(nameof(HasNextPage));
        OnPropertyChanged(nameof(TotalItems));
    }

    /// <summary>ยุบสามคีย์ของเดือนเดียวกันเป็นแถวเดียว — ตรงกับ normalizeMonthlyTrend ของเว็บเดิม</summary>
    private void ApplyTrend(IEnumerable<DashboardPointResponse> points)
    {
        var byLabel = new Dictionary<string, MonthlyTrendPoint>(StringComparer.Ordinal);
        var ordered = new List<MonthlyTrendPoint>();

        foreach (var point in points)
        {
            if (!byLabel.TryGetValue(point.Label, out var row))
            {
                row = new MonthlyTrendPoint { Label = point.Label };
                byLabel[point.Label] = row;
                ordered.Add(row);
            }

            switch (point.Key)
            {
                case "billed": row.Billed = point.Value; break;
                case "paid": row.Paid = point.Value; break;
                case "unpaid": row.Unpaid = point.Value; break;
            }
        }

        var peak = ordered.Count == 0 ? 0m : ordered.Max(r => Math.Max(r.Paid, r.Unpaid));
        TrendMaximum = peak <= 0 ? 1 : peak;

        // แกนตั้งปัดเป็นเลขกลมสี่ช่วงแบบเดียวกับ recharts ของเว็บเดิม
        var step = NiceStep(TrendMaximum / 4);
        TrendMaximum = step * 4;

        AxisTicks.Clear();
        for (var i = 4; i >= 0; i--)
        {
            AxisTicks.Add(new AxisTick(
                (step * i).ToString("0.##", ThaiFormat.Culture),
                MonthlyTrendPoint.PlotHeight * (4 - i) / 4));
        }

        foreach (var row in ordered) row.Scale(TrendMaximum);

        MonthlyTrend.Clear();
        foreach (var row in ordered) MonthlyTrend.Add(row);
    }

    private static decimal NiceStep(decimal rough)
    {
        if (rough <= 0) return 1;

        var power = 1m;
        while (rough / power >= 1) power *= 10;
        while (rough / power < 0.1m) power /= 10;

        var unit = power == 10 ? 0.1m : 0.05m;
        return Math.Ceiling(rough / power / unit) * unit * power;
    }

    public ObservableCollection<AxisTick> AxisTicks { get; } = [];

    private void ApplyPaymentMethods(IReadOnlyList<DashboardPointResponse> points)
    {
        var total = points.Sum(p => p.Value);

        PaymentMethods.Clear();

        var center = new Point(150, 130);
        var turned = 0d;
        var slices = new Dictionary<string, (Geometry Shape, Point Label)>(StringComparer.Ordinal);

        // วาดตามลำดับของข้อมูล เริ่มสามนาฬิกาแล้วทวนเข็ม เหมือน recharts
        foreach (var point in points)
        {
            var sweep = total <= 0 ? 0d : (double)(point.Value / total) * 360d;
            var start = 90d - turned - sweep;

            slices[point.Key] = (
                DonutGeometry.Build(start, sweep, center, OuterRadius, InnerRadius),
                DonutGeometry.LabelPoint(start, sweep, center, LabelRadius));

            turned += sweep;
        }

        // คำอธิบายกราฟแสดงครบทั้งสามวิธีเสมอ วิธีที่ไม่มียอดจะจางลง
        foreach (var (key, label, color) in MethodLegend)
        {
            var value = points.FirstOrDefault(p => p.Key == key)?.Value ?? 0m;
            var found = slices.TryGetValue(key, out var slice);

            PaymentMethods.Add(new PaymentMethodSlice
            {
                Key = key,
                Label = label,
                Color = MethodBrushes.TryGetValue(key, out var brush) ? brush : System.Windows.Media.Brushes.Gray,
                Value = value,
                Share = total <= 0 ? 0m : Math.Round(value * 100 / total, 1, MidpointRounding.AwayFromZero),
                Slice = found ? slice.Shape : Geometry.Empty,
                LabelPoint = slice.Label,
            });
        }
    }

    // ขนาดของวงแหวน ตรงกับสัดส่วน innerRadius 45 / outerRadius 90 ของเว็บเดิม
    private const double OuterRadius = 90;
    private const double InnerRadius = 45;
    private const double LabelRadius = 114;

    /// <summary>แปลงสีของแต่ละวิธีชำระครั้งเดียวแล้วใช้ซ้ำ ไม่ต้องแปลงใหม่ทุกครั้งที่โหลด</summary>
    private static readonly Dictionary<string, Brush> MethodBrushes = MethodLegend.ToDictionary(
        m => m.Key,
        m =>
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(m.Color));
            brush.Freeze();
            return (Brush)brush;
        },
        StringComparer.Ordinal);
}
