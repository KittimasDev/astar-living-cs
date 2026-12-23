namespace AstarLiving.Domain.Billing;

/// <summary>แถวต้นทางสำหรับสร้างรายการทวงถาม (พอร์ตจาก reminder-list.util.ts)</summary>
public readonly record struct ReminderPaymentInput(
    int Id,
    int ResidentId,
    string? InvNo,
    int Year,
    short Month,
    decimal AmountDue,
    decimal? Fine,
    decimal? CollectionFee,
    string? FullName,
    string? HouseNo,
    string? Address);

/// <summary>หนึ่งแถวต่อหนึ่งบ้านใน Pop-Up รายการทวงถาม</summary>
public sealed record ReminderListRow(
    int Id,
    int ResidentId,
    string? InvNo,
    int Year,
    short Month,
    decimal AmountDue,
    string FullName,
    string HouseNo,
    string? Address,
    decimal DebtTotal);

/// <summary>
/// รวมใบ NOT_PAY ก่อนงวดเป็นหนึ่งแถวต่อบ้าน — ให้ตรงรายงานค้างชำระเฉพาะปีงวด
/// ไม่นับใบยอด 0 และไม่นับหนี้ปีเก่าในยอด
/// แถวตัวแทนคือใบล่าสุดในปีงวด (ต้องเรียง year/month/id DESC มาก่อน)
/// </summary>
public static class ReminderList
{
    public static IReadOnlyList<ReminderListRow> Build(
        IEnumerable<ReminderPaymentInput> payments,
        int invoiceYear)
    {
        var byResident = new Dictionary<int, ReminderListRow>();

        foreach (var p in payments)
        {
            if (InvoiceInclusion.IsZeroCharge(p.AmountDue, p.Fine, p.CollectionFee)) continue;
            if (p.Year < invoiceYear) continue;

            if (!byResident.TryGetValue(p.ResidentId, out var existing))
            {
                byResident[p.ResidentId] = new ReminderListRow(
                    p.Id,
                    p.ResidentId,
                    p.InvNo,
                    p.Year,
                    p.Month,
                    p.AmountDue,
                    p.FullName ?? string.Empty,
                    p.HouseNo ?? string.Empty,
                    p.Address,
                    p.AmountDue);
                continue;
            }

            byResident[p.ResidentId] = existing with { DebtTotal = existing.DebtTotal + p.AmountDue };
        }

        return byResident.Values.OrderBy(r => r.ResidentId).ToList();
    }
}
