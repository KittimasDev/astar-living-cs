using AstarLiving.Domain.Billing;
using AstarLiving.Pdf.Models;
using QuestPDF.Drawing.Exceptions;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace AstarLiving.Pdf.Documents;

/// <summary>
/// ใบเสร็จรับเงิน — พอร์ตจาก receipt-layout.helper.ts
///
/// ใช้โครงครึ่งหน้าเหมือนใบแจ้งหนี้ แต่ระยะขอบเป็น 20 รอบด้าน และเส้นคั่นกลางเป็นเส้นประ
/// ตารางรายการเติมแถวว่างให้เสมอ เพื่อให้ความสูงคงที่ไม่ว่าจะมีกี่รายการ
///
/// เอกสารนี้ใช้กับใบรับเงินอื่น ๆ ด้วย แต่ไม่ใช่แค่เปลี่ยนชื่อหัวเอกสาร
/// ระบบเดิมแยกสองชนิดนี้ออกจากกัน และต่างกันสามจุดที่เห็นได้บนกระดาษ
///   1. ชื่อเอกสาร — "ใบเสร็จรับเงิน" กับ "ใบรับเงินอื่น ๆ"
///   2. ใบรับเงินอื่น ๆ **ไม่มี**บรรทัด "เดือน / Month:"
///   3. ขนาดตัวอักษรส่วนชำระเงิน — ใบเสร็จ 12 ใบรับเงินอื่น ๆ 14
/// </summary>
public class ReceiptDocument(
    ProjectInfo project,
    IReadOnlyList<ReceiptDocumentModel> receipts,
    SignInfo signInfo,
    byte[] logo,
    string title = ReceiptDocument.ReceiptTitle,
    bool advance = false) : IDocument
{
    /// <summary>ชื่อเอกสารของใบเสร็จค่าส่วนกลาง</summary>
    public const string ReceiptTitle = "ใบเสร็จรับเงิน";

    /// <summary>ชื่อเอกสารของใบรับเงินอื่น ๆ — มีช่องว่างหน้า ๆ ตามของเดิม</summary>
    public const string RevenueTitle = "ใบรับเงินอื่น ๆ";

    /// <summary>true เมื่อเป็นใบรับเงินอื่น ๆ ซึ่งจัดวางต่างจากใบเสร็จปกติสามจุด</summary>
    private readonly bool _isRevenue = title == RevenueTitle;

    private const float PageWidth = 595.28f;
    private const float PageHeight = 841.89f;
    private const float DividerBandHeight = 10f;

    /// <summary>pdfmake เว้นข้างเซลล์ตารางข้างละ 4pt เป็นค่าเริ่มต้น</summary>
    private const float CellPad = 4f;

    private const string TextColor = "#4D4C4C";
    private const string HeaderFillColor = "#f2f2f2";

    /// <summary>เส้นที่ระบบเดิมสั่งเป็นสีดำ แต่ pdfmake วาดออกมาเป็นเทาอ่อน</summary>
    private const string RuleColor = "#DFDFDF";

    // ใบล่วงหน้า (invoice-advance-layout.helper.ts) เป็นใบเสร็จอีกแบบ ระยะและขนาดต่างกันเล็กน้อย
    private float MarginX => advance ? 18f : 20f;
    private float MarginY => advance ? 16f : 20f;
    private float ContentWidth => PageWidth - (MarginX * 2);
    private float ContentHeight => PageHeight - (MarginY * 2);
    private float HalfHeight => (ContentHeight - DividerBandHeight) / 2f;
    private float LineScale => advance ? 1.1f : 1f;

    private bool _keepHalves = true;

    /// <summary>
    /// สร้างไฟล์ PDF — ครึ่งหน้าที่ยาวเกินจะย้ายไปหน้าถัดไปทั้งก้อน
    /// ถ้ายาวเกินทั้งหน้าจริง ๆ จึงยอมให้ตัดข้ามหน้า ดีกว่าพิมพ์ไม่ออก
    /// </summary>
    public byte[] Render()
    {
        try
        {
            return this.GeneratePdf();
        }
        catch (DocumentLayoutException)
        {
            _keepHalves = false;
            return this.GeneratePdf();
        }
    }

    private IContainer Keep(IContainer container) => _keepHalves ? container.ShowEntire() : container;

    public DocumentMetadata GetMetadata() => DocumentMetadata.Default;

    public void Compose(IDocumentContainer container)
    {
        foreach (var receipt in receipts)
        {
            // ใบรับเงินอื่น ๆ: ต้นฉบับต่อด้วยสำเนาในหน้าเดียว ส่วนที่ล้นของสำเนาไหลไปหน้าสอง แบบเดียวกับระบบเดิม
            if (_isRevenue)
            {
                ComposePage(container, column =>
                {
                    column.Item().MinHeight(ContentHeight / 2f + 3.4f, Unit.Point)
                        .Element(c => ComposeHalf(c, receipt, "ต้นฉบับ"));
                    column.Item().PaddingTop(2, Unit.Point).Element(c => ComposeHalf(c, receipt, "สำเนา"));
                }, middleLine: true);
                continue;
            }

            // ใบล่วงหน้าของระบบเดิมออกมาสองหน้า หน้าละหนึ่งชุด
            if (advance)
            {
                ComposePage(container, column =>
                    column.Item().Element(c => ComposeHalf(c, receipt, "ต้นฉบับ")),
                    middleLine: true);
                ComposePage(container, column =>
                    column.Item().Element(c => ComposeHalf(c, receipt, "สำเนา")));
                continue;
            }

            ComposePage(container, column =>
            {
                Keep(column.Item()).MinHeight(HalfHeight, Unit.Point)
                    .Element(c => ComposeHalf(c, receipt, "ต้นฉบับ"));

                // เส้นประกลางหน้าไว้ให้ฉีกแยกสำเนา
                column.Item().Height(DividerBandHeight, Unit.Point)
                    .Element(c => DashedDivider.Draw(c, ContentWidth, color: RuleColor));

                Keep(column.Item()).MinHeight(HalfHeight, Unit.Point)
                    .Element(c => ComposeHalf(c, receipt, "สำเนา"));
            });
        }
    }

    private void ComposePage(IDocumentContainer container, Action<ColumnDescriptor> content, bool middleLine = false)
    {
        container.Page(page =>
        {
            page.Size(PageWidth, PageHeight, Unit.Point);
            page.MarginHorizontal(MarginX, Unit.Point);
            page.MarginVertical(MarginY, Unit.Point);
            if (middleLine && !advance)
            {
                // เส้นประของใบรับเงินอื่น ๆ วางที่กึ่งกลางหน้าแบบตายตัว ไม่ดันเนื้อหา
                page.Foreground().ShowOnce().PaddingHorizontal(MarginX, Unit.Point)
                    .PaddingTop(PageHeight / 2f, Unit.Point).Height(2, Unit.Point)
                    .Element(c => DashedDivider.Draw(c, ContentWidth, color: RuleColor));
            }
            else if (advance && middleLine)
            {
                page.Foreground().PaddingHorizontal(MarginX, Unit.Point)
                    .PaddingTop(PageHeight / 2f, Unit.Point)
                    .LineHorizontal(1f, Unit.Point).LineColor(RuleColor);
            }

            page.DefaultTextStyle(text => text
                .FontFamily(PdfEnvironment.FontFamily)
                .FontSize(14)
                .LineHeight(1.29f * LineScale)
                .FontColor(TextColor));

            page.Content().Column(content);
        });
    }

    private void ComposeHalf(IContainer container, ReceiptDocumentModel receipt, string copyLabel)
    {
        container.Column(column =>
        {
            column.Item().Element(c => ComposeHeader(c, copyLabel));

            column.Item()
                .PaddingVertical(advance ? 1 : 2, Unit.Point)
                .LineHorizontal(0.6f, Unit.Point).LineColor(RuleColor);

            column.Item().Element(c => ComposeCustomer(c, receipt));
            column.Item().Element(c => ComposeItems(c, receipt));
            column.Item().PaddingTop(advance ? 2.5f : 1, Unit.Point)
                .Element(c => ComposePayment(c, receipt.Payment, PaymentFontSize, _isRevenue));
            column.Item().Element(ComposeFooter);
        });
    }

    private void ComposeHeader(IContainer container, string copyLabel)
    {
        container.PaddingTop(advance ? 1 : 0, Unit.Point).PaddingBottom(advance ? 1 : 6, Unit.Point).Row(row =>
        {
            // ตำแหน่งข้อความของใบเสร็จกับใบรับเงินอื่น ๆ ต่างกันเพราะระบบเดิมตั้งคอลัมน์โลโก้ไม่เหมือนกัน
            var image = row.ConstantItem(_isRevenue ? 63 : advance ? 60 : 57.5f, Unit.Point)
                .AlignLeft().AlignTop().Width(55, Unit.Point).Height(40, Unit.Point)
                .Image(logo);
            // ใบรับเงินอื่น ๆ ของระบบเดิมยืดโลโก้เต็มกรอบ 55x40 ใบอื่นคงสัดส่วน
            if (_isRevenue) image.FitUnproportionally();
            else image.FitArea();

            row.ConstantItem(_isRevenue ? 344 : advance ? 359f : 349.5f, Unit.Point).Column(column =>
            {
                column.Item().Text($"นิติบุคคลหมู่บ้านจัดสรร {InvoiceDocument.Safe(project.ProjectName)}").Bold();
                column.Item().Text(
                    $"{InvoiceDocument.Safe(project.ProjectAddress)} โทร. {InvoiceDocument.Safe(project.ProjectTel)}");
            });

            row.RelativeItem();

            row.ConstantItem(140, Unit.Point)
                .PaddingTop(advance ? 1 : 4, Unit.Point).PaddingLeft(advance ? 14 : 0, Unit.Point)
                .Column(column =>
                {
                    column.Item().AlignCenter().Text(title).Bold().FontSize(18);
                    column.Item().AlignCenter().Text($"({copyLabel})").Bold().FontSize(advance ? 13 : 12);
                });
        });
    }

    private void ComposeCustomer(IContainer container, ReceiptDocumentModel receipt)
    {
        container.PaddingTop(advance ? 0 : 2, Unit.Point).PaddingBottom(advance ? 0.6f : -0.7f, Unit.Point).Row(row =>
        {
            row.ConstantItem(advance ? 395 : 393, Unit.Point).Column(column =>
            {
                Line(column, "ชื่อ / Name:", InvoiceDocument.Safe(receipt.CustomerName), 78);
                Line(column, "บ้านเลขที่:", InvoiceDocument.Safe(receipt.HouseNo), 78);
                Line(column, "ที่อยู่ / Address:", InvoiceDocument.Safe(receipt.Address), 78, rightInset: 10);
            });

            row.RelativeItem().Column(column =>
            {
                Line(column, "เลขที่ / No.:", InvoiceDocument.Safe(receipt.ReceiptNo), 93, alignRight: true);
                Line(column, "วันที่ / Date:", InvoiceDocument.Safe(receipt.Date), 93, alignRight: true);
                // ใบรับเงินอื่น ๆ ไม่มีบรรทัดนี้ ไม่ใช่มีแล้วเว้นว่าง
                if (!_isRevenue)
                {
                    Line(column, "เดือน / Month:", InvoiceDocument.Safe(receipt.Month), 93, alignRight: true);
                }
            });
        });
    }

    /// <summary>ป้ายกับค่า ความกว้างป้ายรวมที่เว้นข้างเซลล์ของระบบเดิมแล้ว</summary>
    private static void Line(
        ColumnDescriptor column, string label, string value, float labelWidth, bool alignRight = false, float rightInset = 0)
    {
        // ระบบเดิมหดระยะบนล่างของแต่ละแถวข้างละ 1pt บรรทัดที่ตัดภายในแถวจึงห่างกว่าระหว่างแถว
        // ระบบเดิมหดระยะบนล่างของแต่ละแถวข้างละ 1pt บรรทัดที่ตัดภายในแถวจึงห่างกว่าระหว่างแถว
        var item = column.Item().PaddingVertical(-1, Unit.Point);
        item.Row(row =>
        {
            row.ConstantItem(labelWidth, Unit.Point).PaddingLeft(CellPad, Unit.Point).Text(label).Bold();

            var cell = row.RelativeItem().PaddingLeft(CellPad, Unit.Point).PaddingRight(CellPad + rightInset, Unit.Point);
            if (alignRight) cell = cell.AlignRight();

            cell.Text(value);
        });
    }

    private void ComposeItems(IContainer container, ReceiptDocumentModel receipt)
    {
        // ใบล่วงหน้าเว้นข้างเซลล์ 2pt และคอลัมน์ตัวเลขแคบกว่า
        var pad = advance ? 2f : CellPad;

        container.PaddingTop(advance ? 5 : 10, Unit.Point).Table(table =>
        {
            table.ColumnsDefinition(columns =>
            {
                // ['*', 80, 90, 90] ของระบบเดิม บวกที่เว้นข้างเซลล์
                columns.RelativeColumn();
                columns.ConstantColumn(advance ? 64 : 88, Unit.Point);
                columns.ConstantColumn(advance ? 84 : 98, Unit.Point);
                columns.ConstantColumn(advance ? 94 : 98, Unit.Point);
            });

            HeaderCell(table.Cell(), "รายการ", left: true);
            HeaderCell(table.Cell(), "จำนวนหน่วย");
            HeaderCell(table.Cell(), "ราคาต่อหน่วย");
            HeaderCell(table.Cell(), "จำนวนเงิน");

            foreach (var item in receipt.Items)
            {
                var hasValue = (item.Total ?? 0m) != 0m;

                BodyCell(table.Cell(), hasValue ? item.Name ?? " " : " ", left: true);
                // ระบบเดิมเว้นว่างเมื่อจำนวนหรือราคาเป็น 0 เช่นแถวส่วนลด
                BodyCell(table.Cell(), hasValue && (item.Unit ?? 0m) != 0m ? MoneyFormat.Fixed2(item.Unit) : " ");
                BodyCell(table.Cell(), hasValue && (item.Price ?? 0m) != 0m ? MoneyFormat.Fixed2(item.Price) : " ");
                BodyCell(table.Cell(), hasValue ? MoneyFormat.Fixed2(item.Total) : " ");
            }

            // เติมแถวว่างตามระบบเดิม: ใบเสร็จเติมให้ครบ 3 แล้วเว้นอีก 3
            // ใบรับเงินอื่น ๆ เติมให้ครบ 6 แล้วเว้นอีก 1
            var padding = advance ? 2
                : _isRevenue
                ? Math.Max(0, 6 - receipt.Items.Count) + 1
                : (receipt.Items.Count is 1 or 2 ? 3 - receipt.Items.Count : 0) + 3;
            for (var i = 0; i < padding * 4; i++) BodyCell(table.Cell(), " ");

            BodyCell(table.Cell(), " ");
            table.Cell().PaddingHorizontal(pad, Unit.Point)
                // คอลัมน์ของใบล่วงหน้าแคบ ระบบเดิมจึงตัดคำนี้เป็นสองบรรทัด
                .AlignRight().Text(advance ? "รวมเป็นเงินทั้ง\nสิ้น" : "รวมเป็นเงินทั้งสิ้น").Bold();
            BodyCell(table.Cell(), " ");
            table.Cell().PaddingHorizontal(pad, Unit.Point)
                .AlignRight().Text(MoneyFormat.Fixed2(receipt.Total)).Bold();
        });
    }

    /// <summary>
    /// ขนาดตัวอักษรของส่วนชำระเงิน
    /// ระบบเดิมใบเสร็จดึงค่าจาก preset มาได้ 12 ส่วนใบรับเงินอื่น ๆ ไม่ได้ตั้ง จึงเป็น 14
    /// </summary>
    private float PaymentFontSize => _isRevenue ? 14f : 12f;

    /// <summary>ชำระเงินโดย / วันที่ชำระเงิน — หมายเหตุถูกต่อท้ายวันที่ในวงเล็บ</summary>
    internal static void ComposePayment(IContainer container, PaymentInfo? payment, float fontSize, bool dashIsEmpty)
    {
        // ใบรับเงินอื่น ๆ ของระบบเดิมถือว่า "-" คือไม่มีค่า
        bool HasValue(string? v) => !string.IsNullOrWhiteSpace(v) && !(dashIsEmpty && v.Trim() == "-");

        var method = string.Join(' ', new[] { payment?.Name, payment?.BankName, payment?.ChequeNo }
            .Where(HasValue));

        var date = InvoiceDocument.Safe(payment?.IssueDate);
        if (date.Length > 0 && !string.IsNullOrEmpty(payment?.Note)) date = $"{date} *({payment.Note})";

        // ใบรับเงินอื่น ๆ ของระบบเดิมคอลัมน์ป้ายแคบกว่าใบเสร็จ 3pt
        var labelWidth = fontSize * 4.83f - (dashIsEmpty ? 3f : 0f);

        container.DefaultTextStyle(t => t.LineHeight(1.17f)).Column(column =>
        {
            column.Item().Row(row =>
            {
                row.ConstantItem(labelWidth, Unit.Point).PaddingLeft(CellPad, Unit.Point).Text("ชำระเงินโดย:").Bold().FontSize(fontSize);
                row.RelativeItem().Text(method).FontSize(fontSize);
            });

            column.Item().Row(row =>
            {
                row.ConstantItem(labelWidth, Unit.Point).PaddingLeft(CellPad, Unit.Point).Text("วันที่ชำระเงิน:").Bold().FontSize(fontSize);
                row.RelativeItem().Text(date).FontSize(fontSize);
            });
        });
    }

    private void ComposeFooter(IContainer container)
    {
        // เว้นระยะด้วยกล่องแยก ไม่ใช้ PaddingTop เพราะจะถูกเว้นซ้ำเมื่อส่วนท้ายล้นไปหน้าถัดไป
        container.Column(footer =>
        {
        footer.Item().Height(advance ? 5 : 12, Unit.Point);
        footer.Item().Row(row =>
        {
            row.ConstantItem(advance ? 298 : ContentWidth * 0.65f, Unit.Point).AlignTop()
                .PaddingTop(advance ? 2 : 0, Unit.Point)
                .Border(0.7f).BorderColor("#CFCFCF")
                .Padding(CellPad, Unit.Point)
                .Column(column =>
                {
                    column.Item().Text("หมายเหตุ :").Bold().FontSize(12).FontColor("#4B4B4B");

                    // ใบเสร็จและใบรับเงินใช้ receipt_note อย่างเดียว ไม่ถอยไปใช้หมายเหตุใบแจ้งหนี้
                    var source = advance ? project.Remark : project.ReceiptNote;

                    // pdfmake ให้บรรทัดว่างสูงเป็นศูนย์
                    foreach (var line in PdfHtml.ToFooterLines(source).Where(l => l.Trim().Length > 0))
                    {
                        column.Item().Text(line).FontSize(advance ? 10 : 8).FontColor("#6e6e6e");
                    }
                });

            row.RelativeItem().Column(column =>
            {
                column.Item().PaddingTop(advance ? 8 : 10, Unit.Point)
                    .AlignCenter().Width(140, Unit.Point)
                    .LineHorizontal(1f, Unit.Point);

                column.Item().PaddingTop(_isRevenue ? 4.2f : 3, Unit.Point)
                    .AlignCenter().Text(signInfo.Name).Bold().FontSize(advance ? 14 : 12);

                column.Item()
                    .AlignCenter().Text(signInfo.Position).FontSize(advance ? 11 : 10);

                column.Item().PaddingTop(advance ? 5.5f : 5, Unit.Point)
                    .PaddingLeft(advance ? 35 : 0, Unit.Point).Row(dateRow =>
                {
                    dateRow.ConstantItem(38, Unit.Point).PaddingRight(CellPad, Unit.Point)
                        .AlignRight().Text("วันที่").FontSize(advance ? 12 : 10);

                    dateRow.ConstantItem(108, Unit.Point).PaddingHorizontal(CellPad, Unit.Point)
                        .PaddingTop(9, Unit.Point)
                        .LineHorizontal(0.8f, Unit.Point).LineColor(RuleColor);
                });
            });
        });
        });
    }

    private void HeaderCell(IContainer cell, string text, bool left = false)
    {
        var container = cell.Background(HeaderFillColor)
            .PaddingHorizontal(advance ? 2 : CellPad, Unit.Point);
        var aligned = left ? container : container.AlignRight();
        aligned.Text(text).Bold();
    }

    private void BodyCell(IContainer cell, string text, bool left = false)
    {
        var container = cell.PaddingHorizontal(advance ? 2 : CellPad, Unit.Point);
        var aligned = left ? container : container.AlignRight();
        aligned.Text(text);
    }
}
