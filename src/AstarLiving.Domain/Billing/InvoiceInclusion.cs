namespace AstarLiving.Domain.Billing;

/// <summary>แถว gv_payments ของงวดที่กำลังพิจารณา — ใช้เฉพาะ 2 ฟิลด์นี้ในการคัดบ้าน</summary>
public readonly record struct PeriodPaymentRow(int ResidentId, bool Advance);

/// <summary>
/// กฎการคัดบ้านเข้ารอบออกใบแจ้งหนี้ — พอร์ตจาก
/// src/modules/internal/payment/util/invoice-inclusion.util.ts
/// </summary>
public static class InvoiceInclusion
{
    /// <summary>
    /// isZeroChargePayment() — ใบแจ้งเพื่อทราบที่ไม่มียอดคิดใหม่
    /// ใช้ตัดออกจากการนับ "หนี้ค้างงวดก่อน"
    /// </summary>
    public static bool IsZeroCharge(decimal? amountDue, decimal? fine, decimal? collectionFee) =>
        (amountDue ?? 0m) + (fine ?? 0m) + (collectionFee ?? 0m) <= 0m;

    /// <summary>getPrepaidResidentIds() — บ้านที่มีแถวชำระล่วงหน้าในงวดนี้</summary>
    public static HashSet<int> GetPrepaidResidentIds(IEnumerable<PeriodPaymentRow> periodPayments) =>
        periodPayments.Where(p => p.Advance).Select(p => p.ResidentId).ToHashSet();

    /// <summary>
    /// getExcludedResidentIdsForInvoice() — บ้านที่ต้องตัดออก
    /// 1) มีใบปกติ (advance = false) ของงวดนี้แล้ว
    /// 2) มีแถวชำระล่วงหน้า (advance) ของงวดนี้ — ไม่สนหนี้ค้าง
    /// </summary>
    public static IReadOnlyList<int> GetExcludedResidentIds(
        IEnumerable<PeriodPaymentRow> periodPayments,
        IReadOnlySet<int>? residentIdsWithPriorDebt = null)
    {
        _ = residentIdsWithPriorDebt;
        return periodPayments.Select(p => p.ResidentId).Distinct().ToList();
    }

    /// <summary>
    /// getMissingPrepaidDebtResidentIds() — เลิกจุดชนวนโหมด supplement
    /// คง signature ไว้เพื่อไม่พัง caller
    /// </summary>
    public static IReadOnlyList<int> GetMissingPrepaidDebtResidentIds(
        IEnumerable<PeriodPaymentRow> periodPayments,
        IReadOnlySet<int> residentIdsWithPriorDebt)
    {
        _ = periodPayments;
        _ = residentIdsWithPriorDebt;
        return [];
    }
}
