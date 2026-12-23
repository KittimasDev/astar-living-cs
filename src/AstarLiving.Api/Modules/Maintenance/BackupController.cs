using AstarLiving.Api.Auth;
using AstarLiving.Api.Common;
using AstarLiving.Domain.Billing;
using AstarLiving.Domain.Entities;
using AstarLiving.Infrastructure.Persistence;
using AstarLiving.Shared.Contracts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Server.Kestrel.Core.Features;

namespace AstarLiving.Api.Modules.Maintenance;

/// <summary>
/// สำรองฐานข้อมูลและดาวน์โหลด — เฉพาะผู้ดูแลระบบสูงสุด
///
/// ไฟล์ที่ได้มีข้อมูลส่วนบุคคลของลูกบ้านทั้งโครงการ รวมถึงรหัสผ่านที่เข้ารหัสไว้ของผู้ใช้ทุกคน
/// จึงติดการคุมสิทธิ์ไว้ที่ระดับคลาส เมธอดที่เพิ่มทีหลังจะได้ถูกกั้นไปด้วยโดยอัตโนมัติ
/// </summary>
[ApiController]
[Route("v1/system/backup")]
[Authorize(Policy = AuthorizationPolicies.DatabaseBackup)]
[Tags("System")]
public class BackupController(
    BackupService backups,
    RestoreService restores,
    SystemStatusService status,
    BackupArtifactStore store,
    AstarLivingDbContext db,
    ThaiCalendar calendar,
    ICurrentUserAccessor currentUser) : ControllerBase
{
    /// <summary>สถานะระบบสำหรับแสดงบนหน้าจอ อ่านอย่างเดียว เรียกซ้ำได้</summary>
    [HttpGet("status")]
    public Task<SystemStatusResponse> Status(CancellationToken ct) =>
        status.GetAsync(currentUser.Require().ProjectId, ct);

    /// <summary>
    /// สั่งสำรองฐานข้อมูล ณ ขณะนั้น คืนบัตรผ่านสำหรับดาวน์โหลด ไม่ใช่ตัวไฟล์
    /// เป็น POST เพราะสร้างของใหม่จริง และทำให้ได้บันทึกการทำงานอัตโนมัติ
    /// </summary>
    [HttpPost]
    public Task<BackupCreatedResponse> Create(CancellationToken ct) =>
        backups.CreateAsync(currentUser.Require(), ct);

    /// <summary>
    /// ดาวน์โหลดไฟล์ที่สำรองไว้ แล้วลบทิ้งจากเครื่องแม่
    ///
    /// รับเฉพาะบัตรผ่าน ไม่รับชื่อไฟล์หรือที่อยู่ใด ๆ การเดินข้ามโฟลเดอร์จึงเป็นไปไม่ได้
    /// </summary>
    [HttpGet("{token:length(32)}/download")]
    public async Task<IActionResult> Download(string token, CancellationToken ct)
    {
        if (!Guid.TryParseExact(token, "N", out var parsed))
        {
            throw AppException.NotFound("ลิงก์ดาวน์โหลดไม่ถูกต้อง");
        }

        var user = currentUser.Require();
        var now = new DateTimeOffset(calendar.NowBangkok, TimeSpan.FromHours(7));
        var artifact = store.Take(parsed, user.UserId, now);

        // จังหวะที่ข้อมูลออกจากเครื่องแม่จริง ๆ คือตรงนี้ ไม่ใช่ตอนสร้างไฟล์
        // ตัวบันทึกอัตโนมัติดักเฉพาะคำสั่งที่เปลี่ยนข้อมูล จึงต้องเขียนเองตรงนี้
        await WriteDownloadLogAsync(artifact, user, ct);

        // ไฟล์อาจใหญ่หลายร้อยเมกะไบต์และปลายทางอาจเป็นแฟลชไดรฟ์ที่เขียนช้า
        // ถ้าไม่ปลดเพดานอัตราการส่ง Kestrel จะตัดการเชื่อมต่อทิ้งกลางคัน
        var rate = HttpContext.Features.Get<IHttpMinResponseDataRateFeature>();
        if (rate is not null) rate.MinDataRate = null;

        // DeleteOnClose ทำให้ไฟล์หายแน่นอนแม้ผู้ใช้ปิดโปรแกรมกลางคันหรือคำขอถูกตัด
        // ซึ่งเชื่อถือได้กว่าการสั่งลบทีหลังที่พลาดได้ถ้าโปรเซสถูกฆ่า
        var stream = new FileStream(
            artifact.Path, FileMode.Open, FileAccess.Read, FileShare.None, 81920,
            FileOptions.Asynchronous | FileOptions.DeleteOnClose);

        return File(stream, "application/octet-stream", artifact.FileName, enableRangeProcessing: false);
    }

    /// <summary>
    /// ตรวจไฟล์สำรองที่อัปโหลดมา โดยยังไม่แตะฐานข้อมูลเลย
    ///
    /// คืนรายการตารางที่พบให้ผู้ใช้ดูก่อนว่าหยิบไฟล์ถูกตัวไหม
    /// พร้อมข้อความยืนยันที่ต้องพิมพ์ในขั้นต่อไป
    /// </summary>
    [HttpPost("restore/preview")]
    [RequestSizeLimit(4L * 1024 * 1024 * 1024)]
    public async Task<RestorePreviewResponse> PreviewRestore(IFormFile file, CancellationToken ct)
    {
        if (file is null || file.Length == 0)
        {
            throw AppException.BadRequest("กรุณาเลือกไฟล์สำรอง");
        }

        var user = currentUser.Require();
        var project = await db.Projects
            .Where(p => p.Id == user.ProjectId)
            .Select(p => p.Name)
            .FirstOrDefaultAsync(ct);

        // ใช้ชื่อโครงการเป็นข้อความยืนยัน เพราะเป็นข้อความที่ผู้ใช้ต้องอ่านจากหน้าจอ
        // แล้วพิมพ์เอง จะกดผ่านรัว ๆ โดยไม่ได้อ่านไม่ได้
        var phrase = string.IsNullOrWhiteSpace(project) ? "ยืนยันการกู้คืน" : project;

        await using var stream = file.OpenReadStream();

        return await restores.PreviewAsync(stream, file.FileName, phrase, ct);
    }

    /// <summary>
    /// สั่งกู้คืนจริง
    ///
    /// คำขอนี้จะคืนค่าก่อนที่การกู้คืนจะเสร็จ เพราะขั้นตอนถัดไปคือหยุดบริการนี้ลง
    /// หน้าจอต้องรอจนบริการกลับมาแล้วไปอ่านผลที่ restore/result
    /// </summary>
    [HttpPost("restore/{token:length(32)}")]
    public async Task<RestoreStartedResponse> StartRestore(
        string token, [FromBody] RestoreStartRequest request, CancellationToken ct)
    {
        if (!Guid.TryParseExact(token, "N", out var parsed))
        {
            throw AppException.NotFound("ไม่พบไฟล์ที่ตรวจไว้ กรุณาเลือกไฟล์ใหม่อีกครั้ง");
        }

        var user = currentUser.Require();

        // เขียนบันทึกก่อนเริ่ม เพราะหลังจากนี้บริการจะหยุด
        // ถ้าเขียนทีหลังจะไม่มีโอกาสได้เขียนเลย
        await WriteRestoreLogAsync(user, ct);

        return await restores.StartAsync(parsed, request.Confirmation, user, ct);
    }

    /// <summary>
    /// ผลการกู้คืนครั้งล่าสุด หน้าจอเรียกหลังบริการกลับมาทำงาน
    ///
    /// เส้นนี้ทำสองอย่าง นอกจากคืนผลแล้วยังเขียนบันทึกการกู้คืนลงฐานข้อมูลที่กู้คืนมาใหม่
    /// เพราะแถวบันทึกที่เขียนไว้ก่อนกู้คืนหายไปพร้อมข้อมูลเดิมเสมอ
    /// </summary>
    [HttpGet("restore/result")]
    public async Task<RestoreResultResponse> RestoreResult(CancellationToken ct)
    {
        var pending = restores.TakePendingAudit();

        if (pending is not null)
        {
            db.ActivityLogs.Add(new ActivityLog
            {
                UserId = pending.UserId,
                ProjectId = currentUser.Require().ProjectId,
                Action = $"RESTORE COMPLETED ({pending.Status}) {pending.FinishedAt}",
                TargetTable = "backup",
                Timestamp = calendar.NowBangkok,
            });

            await db.SaveChangesAsync(ct);
        }

        return restores.ReadLastResult();
    }

    private async Task WriteRestoreLogAsync(CurrentUser user, CancellationToken ct)
    {
        db.ActivityLogs.Add(new ActivityLog
        {
            UserId = user.UserId,
            ProjectId = user.ProjectId,
            Action = "RESTORE v1/system/backup/restore",
            TargetTable = "backup",
            Timestamp = calendar.NowBangkok,
        });

        await db.SaveChangesAsync(ct);
    }

    private async Task WriteDownloadLogAsync(BackupArtifact artifact, CurrentUser user, CancellationToken ct)
    {
        db.ActivityLogs.Add(new ActivityLog
        {
            UserId = user.UserId,
            ProjectId = user.ProjectId,
            Action = $"DOWNLOAD v1/system/backup ({artifact.SizeBytes} bytes)",
            TargetTable = "backup",
            Timestamp = calendar.NowBangkok,
        });

        await db.SaveChangesAsync(ct);
    }
}
