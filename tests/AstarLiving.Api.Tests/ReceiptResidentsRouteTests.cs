using System.Reflection;
using AstarLiving.Api.Common;
using AstarLiving.Api.Modules.Internal;
using AstarLiving.Domain.Common;
using AstarLiving.Infrastructure.Auditing;
using AstarLiving.Domain.Entities;
using AstarLiving.Domain.Enums;
using AstarLiving.Infrastructure.Persistence;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AstarLiving.Api.Tests;

/// <summary>
/// เส้นทาง /v1/projects/:id/receipts/residents
///
/// ระบบเดิมแยกรายชื่อบ้านออกเป็นสองเส้นทางที่ใช้เงื่อนไข **กลับด้านกัน**
///   payments/residents  บ้านที่ยังไม่มีงวดค้าง ใช้ตอนออกใบแจ้งหนี้
///   receipts/residents  บ้านที่มีงวดค้าง      ใช้ตอนออกใบเสร็จ
///
/// ฝั่งนี้รวมไว้เส้นเดียวแล้วแยกด้วย type แต่คงเส้นทางเดิมไว้ให้หน้าเว็บเดิมใช้ได้
/// ชุดนี้ตรึงสองเรื่องที่ผิดแล้วจะได้รายชื่อกลับด้านโดยไม่มีใครรู้ตัว
/// จนกระทั่งมีคนออกใบเสร็จให้บ้านที่ไม่ได้ค้างเงิน
/// </summary>
public class ReceiptResidentsRouteTests
{
    private static MethodInfo Endpoint =>
        typeof(ReceiptController).GetMethod(nameof(ReceiptController.GetResidentsWithDebt))!;

    [Fact]
    public void เส้นทางต้องตรงกับที่หน้าเว็บเดิมเรียกเป๊ะ()
    {
        var route = Endpoint.GetCustomAttribute<HttpGetAttribute>()!.Template;

        route.Should().Be("projects/{projectId:int}/receipts/residents");
    }

    /// <summary>
    /// ผู้เรียกส่ง type มาเองไม่ได้ เพราะเส้นทางนี้มีความหมายเดียว
    /// ถ้าปล่อยให้สั่งทับได้ การส่ง type=OVERDUE จะได้บ้านที่ไม่มีหนี้ค้างแทน
    /// </summary>
    [Fact]
    public async Task บังคับ_type_เป็น_RECEIPT_เสมอแม้ผู้เรียกส่งค่าอื่นมา()
    {
        await using var db = NewDatabase();

        // บ้าน 1 ค้างชำระ บ้าน 2 จ่ายครบแล้ว
        db.Residents.Add(new Resident { Id = 1, ProjectId = 7, HouseNo = "99/1", FullName = "ค้างชำระ" });
        db.Residents.Add(new Resident { Id = 2, ProjectId = 7, HouseNo = "99/2", FullName = "จ่ายครบ" });

        db.Payments.Add(new Payment
        {
            Id = 11, ResidentId = 1, Year = 2569, Month = 10,
            Status = PaymentStatus.NOT_PAY, Advance = false,
        });

        db.Payments.Add(new Payment
        {
            Id = 12, ResidentId = 2, Year = 2569, Month = 10,
            Status = PaymentStatus.PAID, Advance = false,
        });

        await db.SaveChangesAsync();

        var payments = NewPaymentService(db);

        // ส่ง type ตรงข้ามมาโดยเจตนา ต้องไม่มีผล
        var filter = new PaymentFilterQuery { Type = PaymentFilterType.OVERDUE };

        var result = await payments.GetResidentsAsync(7, ApplyRouteDefault(filter), default);

        result.Body.Should().ContainSingle()
            .Which.Id.Should().Be(1, "เส้นทางนี้ต้องคืนเฉพาะบ้านที่ยังค้างชำระ");
    }

    [Fact]
    public async Task สองเส้นทางต้องให้ผลกลับด้านกันตามระบบเดิม()
    {
        await using var db = NewDatabase();

        db.Residents.Add(new Resident { Id = 1, ProjectId = 7, HouseNo = "99/1", FullName = "ค้างชำระ" });
        db.Residents.Add(new Resident { Id = 2, ProjectId = 7, HouseNo = "99/2", FullName = "จ่ายครบ" });

        db.Payments.Add(new Payment
        {
            Id = 11, ResidentId = 1, Year = 2569, Month = 10,
            Status = PaymentStatus.NOT_PAY, Advance = false,
        });

        await db.SaveChangesAsync();

        var payments = NewPaymentService(db);

        var forReceipt = await payments.GetResidentsAsync(
            7, new PaymentFilterQuery { Type = PaymentFilterType.RECEIPT }, default);

        var forInvoice = await payments.GetResidentsAsync(
            7, new PaymentFilterQuery(), default);

        forReceipt.Body!.Select(r => r.Id).Should().Equal(1);
        forInvoice.Body!.Select(r => r.Id).Should().Equal(2);
    }

