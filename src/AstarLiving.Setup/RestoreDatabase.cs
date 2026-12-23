using System.Diagnostics;
using System.Globalization;
using System.Text.Json;

namespace AstarLiving.Setup;

/// <summary>
/// กู้คืนฐานข้อมูลจากไฟล์สำรอง
///
/// อยู่ในเครื่องมือตัวนี้แทนที่จะอยู่ในบริการ API เพราะขั้นตอนกู้คืนต้องหยุดบริการ
/// ลงก่อน ซึ่งบริการจะสั่งหยุดตัวเองระหว่างกำลังตอบคำขออยู่ไม่ได้
/// บริการจึงเรียกเครื่องมือนี้แบบแยกโปรเซสแล้วปล่อยมือ
///
/// ลำดับที่ห้ามสลับ
///   1. หยุดบริการ API      ถ้าไม่หยุด บริการจะจำชนิดข้อมูล enum เดิมไว้
///                          พอ --clean สร้างใหม่ รหัสภายในเปลี่ยน ทุกหน้าจอจะขึ้น 500
///   2. กู้คืนด้วย pg_restore
///   3. เริ่มบริการใหม่      ต้องเริ่มเสมอแม้กู้คืนล้มเหลว ไม่งั้นระบบจะดับค้างไว้
///   4. เขียนผลลัพธ์ลงไฟล์   ให้หน้าจออ่านได้หลังบริการกลับมา
/// </summary>
public static class RestoreDatabase
{
    public static int Run(string[] args)
    {
        var options = ParseArguments(args);
        var started = DateTimeOffset.Now;
        var log = new List<string>();

        string status;
        string message;

        try
        {
            if (!File.Exists(options.DumpPath))
                throw new FileNotFoundException($"ไม่พบไฟล์สำรองที่ {options.DumpPath}");

            if (!File.Exists(options.PgRestorePath))
                throw new FileNotFoundException($"ไม่พบเครื่องมือกู้คืนที่ {options.PgRestorePath}");

            StopService(options.ServiceName, log);

            var exitCode = RunPgRestore(options, log);

            // pg_restore คืนค่า 1 เมื่อมีคำเตือนแต่กู้คืนสำเร็จ เช่นสั่งลบของที่ยังไม่มี
            // จึงถือว่าล้มเหลวเฉพาะเมื่อมากกว่า 1 เท่านั้น
            if (exitCode > 1)
                throw new InvalidOperationException($"pg_restore จบด้วยรหัส {exitCode}");

            status = "success";
            message = exitCode == 0
                ? "กู้คืนฐานข้อมูลสำเร็จ"
                : "กู้คืนฐานข้อมูลสำเร็จ โดยมีคำเตือนบางรายการที่ข้ามไปได้";
        }
        catch (Exception ex)
        {
            status = "failed";
            message = ex.Message;
            log.Add($"ผิดพลาด: {ex.Message}");
        }
        finally
        {
            // ต้องเริ่มบริการคืนเสมอ แม้กู้คืนล้มเหลว
            // ไม่งั้นลูกค้าจะเหลือระบบที่ดับสนิทโดยไม่มีทางกดอะไรได้อีก
            StartService(options.ServiceName, log);
            TryDelete(options.DumpPath);
        }

        // จดผู้สั่งไว้ในไฟล์ ไม่ใช่ในฐานข้อมูล เพราะฐานข้อมูลเพิ่งถูกทับไปทั้งก้อน
        // แถวบันทึกที่เขียนไว้ก่อนกู้คืนหายไปพร้อมกับข้อมูลเดิมเสมอ
        WriteResult(options.ResultPath, status, message, started, log, options.Actor);

        return status == "success" ? 0 : 1;
    }

    private static int RunPgRestore(RestoreOptions options, List<string> log)
    {
        var startInfo = new ProcessStartInfo(options.PgRestorePath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
        };

        foreach (var argument in options.RestoreArguments) startInfo.ArgumentList.Add(argument);

        // รหัสผ่านส่งทางตัวแปรสภาพแวดล้อมเท่านั้น ไม่ให้ไปโผล่ในรายการโปรเซส
        startInfo.Environment["PGPASSWORD"] = options.Password;

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("เริ่มเครื่องมือกู้คืนไม่สำเร็จ");

        var error = process.StandardError.ReadToEnd();
        process.WaitForExit();

        if (!string.IsNullOrWhiteSpace(error))
        {
            foreach (var line in error.Split('\n').Where(l => !string.IsNullOrWhiteSpace(l)).Take(20))
            {
                log.Add(line.Trim());
            }
        }

        log.Add($"pg_restore จบด้วยรหัส {process.ExitCode}");

        return process.ExitCode;
    }

