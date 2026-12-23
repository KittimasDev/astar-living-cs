using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using AstarLiving.Api.Auth;
using AstarLiving.Api.Common;
using AstarLiving.Api.Configuration;
using AstarLiving.Domain.Billing;
using AstarLiving.Shared.Contracts;
using Microsoft.Extensions.Options;

namespace AstarLiving.Api.Modules.Maintenance;

/// <summary>
/// กู้คืนฐานข้อมูลจากไฟล์สำรอง
///
/// แบ่งเป็นสองขั้นโดยตั้งใจ
///   ตรวจไฟล์  อ่านสารบัญด้วย pg_restore --list ซึ่งไม่แตะฐานข้อมูลเลย
///             แล้วคืนบัตรผ่านกับรายการตารางให้ผู้ใช้ดูก่อนตัดสินใจ
///   สั่งกู้คืน  สำรองของเดิมไว้ก่อน แล้วส่งงานต่อให้โปรเซสแยกทำ
///
/// ที่ต้องเป็นโปรเซสแยกเพราะขั้นตอนกู้คืนต้องหยุดบริการนี้ลง
/// บริการจะสั่งหยุดตัวเองระหว่างกำลังตอบคำขออยู่ไม่ได้
/// </summary>
public sealed class RestoreService(
    IOptions<AstarLivingOptions> options,
    BackupService backups,
    ThaiCalendar calendar,
    ILogger<RestoreService> logger)
{
    private readonly AstarLivingOptions _options = options.Value;

    /// <summary>
    /// ไฟล์ที่ผ่านการตรวจแล้ว เก็บในหน่วยความจำเท่านั้น
    /// บริการรีสตาร์ตเมื่อไหร่บัตรผ่านหมดอายุทันที ซึ่งเป็นผลที่ต้องการ
    /// </summary>
    private static readonly ConcurrentDictionary<Guid, StagedDump> Staged = new();

    public async Task<RestorePreviewResponse> PreviewAsync(
        Stream upload, string fileName, string confirmationPhrase, CancellationToken ct)
    {
        var backup = _options.Backup;

        if (!File.Exists(backup.PgRestorePath))
        {
            throw AppException.ServiceUnavailable(
                "ไม่พบเครื่องมือกู้คืนฐานข้อมูลบนเครื่องแม่ข่าย " +
                $"(คาดว่าอยู่ที่ {backup.PgRestorePath}) " +
                "กรุณาตรวจค่า AstarLiving:Backup:PgRestorePath ในไฟล์ machine.json");
        }

        Directory.CreateDirectory(backup.RestoreStagingDirectory);
        PruneStale();

        var token = Guid.NewGuid();
        var staged = Path.Combine(backup.RestoreStagingDirectory, $"{token:N}.dump");

        await SaveUploadAsync(upload, staged, backup.MaxRestoreFileBytes, ct);

        IReadOnlyList<string> tables;

        try
        {
            tables = await ReadTableOfContentsAsync(staged, ct);
        }
        catch
        {
            TryDelete(staged);
            throw;
        }

        if (!PgRestoreCommand.LooksLikeAstarLivingDump(tables))
        {
            TryDelete(staged);

            throw AppException.BadRequest(
                "ไฟล์นี้ไม่ใช่ไฟล์สำรองของระบบ A star Living " +
                "กรุณาเลือกไฟล์ .dump ที่ได้จากปุ่มสำรองข้อมูลของโปรแกรมนี้");
        }

        var now = new DateTimeOffset(calendar.NowBangkok, TimeSpan.FromHours(7));

        Staged[token] = new StagedDump
        {
            Path = staged,
            FileName = fileName,
            ExpiresAt = now.Add(backup.TokenTtl),
            ConfirmationPhrase = confirmationPhrase,
        };

        logger.LogInformation(
            "ตรวจไฟล์สำรองผ่าน {FileName} พบ {Count} ตาราง", fileName, tables.Count);

        return new RestorePreviewResponse
        {
            Token = token.ToString("N"),
            FileName = fileName,
            SizeBytes = new FileInfo(staged).Length,
            TableCount = tables.Count,
            Tables = tables.Order(StringComparer.Ordinal).ToList(),
            ConfirmationPhrase = confirmationPhrase,
        };
    }

    public async Task<RestoreStartedResponse> StartAsync(
        Guid token, string confirmation, CurrentUser current, CancellationToken ct)
    {
        if (!Staged.TryGetValue(token, out var dump))
        {
            throw AppException.NotFound(
                "ไม่พบไฟล์ที่ตรวจไว้ อาจหมดอายุแล้ว กรุณาเลือกไฟล์ใหม่อีกครั้ง");
        }

        var now = new DateTimeOffset(calendar.NowBangkok, TimeSpan.FromHours(7));

        if (now > dump.ExpiresAt)
        {
            Staged.TryRemove(token, out _);
            TryDelete(dump.Path);

            throw AppException.NotFound("ไฟล์ที่ตรวจไว้หมดอายุแล้ว กรุณาเลือกไฟล์ใหม่อีกครั้ง");
        }

        // เทียบแบบตัดช่องว่างหัวท้าย แต่ตัวพิมพ์และวรรณยุกต์ต้องตรงเป๊ะ
        // นี่คือด่านสุดท้ายก่อนข้อมูลของจริงจะถูกทับ
        if (!string.Equals(confirmation.Trim(), dump.ConfirmationPhrase, StringComparison.Ordinal))
        {
            throw AppException.BadRequest(
                $"ข้อความยืนยันไม่ตรง กรุณาพิมพ์ \"{dump.ConfirmationPhrase}\" ให้ตรงทุกตัวอักษร");
        }

        Staged.TryRemove(token, out _);

        // สำรองของเดิมไว้ก่อนเสมอ ถ้าไฟล์ที่กู้คืนกลายเป็นผิดตัว
        // ยังมีทางย้อนกลับได้ ขั้นนี้ล้มเหลวเมื่อไหร่ก็ไม่ไปต่อ
        var safety = await backups.CreateForRestoreAsync(ct);

        LaunchRestoreTool(dump.Path, current);

        logger.LogWarning(
            "สั่งกู้คืนฐานข้อมูลจากไฟล์ {FileName} โดยผู้ใช้ {UserId} สำรองของเดิมไว้ที่ {Safety}",
            dump.FileName, current.UserId, safety);

        return new RestoreStartedResponse
        {
            SafetyBackupPath = safety,
            EstimatedSeconds = 90,
        };
    }

    /// <summary>
    /// เขียนบันทึกการกู้คืนลงฐานข้อมูลที่กู้คืนมาใหม่ ถ้ายังไม่เคยเขียน
    ///
    /// แถวบันทึกที่เขียนไว้ก่อนกู้คืนหายไปพร้อมข้อมูลเดิมเสมอ เพราะ --clean ลบทุกตารางทิ้ง
    /// รวมถึงตารางบันทึกการทำงานเอง ถ้าไม่เขียนซ้ำตรงนี้ การกู้คืนจะไม่เหลือร่องรอยใน
    /// ฐานข้อมูลเลย ซึ่งรับไม่ได้สำหรับระบบที่เก็บเงินลูกบ้าน
    ///
    /// คืนค่าแถวที่ต้องเขียน หรือ null เมื่อไม่มีอะไรต้องเขียน
    /// </summary>
    public PendingRestoreAudit? TakePendingAudit()
    {
        var path = ResultPath();

        if (!File.Exists(path)) return null;

        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            var root = document.RootElement;

            if (root.TryGetProperty("audited", out var audited) && audited.GetBoolean()) return null;

            var actor = root.TryGetProperty("actor", out var a) ? a.GetInt32() : 0;
            if (actor <= 0) return null;

            var status = root.GetProperty("status").GetString() ?? "unknown";
            var finished = root.TryGetProperty("finished_at", out var f) ? f.GetString() : null;

            // ทำเครื่องหมายก่อนคืนค่า กันเขียนซ้ำเมื่อหน้าจอเรียกเส้นนี้หลายรอบ
            MarkAudited(path, root);

            return new PendingRestoreAudit(actor, status, finished);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "อ่านข้อมูลผู้สั่งกู้คืนไม่สำเร็จ");
            return null;
        }
    }

    private static void MarkAudited(string path, JsonElement root)
    {
        var copy = new Dictionary<string, object?>();

        foreach (var property in root.EnumerateObject())
        {
            copy[property.Name] = property.Name == "audited"
                ? true
                : JsonSerializer.Deserialize<object>(property.Value.GetRawText());
        }

        copy["audited"] = true;

        File.WriteAllText(path, JsonSerializer.Serialize(copy));
    }

    public RestoreResultResponse ReadLastResult()
    {
        var path = ResultPath();

        if (!File.Exists(path)) return new RestoreResultResponse { Status = "none" };

        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            var root = document.RootElement;

            return new RestoreResultResponse
            {
                Status = root.GetProperty("status").GetString() ?? "none",
                Message = root.GetProperty("message").GetString() ?? string.Empty,
                FinishedAt = root.TryGetProperty("finished_at", out var finished)
                    && DateTimeOffset.TryParse(finished.GetString(), out var parsed)
                        ? parsed
                        : null,
            };
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "อ่านผลการกู้คืนล่าสุดไม่สำเร็จ");
            return new RestoreResultResponse { Status = "none" };
        }
    }

    /// <summary>
    /// เริ่มเครื่องมือกู้คืนแบบปล่อยมือ ไม่รอผล
    ///
    /// รอไม่ได้เพราะงานแรกที่เครื่องมือทำคือหยุดบริการนี้ลง
    /// ถ้ารอ คำขอนี้จะถูกตัดกลางคันพร้อมกับบริการที่กำลังจะดับ
    /// </summary>
    private void LaunchRestoreTool(string dumpPath, CurrentUser current)
    {
        var backup = _options.Backup;

        if (!File.Exists(backup.RestoreToolPath))
        {
            TryDelete(dumpPath);

            throw AppException.ServiceUnavailable(
                $"ไม่พบเครื่องมือกู้คืนที่ {backup.RestoreToolPath} " +
                "กรุณาตรวจค่า AstarLiving:Backup:RestoreToolPath ในไฟล์ machine.json");
        }

        var arguments = PgRestoreCommand.BuildArguments(_options.Database, dumpPath);

        var startInfo = new ProcessStartInfo(backup.RestoreToolPath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        startInfo.ArgumentList.Add("restore-database");
        startInfo.ArgumentList.Add("--dump");
        startInfo.ArgumentList.Add(dumpPath);
        startInfo.ArgumentList.Add("--result");
        startInfo.ArgumentList.Add(ResultPath());
        startInfo.ArgumentList.Add("--pg-restore");
        startInfo.ArgumentList.Add(backup.PgRestorePath);
        startInfo.ArgumentList.Add("--service");
        startInfo.ArgumentList.Add(backup.ApiServiceName);
        startInfo.ArgumentList.Add("--actor");
        startInfo.ArgumentList.Add(current.UserId.ToString(System.Globalization.CultureInfo.InvariantCulture));

        // รหัสผ่านกับอาร์กิวเมนต์ที่มีรหัสผ่านไม่ได้ ส่งทางตัวแปรสภาพแวดล้อม
        // ซึ่งโปรเซสลูกรับต่อได้โดยไม่โผล่ในรายการโปรเซสให้ใครเห็น
        startInfo.ArgumentList.Add("--password");
        startInfo.ArgumentList.Add("env:ASTAR_RESTORE_PASSWORD");
        startInfo.ArgumentList.Add("--args");
        startInfo.ArgumentList.Add(string.Join('\u001f', arguments));

        startInfo.Environment["ASTAR_RESTORE_PASSWORD"] =
            SecretResolver.ResolveDatabasePassword(_options.Database);

        var process = Process.Start(startInfo);

        if (process is null)
        {
            TryDelete(dumpPath);
            throw AppException.Internal("เริ่มเครื่องมือกู้คืนไม่สำเร็จ");
        }

        // ไม่ wait และไม่ dispose ทันที ปล่อยให้ทำงานต่อหลังคำขอนี้จบ
        logger.LogWarning(
            "เริ่มเครื่องมือกู้คืน โปรเซส {Pid} ตามคำสั่งของผู้ใช้ {UserId} บริการกำลังจะหยุด",
            process.Id, current.UserId);
    }

    private async Task<IReadOnlyList<string>> ReadTableOfContentsAsync(string path, CancellationToken ct)
    {
        var startInfo = new ProcessStartInfo(_options.Backup.PgRestorePath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };

        foreach (var argument in PgRestoreCommand.BuildListArguments(path))
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromMinutes(2));

        using var process = Process.Start(startInfo)
            ?? throw AppException.Internal("อ่านไฟล์สำรองไม่สำเร็จ");

        var output = await process.StandardOutput.ReadToEndAsync(deadline.Token);
        var error = await process.StandardError.ReadToEndAsync(deadline.Token);
        await process.WaitForExitAsync(deadline.Token);

        if (process.ExitCode != 0)
        {
            logger.LogWarning("pg_restore --list จบด้วยรหัส {Code}: {Error}", process.ExitCode, error);

            throw AppException.BadRequest(
                "เปิดไฟล์นี้ไม่ได้ ไฟล์อาจเสียหายหรือไม่ใช่ไฟล์สำรองของ PostgreSQL " +
                "กรุณาเลือกไฟล์ .dump ที่ได้จากปุ่มสำรองข้อมูล");
        }

        return PgRestoreCommand.ParseDataTables(output);
    }

    private static async Task SaveUploadAsync(Stream upload, string target, long maxBytes, CancellationToken ct)
    {
        await using var file = new FileStream(
            target, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);

        var buffer = new byte[81920];
        long written = 0;
        int read;

        while ((read = await upload.ReadAsync(buffer, ct)) > 0)
        {
            written += read;

            if (written > maxBytes)
            {
                await file.DisposeAsync();
                TryDelete(target);

                throw AppException.BadRequest(
                    $"ไฟล์ใหญ่เกิน {maxBytes / (1024 * 1024 * 1024)} กิกะไบต์");
            }

            await file.WriteAsync(buffer.AsMemory(0, read), ct);
        }

        if (written == 0)
        {
            await file.DisposeAsync();
            TryDelete(target);

            throw AppException.BadRequest("ไฟล์ว่างเปล่า");
        }
    }

    /// <summary>
    /// ไฟล์ที่ตรวจแล้วแต่ผู้ใช้ไม่ได้กดกู้คืนต่อจะค้างอยู่ในโฟลเดอร์
    /// ไฟล์พวกนี้มีข้อมูลส่วนบุคคลทั้งหมู่บ้าน จึงต้องเก็บกวาดทุกครั้งที่มีคนเข้ามาใหม่
    /// </summary>
    private void PruneStale()
    {
        var now = new DateTimeOffset(calendar.NowBangkok, TimeSpan.FromHours(7));

        foreach (var (token, dump) in Staged)
        {
            if (now <= dump.ExpiresAt) continue;

            Staged.TryRemove(token, out _);
            TryDelete(dump.Path);
        }

        try
        {
            var cutoff = DateTime.Now - TimeSpan.FromHours(6);

            foreach (var file in Directory.EnumerateFiles(_options.Backup.RestoreStagingDirectory, "*.dump"))
            {
                if (File.GetLastWriteTime(file) < cutoff) TryDelete(file);
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private string ResultPath() =>
        Path.Combine(_options.Backup.RestoreStagingDirectory, "last-restore.json");

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private sealed class StagedDump
    {
        public required string Path { get; init; }
        public required string FileName { get; init; }
        public required DateTimeOffset ExpiresAt { get; init; }
        public required string ConfirmationPhrase { get; init; }
    }
}

/// <summary>บันทึกการกู้คืนที่รอเขียนลงฐานข้อมูลใหม่</summary>
public sealed record PendingRestoreAudit(int UserId, string Status, string? FinishedAt);
