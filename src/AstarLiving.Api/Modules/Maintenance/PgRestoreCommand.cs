using System.Globalization;
using AstarLiving.Api.Configuration;

namespace AstarLiving.Api.Modules.Maintenance;

/// <summary>
/// ประกอบอาร์กิวเมนต์ของ pg_restore
///
/// แยกเป็นฟังก์ชันล้วนด้วยเหตุผลเดียวกับ <see cref="PgDumpCommand"/>
/// คือเขียนเทสต์ได้โดยไม่ต้องมี PostgreSQL และตรึงธงที่พลาดแล้วเจ็บไว้
///
/// ธงสามตัวที่ขาดไม่ได้
///   --clean --if-exists  ลบของเดิมก่อนใส่ของใหม่ ไม่งั้นจะชนกับตารางที่มีอยู่
///   --no-owner           ไฟล์จากเครื่องอื่นอาจอ้างชื่อเจ้าของที่เครื่องนี้ไม่มี
///   --no-privileges      ด้วยเหตุผลเดียวกัน สิทธิ์ของเครื่องปลายทางถูกอยู่แล้ว
///
/// รหัสผ่านห้ามอยู่ในอาร์กิวเมนต์ ต้องส่งทาง PGPASSWORD เท่านั้น
/// </summary>
public static class PgRestoreCommand
{
    public static IReadOnlyList<string> BuildArguments(DatabaseOptions database, string dumpPath) =>
    [
        "-h", database.Host,
        "-p", database.Port.ToString(CultureInfo.InvariantCulture),
        "-U", database.Username,
        "-d", database.Database,
        "--clean",
        "--if-exists",
        "--no-owner",
        "--no-privileges",
        dumpPath,
    ];

    /// <summary>
    /// อาร์กิวเมนต์สำหรับอ่านสารบัญในไฟล์โดยไม่แตะฐานข้อมูล
    /// ใช้พิสูจน์ว่าไฟล์เปิดได้จริงก่อนจะไปทำอะไรกับข้อมูลของจริง
    /// </summary>
    public static IReadOnlyList<string> BuildListArguments(string dumpPath) =>
    [
        "--list",
        dumpPath,
    ];

    /// <summary>
    /// นับตารางที่มีข้อมูลจากสารบัญที่ pg_restore --list พิมพ์ออกมา
    ///
    /// บรรทัดที่สนใจหน้าตาแบบนี้
    ///   3171; 0 16939 TABLE DATA public gv_residents asliving_app
    /// </summary>
    public static IReadOnlyList<string> ParseDataTables(string listOutput)
    {
        var tables = new List<string>();

        foreach (var line in listOutput.Split('\n'))
        {
            var marker = line.IndexOf("TABLE DATA ", StringComparison.Ordinal);
            if (marker < 0) continue;

            var parts = line[(marker + "TABLE DATA ".Length)..]
                .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            // รูปแบบคือ <schema> <table> <owner> เราสนใจแค่ชื่อตาราง
            if (parts.Length >= 2) tables.Add(parts[1]);
        }

        return tables;
    }

    /// <summary>
    /// ไฟล์ที่ใช้ได้ต้องมีตารางของระบบนี้อยู่จริง
    ///
    /// กันเคสที่ผู้ใช้หยิบไฟล์สำรองของระบบอื่นมาใส่ ซึ่งจะกู้คืนผ่านแต่ได้
    /// ฐานข้อมูลที่ไม่มีตารางที่โปรแกรมต้องการเลย แล้วทุกหน้าจอพังพร้อมกัน
    /// </summary>
    public static bool LooksLikeAstarLivingDump(IReadOnlyList<string> dataTables) =>
        dataTables.Any(t => t.Equals("gv_residents", StringComparison.OrdinalIgnoreCase))
        && dataTables.Any(t => t.Equals("gv_payments", StringComparison.OrdinalIgnoreCase))
        && dataTables.Any(t => t.Equals("gv_users", StringComparison.OrdinalIgnoreCase));
}
