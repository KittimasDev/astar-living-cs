using Xunit;
using System.Text.Json;
using AstarLiving.Api.Modules.Printing;
using AstarLiving.Shared.Api;
using AstarLiving.Shared.Contracts;

namespace AstarLiving.Api.Tests;

/// <summary>ชื่อฟิลด์และรูปแบบข้อมูลที่ต้องตรงกับหน้าเว็บของระบบเดิม</summary>
public class ContractShapeTests
{
    [Fact]
    public void Money_sent_as_text_is_accepted_and_written_back_as_number()
    {
        var item = JsonSerializer.Deserialize<RevenueItemContract>(
            """{"itemNo":1,"description":"ค่าบัตรผ่าน","unitPrice":"500.50","total":500.5}""", AstarJson.Options)!;

        Assert.Equal(1, item.ItemNo);
        Assert.Equal(500.50m, item.UnitPrice);

        var json = JsonSerializer.Serialize(item, AstarJson.Options);
        Assert.Contains("\"itemNo\":1", json);
        Assert.Contains("\"unitPrice\":500.50", json);
    }

    [Fact]
    public void Invoice_period_uses_the_legacy_key_names()
    {
        var json = JsonSerializer.Serialize(new InvoicePeriodResponse(), AstarJson.Options);

        foreach (var key in new[] { "monthTH", "isPayment", "isSupplement" })
            Assert.Contains($"\"{key}\"", json);
    }

    [Fact]
    public void Advance_preview_nests_amounts_under_summary()
    {
        var json = JsonSerializer.Serialize(new AdvanceInvoicePreviewResponse(), AstarJson.Options);

        Assert.Contains("\"summary\"", json);
        Assert.Contains("\"price_per_unit\"", json);
    }

    [Theory]
    [InlineData("""{"inv_no":69122400001}""")]
    [InlineData("""{"inv_no":"69122400001"}""")]
    public void Invoice_number_is_accepted_as_number_or_text(string json)
    {
        var request = JsonSerializer.Deserialize<GenerateInvoicePdfRequest>(json, AstarJson.Options)!;

        Assert.Equal("69122400001", request.InvNo);
    }
}
