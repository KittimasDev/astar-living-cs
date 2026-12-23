using AstarLiving.Domain.Billing;
using FluentAssertions;
using Xunit;

namespace AstarLiving.Domain.Tests;

public class ReminderListTests
{
    private const int InvoiceYear = 2569;

    [Fact]
    public void Build_returns_one_row_per_resident_with_chargeable_debt_in_invoice_year()
    {
        var rows = ReminderList.Build(
        [
            new ReminderPaymentInput(3, 55, "A", 2569, 9, 2515m, 0m, 0m, "A", "556/8", null),
            new ReminderPaymentInput(2, 55, "B", 2569, 8, 2515m, 0m, 0m, "A", "556/8", null),
            new ReminderPaymentInput(1, 73, "C", 2567, 12, 1995m, 0m, 0m, "B", "556/26", null),
        ], InvoiceYear);

        rows.Should().ContainSingle();
        rows[0].HouseNo.Should().Be("556/8");
        rows[0].DebtTotal.Should().Be(5030m);
        rows[0].Id.Should().Be(3);
    }

    [Fact]
    public void Build_shows_residents_with_both_prior_and_invoice_year_debt()
    {
        var rows = ReminderList.Build(
        [
            new ReminderPaymentInput(10, 75, null, 2569, 9, 2515m, 0m, 0m, null, "556/28", null),
            new ReminderPaymentInput(9, 75, null, 2566, 12, 2515m, 0m, 0m, "C", "556/28", null),
        ], InvoiceYear);

        rows.Should().ContainSingle();
        rows[0].HouseNo.Should().Be("556/28");
        // ตรงรายงานปีปัจจุบัน — รวมเฉพาะยอดปีงวด
        rows[0].DebtTotal.Should().Be(2515m);
        rows[0].Id.Should().Be(10);
    }

    [Fact]
    public void Build_hides_residents_who_only_have_prior_year_debt()
    {
        var rows = ReminderList.Build(
        [
            new ReminderPaymentInput(9, 75, null, 2566, 12, 2515m, 0m, 0m, "C", "556/28", null),
        ], InvoiceYear);

        rows.Should().BeEmpty();
    }

    [Fact]
    public void Build_returns_empty_when_only_zero_charge_rows_exist()
    {
        ReminderList.Build(
        [
            new ReminderPaymentInput(1, 73, null, 2569, 9, 0m, 0m, 0m, null, "556/26", null),
        ], InvoiceYear).Should().BeEmpty();
    }
}