    /// <summary>
    /// หยุดและเริ่มบริการด้วย net.exe ไม่ใช่ sc.exe
    ///
    /// sc stop สั่งแล้วคืนค่าทันทีโดยไม่รอให้บริการหยุดจริง ทำให้ขั้นต่อไป
    /// เริ่มทำงานตอนที่บริการยังถือการเชื่อมต่อฐานข้อมูลอยู่ ส่วน net stop รอจนเสร็จ
    /// (บทเรียนเดียวกับที่ตัวติดตั้งเคยล้มด้วย DeleteFile failed; code 5)
    /// </summary>
    private static void StopService(string name, List<string> log)
    {
        var (code, output) = RunNetCommand(["stop", name, "/y"]);

        // รหัส 2 คือบริการหยุดอยู่แล้ว ซึ่งเป็นผลลัพธ์ที่เราต้องการอยู่แล้ว
        if (code is 0 or 2)
        {
            log.Add(code == 0 ? $"หยุดบริการ {name} แล้ว" : $"บริการ {name} หยุดอยู่แล้ว");
            return;
        }

        throw new InvalidOperationException(
            $"หยุดบริการ {name} ไม่สำเร็จ (รหัส {code}) {output}".Trim());
    }

    private static void StartService(string name, List<string> log)
    {
        var (code, output) = RunNetCommand(["start", name]);

        if (code is 0 or 2)
        {
            log.Add(code == 0 ? $"เริ่มบริการ {name} แล้ว" : $"บริการ {name} ทำงานอยู่แล้ว");
            return;
        }

        log.Add($"เริ่มบริการ {name} ไม่สำเร็จ (รหัส {code}) {output}".Trim());
    }

    private static (int Code, string Output) RunNetCommand(IReadOnlyList<string> arguments)
    {
        var netExe = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.System), "net.exe");

        var startInfo = new ProcessStartInfo(netExe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
        };

        foreach (var argument in arguments) startInfo.ArgumentList.Add(argument);

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("เรียก net.exe ไม่สำเร็จ");

        var output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
        process.WaitForExit((int)TimeSpan.FromMinutes(3).TotalMilliseconds);

        return (process.ExitCode, output.Replace('\r', ' ').Replace('\n', ' ').Trim());
    }

    /// <summary>
    /// ไฟล์ที่อัปโหลดเข้ามามีข้อมูลส่วนบุคคลทั้งหมู่บ้าน ลบทิ้งทันทีที่ใช้เสร็จ
    /// ไม่ปล่อยค้างไว้ในโฟลเดอร์ที่คนอื่นบนเครื่องอาจอ่านได้
    /// </summary>
    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static void WriteResult(
        string path, string status, string message, DateTimeOffset started, List<string> log,
        int actor = 0)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);

            var payload = JsonSerializer.Serialize(new
            {
                status,
                message,
                actor = actor,
                audited = false,
                started_at = started.ToString("o", CultureInfo.InvariantCulture),
                finished_at = DateTimeOffset.Now.ToString("o", CultureInfo.InvariantCulture),
                log,
            });

            File.WriteAllText(path, payload);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"เขียนผลลัพธ์ไม่สำเร็จ: {ex.Message}");
        }
    }

    private static RestoreOptions ParseArguments(string[] args)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        for (var i = 1; i < args.Length - 1; i++)
        {
            if (args[i].StartsWith("--", StringComparison.Ordinal)) map[args[i][2..]] = args[i + 1];
        }

        string Require(string key) => map.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value)
            ? value
            : throw new ArgumentException($"ต้องระบุพารามิเตอร์ --{key}");

        return new RestoreOptions
        {
            DumpPath = Require("dump"),
            ResultPath = Require("result"),
            PgRestorePath = Require("pg-restore"),
            ServiceName = Require("service"),
            Password = ResolvePassword(Require("password")),
            Actor = map.TryGetValue("actor", out var a) && int.TryParse(a, out var id) ? id : 0,
            RestoreArguments = Require("args").Split('\u001f', StringSplitOptions.RemoveEmptyEntries),
        };
    }

    /// <summary>
    /// รหัสผ่านส่งมาเป็นชื่อตัวแปรสภาพแวดล้อม ไม่ใช่ตัวรหัสผ่านเอง
    ///
    /// อาร์กิวเมนต์ของโปรเซสใครบนเครื่องก็อ่านได้ ตัวแปรสภาพแวดล้อมอ่านไม่ได้
    /// จึงส่งแค่ชื่อมาแล้วมาเปิดอ่านเอาตรงนี้
    /// </summary>
    private static string ResolvePassword(string value)
    {
        const string prefix = "env:";

        if (!value.StartsWith(prefix, StringComparison.Ordinal)) return value;

        var name = value[prefix.Length..];

        return Environment.GetEnvironmentVariable(name)
            ?? throw new ArgumentException($"ไม่พบตัวแปรสภาพแวดล้อม {name}");
    }

    private sealed class RestoreOptions
    {
        public required string DumpPath { get; init; }
        public required string ResultPath { get; init; }
        public required string PgRestorePath { get; init; }
        public required string ServiceName { get; init; }
        public required string Password { get; init; }
        public required IReadOnlyList<string> RestoreArguments { get; init; }
        public int Actor { get; init; }
    }
}
