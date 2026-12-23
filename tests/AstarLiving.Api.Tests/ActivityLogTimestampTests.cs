using AstarLiving.Api.Auth;
using AstarLiving.Api.Common;
using AstarLiving.Api.Modules.Master;
using AstarLiving.Domain.Entities;
using AstarLiving.Domain.Enums;
using AstarLiving.Infrastructure.Persistence;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AstarLiving.Api.Tests;

/// <summary>
/// เวลาที่ส่งออกจากบันทึกการทำงานต้องมีโซนเวลากำกับเสมอ
///
/// ค่าที่เก็บในฐานเป็นเวลาไทยแบบไม่ระบุโซนเวลา เคยส่งออกดิบ ๆ เป็น
/// "2026-10-04T22:44:47.789" ซึ่งใครอ่านแล้วเข้าใจว่าเป็น UTC จะเพี้ยนไป 7 ชั่วโมง
/// ระบบเดิมส่งเป็น UTC ที่มีโซนเวลากำกับ ทั้งสองระบบจึงเคยไม่ตรงกัน
/// </summary>
public class ActivityLogTimestampTests
{
    /// <summary>เวลาไทย 22:44 ต้องออกไปพร้อมค่าชดเชย +7 ไม่ใช่เวลาเปล่า</summary>
    [Fact]
    public async Task เวลาที่ส่งออกต้องติดโซนเวลาไทยมาด้วย()
    {
        await using var db = NewDatabase();

        db.ActivityLogs.Add(new ActivityLog
        {
            Id = 1,
            UserId = 1,
            ProjectId = 7,
            Action = "LOGIN",
            Timestamp = new DateTime(2026, 10, 4, 22, 44, 47, 789),
        });
        await db.SaveChangesAsync();

        var result = await new ActivityLogService(db).FindAllAsync(
            new ActivityLogFilterQuery(),
            new CurrentUser(1, "manager", UserRole.ADMIN, 7),
            default);

        var row = result.Body.Should().ContainSingle().Subject;

        row.Timestamp.Offset.Should().Be(TimeSpan.FromHours(7),
            "ประเทศไทยไม่มีเวลาออมแสง ค่าชดเชยจึงเป็น +7 ตลอด");

        row.Timestamp.ToString("yyyy-MM-ddTHH:mm:ss").Should().Be("2026-10-04T22:44:47",
            "หน้าปัดที่ผู้ใช้เห็นต้องไม่เปลี่ยน");
    }

    /// <summary>
    /// จุดสำคัญที่สุด: ช่วงเวลาที่หมายถึงต้องตรงกับที่ระบบเดิมส่งออก
    /// ระบบเดิมส่ง 15:44:47.789+00:00 สำหรับรายการเดียวกันนี้
    /// </summary>
    [Fact]
    public async Task ช่วงเวลาที่หมายถึงต้องตรงกับระบบเดิม()
    {
        await using var db = NewDatabase();

        db.ActivityLogs.Add(new ActivityLog
        {
            Id = 1, UserId = 1, ProjectId = 7, Action = "LOGIN",
            Timestamp = new DateTime(2026, 10, 4, 22, 44, 47, 789),
        });
        await db.SaveChangesAsync();

        var result = await new ActivityLogService(db).FindAllAsync(
            new ActivityLogFilterQuery(),
            new CurrentUser(1, "manager", UserRole.ADMIN, 7),
            default);

        result.Body.Should().ContainSingle()
            .Which.Timestamp.UtcDateTime.Should()
            .Be(new DateTime(2026, 10, 4, 15, 44, 47, 789));
    }

    private static AstarLivingDbContext NewDatabase() =>
        new(new DbContextOptionsBuilder<AstarLivingDbContext>()
            .UseInMemoryDatabase($"activity-log-{Guid.NewGuid():N}")
            .Options);
}