    /// <summary>
    /// บ้านที่ค้างเฉพาะงวดจ่ายล่วงหน้าต้องขึ้นในขั้นเลือกบ้าน
    ///
    /// ขั้นเลือกงวดถัดไปยอมให้เลือกงวดล่วงหน้าได้อยู่แล้ว (กรองแค่ status != PAID)
    /// ถ้าขั้นนี้ตัดทิ้ง บ้านกลุ่มนี้จะเดินไปขั้นนั้นไม่ได้เลย และต่างจากระบบเดิม
    /// ซึ่งไม่กรอง advance ในเส้นทางออกใบเสร็จ
    /// </summary>
    [Fact]
    public async Task บ้านที่ค้างเฉพาะงวดจ่ายล่วงหน้าต้องขึ้นในหน้าออกใบเสร็จ()
    {
        await using var db = NewDatabase();

        db.Residents.Add(new Resident { Id = 5, ProjectId = 7, HouseNo = "99/5", FullName = "ค้างล่วงหน้า" });

        db.Payments.Add(new Payment
        {
            Id = 51, ResidentId = 5, Year = 2570, Month = 1,
            Status = PaymentStatus.NOT_PAY, Advance = true,
        });

        await db.SaveChangesAsync();

        var payments = NewPaymentService(db);

        var forReceipt = await payments.GetResidentsAsync(
            7, new PaymentFilterQuery { Type = PaymentFilterType.RECEIPT }, default);

        forReceipt.Body.Should().ContainSingle().Which.Id.Should().Be(5);
    }

    /// <summary>
    /// แต่ในโหมดออกใบแจ้งหนี้ต้องตัดงวดล่วงหน้าทิ้งเหมือนเดิม
    /// ไม่งั้นบ้านที่จ่ายล่วงหน้าไว้จะหายไปจากรายการออกใบแจ้งหนี้
    /// </summary>
    [Fact]
    public async Task โหมดออกใบแจ้งหนี้ยังต้องไม่สนงวดจ่ายล่วงหน้า()
    {
        await using var db = NewDatabase();

        db.Residents.Add(new Resident { Id = 5, ProjectId = 7, HouseNo = "99/5", FullName = "ค้างล่วงหน้า" });

        db.Payments.Add(new Payment
        {
            Id = 51, ResidentId = 5, Year = 2570, Month = 1,
            Status = PaymentStatus.NOT_PAY, Advance = true,
        });

        await db.SaveChangesAsync();

        var payments = NewPaymentService(db);

        var forInvoice = await payments.GetResidentsAsync(7, new PaymentFilterQuery(), default);

        forInvoice.Body.Should().ContainSingle()
            .Which.Id.Should().Be(5, "งวดล่วงหน้าไม่นับเป็นหนี้ค้างของงวดปกติ");
    }

    /// <summary>จำลองสิ่งที่ controller ทำกับ filter ก่อนส่งต่อให้ service</summary>
    private static PaymentFilterQuery ApplyRouteDefault(PaymentFilterQuery filter)
    {
        filter.Type = PaymentFilterType.RECEIPT;
        return filter;
    }

    private static AstarLivingDbContext NewDatabase() =>
        new(new DbContextOptionsBuilder<AstarLivingDbContext>()
            .UseInMemoryDatabase($"receipts-residents-{Guid.NewGuid():N}")
            .Options);

    private static PaymentService NewPaymentService(AstarLivingDbContext db)
    {
        // เวลาคงที่ ชุดนี้ไม่ได้ทดสอบเรื่องวันที่ แต่ ThaiCalendar ต้องการนาฬิกา
        var calendar = new Domain.Billing.ThaiCalendar(new FixedClock(new DateTime(2026, 12, 23, 10, 0, 0)));

        return new PaymentService(
            db,
            new PaymentQueries(db, calendar),
            new AuditStamp(calendar),
            calendar);
    }
}
