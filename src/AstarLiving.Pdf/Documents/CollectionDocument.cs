using AstarLiving.Domain.Billing;
using AstarLiving.Pdf.Models;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace AstarLiving.Pdf.Documents;

/// <summary>
/// ใบทวงถาม — พอร์ตจาก collection-layout.helper.ts และ sections/ ของระบบเดิม
/// ตัวเลขระยะและขนาดตัวอักษรคัดมาจากไฟล์เหล่านั้น
///
/// เนื้อความมาจากเทมเพลตที่ผู้ใช้แก้ได้เองในหน้าตั้งค่า (เก็บเป็น HTML)
/// โดยผ่านการแทนที่ token {resident_name} และ {amount} มาแล้วจากชั้นบริการ
///
/// หนึ่งหน้าต่อหนึ่งใบ ครึ่งบนเป็นต้นฉบับ ครึ่งล่างเป็นสำเนา คั่นด้วยเส้นบางสีเทา
/// </summary>
public class CollectionDocument(
    ProjectInfo project,
    IReadOnlyList<CollectionDocumentModel> notices,
    SignInfo signInfo,
    byte[] logo) : IDocument
{
    private const float PageWidth = 595.28f;
    private const float PageHeight = 841.89f;
    private const float Margin = 20f;
    private const float DividerBandHeight = 10f;

    private const string TextColor = "#4D4C4C";
    private const string BodyColor = "#6e6e6e";
    private const float FontSize = 12f;
    private const float BodyFontSize = 9f;

    /// <summary>ความสูงบรรทัดของ pdfmake กับฟอนต์นี้ (12pt สูง 15.6)</summary>
    private const float LineHeight = 1.3f;

    /// <summary>เส้นของระบบเดิมออกมาเป็นสีเทาอ่อน แม้โค้ดเดิมจะระบุสีดำ</summary>
    private const string RuleColor = "#DDDDDD";

    private static readonly float ContentHeight = PageHeight - (Margin * 2);
    private static readonly float HalfHeight = (ContentHeight - DividerBandHeight) / 2f;

    public DocumentMetadata GetMetadata() => DocumentMetadata.Default;

    public void Compose(IDocumentContainer container)
    {
        foreach (var notice in notices)
        {
            container.Page(page =>
            {
                page.Size(PageWidth, PageHeight, Unit.Point);
                page.Margin(Margin, Unit.Point);

                page.DefaultTextStyle(text => text
                    .FontFamily(PdfEnvironment.FontFamily)
                    .FontSize(FontSize)
                    .LineHeight(LineHeight)
                    .FontColor(TextColor));

                page.Content().Column(column =>
                {
                    column.Item().Height(HalfHeight, Unit.Point)
                        .Element(c => ComposeHalf(c, notice, "ต้นฉบับ"));

                    column.Item().Height(DividerBandHeight, Unit.Point).AlignMiddle()
                        .LineHorizontal(0.7f, Unit.Point).LineColor(RuleColor);

                    column.Item().Height(HalfHeight, Unit.Point)
                        .Element(c => ComposeHalf(c, notice, "สำเนา"));
                });
            });
        }
    }

    private void ComposeHalf(IContainer container, CollectionDocumentModel notice, string copyLabel)
    {
        // เทมเพลตยาวเกินครึ่งหน้าให้ย่อลง ดีกว่าสร้างไฟล์ไม่ได้
        container.PaddingTop(5, Unit.Point).ScaleToFit().Column(column =>
        {
            column.Item().Element(c => ComposeHeader(c, copyLabel));

            column.Item().PaddingVertical(2, Unit.Point)
                .LineHorizontal(0.7f, Unit.Point).LineColor(RuleColor);

            column.Item().Element(c => ComposeAddressee(c, notice));

            column.Item().Element(c => ComposeText(c, 9f, notice.IntroductionDetail));
            column.Item().Element(c => ComposeItems(c, notice));
            column.Item().Element(c => ComposeText(
                c, 8f, notice.AdditionalDetail, notice.ClosureText, notice.ClosingWord));

            column.Item().Element(c => ComposeFooter(c, notice));
        });
    }

    private void ComposeHeader(IContainer container, string copyLabel)
    {
        container.PaddingBottom(6, Unit.Point).Row(row =>
        {
            row.Spacing(6, Unit.Point);

            row.ConstantItem(55, Unit.Point).Height(40, Unit.Point).Image(logo).FitUnproportionally();

            row.RelativeItem().PaddingLeft(8, Unit.Point).PaddingTop(2, Unit.Point).Column(column =>
            {
                column.Item().Text($"นิติบุคคลหมู่บ้านจัดสรร {InvoiceDocument.Safe(project.ProjectName)}")
                    .Bold();

                column.Item().Text(
                    $"{InvoiceDocument.Safe(project.ProjectAddress)} โทร. {InvoiceDocument.Safe(project.ProjectTel)}");
            });

            row.ConstantItem(130, Unit.Point).PaddingTop(4, Unit.Point).Column(column =>
            {
                column.Item().AlignCenter().Text("ใบทวงถาม").Bold().FontSize(16);
                column.Item().AlignCenter().Text($"({copyLabel})").Bold();
            });
        });
    }

    private static void ComposeAddressee(IContainer container, CollectionDocumentModel notice)
    {
        container.PaddingBottom(4.2f, Unit.Point).Row(row =>
        {
            row.ConstantItem(393, Unit.Point).Column(column =>
            {
                Field(column, "เรื่อง:", string.Join('\n', PdfHtml.ToLines(notice.Subject)), 70, 14f);
                Field(column, "เรียน:", InvoiceDocument.Safe(notice.CustomerName), 70, FontSize);
            });

            row.RelativeItem().Column(column =>
            {
                Field(column, "วันที่:", InvoiceDocument.Safe(notice.Date), 85, FontSize, alignRight: true);
                Field(column, "บ้านเลขที่:", InvoiceDocument.Safe(notice.HouseNo), 85, FontSize, alignRight: true);
            });
        });
    }

    private static void Field(
        ColumnDescriptor column, string label, string value, float labelWidth, float fontSize,
        bool alignRight = false)
    {
        column.Item().PaddingBottom(-1.6f, Unit.Point).Row(row =>
        {
            row.ConstantItem(labelWidth + 8, Unit.Point).PaddingHorizontal(4, Unit.Point).Text(label).Bold();

            var cell = row.RelativeItem().PaddingHorizontal(4, Unit.Point);
            if (alignRight) cell = cell.AlignRight();

            cell.Text(value).FontSize(fontSize);
        });
    }

    /// <summary>ข้อความจากเทมเพลต ตัวเล็กสีเทา ย่อหน้าเข้ามา 20 หน่วย</summary>
    private static void ComposeText(IContainer container, float top, params string?[] blocks)
    {
        container.PaddingLeft(20, Unit.Point).PaddingTop(top, Unit.Point).PaddingBottom(10, Unit.Point).Column(column =>
        {
            foreach (var line in blocks.SelectMany(PdfHtml.ToLines))
            {
                column.Item().Text(line.Length == 0 ? " " : line)
                    .FontSize(BodyFontSize).FontColor(BodyColor);
            }
        });
    }

    private static void ComposeItems(IContainer container, CollectionDocumentModel notice)
    {
        container.PaddingTop(6.5f, Unit.Point).Table(table =>
        {
            // ['auto', 110, '*', 90, 90] ตามระบบเดิม
            table.ColumnsDefinition(columns =>
            {
                columns.ConstantColumn(48, Unit.Point);
                columns.ConstantColumn(118, Unit.Point);
                columns.RelativeColumn();
                columns.ConstantColumn(98, Unit.Point);
                columns.ConstantColumn(98, Unit.Point);
            });

            table.Header(header =>
            {
                HeaderCell(header.Cell(), "วันที่", Align.Center);
                HeaderCell(header.Cell(), "เลขที่ใบแจ้งหนี้", Align.Center);
                HeaderCell(header.Cell(), "รายการ", Align.Left);
                HeaderCell(header.Cell(), "จำนวนเงิน", Align.Right);
                HeaderCell(header.Cell(), "คงเหลือ", Align.Right);
            });

            // วันที่และเลขที่ใบแจ้งหนี้แสดงเฉพาะแถวแรกของใบ ที่เหลือเว้นว่าง
            // เพื่อให้อ่านเป็นกลุ่มเดียวกันเหมือนระบบเดิม
            for (var i = 0; i < notice.Items.Count; i++)
            {
                var item = notice.Items[i];
                var first = i == 0;

                // ช่องวันที่กว้างพอดีข้อความ ลดระยะซ้ายขวาเพื่อไม่ให้ตกบรรทัด
                table.Cell().PaddingLeft(4, Unit.Point).PaddingVertical(2, Unit.Point)
                    .Text(first ? item.Date : string.Empty);
                BodyCell(table.Cell(), first ? item.InvoiceNo : string.Empty, Align.Center);
                BodyCell(table.Cell(), item.Name, Align.Left);
                BodyCell(table.Cell(), MoneyFormat.Fixed2(item.Amount), Align.Right);
                BodyCell(table.Cell(), MoneyFormat.Fixed2(item.Remain), Align.Right);
            }

            // แถวคั่นก่อนบรรทัดรวม ระบบเดิมเว้นระยะไว้ชัดเจน
            table.Cell().ColumnSpan(5).PaddingTop(11, Unit.Point).PaddingBottom(1, Unit.Point)
                .Text(" ");

            BodyCell(table.Cell().ColumnSpan(2), string.Empty, Align.Left);
            Aligned(table.Cell().PaddingHorizontal(4, Unit.Point), Align.Right)
                .Text("รวมเงินทั้งสิ้น").Bold();
            BodyCell(table.Cell(), string.Empty, Align.Left);
            Aligned(table.Cell().PaddingHorizontal(4, Unit.Point), Align.Right)
                .Text(MoneyFormat.Fixed2(notice.Total)).Bold();
        });
    }

    private enum Align { Left, Center, Right }

    private static IContainer Aligned(IContainer cell, Align align) => align switch
    {
        Align.Right => cell.AlignRight(),
        Align.Center => cell.AlignCenter(),
        _ => cell.AlignLeft(),
    };

    private static void HeaderCell(IContainer cell, string text, Align align) =>
        Aligned(cell.Background("#f2f2f2").PaddingHorizontal(4, Unit.Point)
                    .PaddingVertical(2, Unit.Point), align)
            .Text(text).Bold();

    private static void BodyCell(IContainer cell, string text, Align align) =>
        Aligned(cell.PaddingHorizontal(4, Unit.Point).PaddingVertical(2, Unit.Point), align)
            .Text(text);

    /// <summary>ท้ายใบ: กล่องหมายเหตุทางซ้าย (65%) และช่องลงนามทางขวา (35%)</summary>
    private void ComposeFooter(IContainer container, CollectionDocumentModel notice)
    {
        container.PaddingTop(13.2f, Unit.Point).Row(row =>
        {
            row.RelativeItem(65).AlignLeft().AlignTop().Width(360, Unit.Point)
                .Border(0.7f).BorderColor("#CFCFCF")
                .Padding(4, Unit.Point)
                .Column(column =>
                {
                    column.Item().Text("หมายเหตุ :").Bold().FontColor("#4B4B4B");

                    foreach (var line in PdfHtml.ToFooterLines(notice.TemplateRemark))
                    {
                        column.Item().Text(line.Length == 0 ? " " : line)
                            .FontSize(8).FontColor(BodyColor);
                    }
                });

            row.RelativeItem(35).Column(column =>
            {
                column.Item().PaddingTop(10, Unit.Point).AlignCenter().Width(140, Unit.Point)
                    .LineHorizontal(0.7f, Unit.Point);

                column.Item().PaddingTop(3.5f, Unit.Point).AlignCenter().Text(signInfo.Name).Bold();

                column.Item().PaddingTop(5.3f, Unit.Point).AlignCenter().Text(signInfo.Position)
                    .FontSize(10);

                column.Item().PaddingTop(5, Unit.Point).PaddingLeft(19, Unit.Point).Width(146, Unit.Point).Row(date =>
                {
                    date.ConstantItem(38, Unit.Point).PaddingLeft(4, Unit.Point)
                        .Text("วันที่").FontSize(10);

                    date.RelativeItem().AlignBottom().PaddingBottom(2, Unit.Point)
                        .LineHorizontal(0.8f, Unit.Point).LineColor(RuleColor);
                });
            });
        });
    }
}
