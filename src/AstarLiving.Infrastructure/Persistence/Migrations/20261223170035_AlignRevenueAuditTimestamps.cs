using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AstarLiving.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// ย้ายคอลัมน์เวลาของตารางรายรับอื่น ๆ ให้เป็น timestamptz เหมือนทุกตารางในฐาน
    ///
    /// ตารางนี้เคยเป็นตารางเดียวใน 11 ตารางที่เก็บเวลาแบบไม่มีโซนเวลา เพราะระบบเดิม
    /// สร้างด้วย SQL เขียนมือ ไม่ได้ผ่าน TypeORM ผลคือค่าเดียวกันตีความได้สองแบบ
    /// ระบบใหม่ถือว่าเป็น UTC ระบบเดิมถือว่าเป็นเวลาท้องถิ่น อ่านรายการเดียวกัน
    /// จึงได้เวลาห่างกัน 7 ชั่วโมง
    ///
    /// เขียน SQL เองแทนที่จะใช้ AlterColumn ที่ EF สร้างให้ เพราะคำสั่งนั้นไม่ระบุ
    /// วิธีแปลงค่า ผลลัพธ์จึงขึ้นกับโซนเวลาของเซิร์ฟเวอร์ ถ้าวันหนึ่งเซิร์ฟเวอร์ไม่ได้
    /// ตั้งเป็น UTC เวลาทั้งตารางจะเลื่อนโดยไม่มีใครรู้
    ///
    /// AT TIME ZONE 'UTC' คือการบอกว่าค่าที่เก็บไว้หมายถึงเวลา UTC ซึ่งตรงกับที่
    /// ระบบใหม่อ่านมาตลอด ข้อมูลเดิมจึงไม่เปลี่ยนความหมาย
    /// </summary>
    public partial class AlignRevenueAuditTimestamps : Migration
    {
        private static readonly string[] Columns = ["created_at", "updated_at", "deleted_at"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            foreach (var column in Columns)
            {
                migrationBuilder.Sql($"""
                    ALTER TABLE gv_receipts_revenues
                    ALTER COLUMN {column} TYPE timestamptz
                    USING {column} AT TIME ZONE 'UTC';
                    """);
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            foreach (var column in Columns)
            {
                migrationBuilder.Sql($"""
                    ALTER TABLE gv_receipts_revenues
                    ALTER COLUMN {column} TYPE timestamp
                    USING {column} AT TIME ZONE 'UTC';
                    """);
            }
        }
    }
}
