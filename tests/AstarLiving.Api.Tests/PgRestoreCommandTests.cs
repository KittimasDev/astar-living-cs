using AstarLiving.Api.Configuration;
using AstarLiving.Api.Modules.Maintenance;
using FluentAssertions;
using Xunit;

namespace AstarLiving.Api.Tests;

/// <summary>
/// อาร์กิวเมนต์และการอ่านสารบัญของ pg_restore
///
/// ชุดนี้คุมสิ่งที่ผิดแล้วข้อมูลลูกค้าหาย ไม่ใช่แค่หน้าจอเพี้ยน
/// จึงตรวจละเอียดกว่าที่ดูจำเป็น
/// </summary>
public class PgRestoreCommandTests
{
    private static DatabaseOptions Options() => new()
    {
        Host = "10.0.0.5",
        Port = 5433,
        Database = "lukkhacustomer",
        Username = "asliving_app",
        Password = "ห้ามโผล่ในอาร์กิวเมนต์",
    };

    [Fact]
    public void อ่านค่าเชื่อมต่อจากค่าตั้งไม่ฮาร์ดโค้ด()
    {
        var arguments = PgRestoreCommand.BuildArguments(Options(), @"C:\temp\x.dump");

        arguments.Should().ContainInOrder("-h", "10.0.0.5");
        arguments.Should().ContainInOrder("-p", "5433");
        arguments.Should().ContainInOrder("-U", "asliving_app");
        arguments.Should().ContainInOrder("-d", "lukkhacustomer");
    }

    [Fact]
    public void รหัสผ่านต้องไม่อยู่ในอาร์กิวเมนต์เพราะใครบนเครื่องก็อ่านได้()
    {
        var arguments = PgRestoreCommand.BuildArguments(Options(), @"C:\temp\x.dump");

        arguments.Should().NotContain("ห้ามโผล่ในอาร์กิวเมนต์");
    }

    /// <summary>
    /// ขาดธงไหนไปก็กู้คืนล้มกลางคัน แล้วเหลือฐานข้อมูลครึ่ง ๆ กลาง ๆ
    /// ที่แย่กว่าสภาพก่อนกู้คืน จึงตรึงไว้ทั้งสี่ตัว
    /// </summary>
    [Fact]
    public void ต้องมีธงที่ขาดไม่ได้ครบทุกตัว()
    {
        var arguments = PgRestoreCommand.BuildArguments(Options(), @"C:\temp\x.dump");

        arguments.Should().Contain("--clean");
        arguments.Should().Contain("--if-exists");
        arguments.Should().Contain("--no-owner");
        arguments.Should().Contain("--no-privileges");
    }

    [Fact]
    public void ที่อยู่ไฟล์ต้องอยู่ท้ายสุด()
    {
        var arguments = PgRestoreCommand.BuildArguments(Options(), @"C:\temp\x.dump");

        arguments[^1].Should().Be(@"C:\temp\x.dump");
    }

    /// <summary>การอ่านสารบัญต้องไม่มีอะไรที่ทำให้ไปแตะฐานข้อมูลเข้า</summary>
    [Fact]
    public void อ่านสารบัญต้องไม่แตะฐานข้อมูล()
    {
        var arguments = PgRestoreCommand.BuildListArguments(@"C:\temp\x.dump");

        arguments.Should().Contain("--list");
        arguments.Should().NotContain("-d");
        arguments.Should().NotContain("--clean");
    }

    [Fact]
    public void อ่านชื่อตารางจากสารบัญได้()
    {
        const string output = """
            ;
            ; Archive created at 2026-12-23 21:00:00 +07
            ;
            3171; 0 16939 TABLE DATA public gv_residents asliving_app
            3172; 0 16945 TABLE DATA public gv_payments asliving_app
            215; 1259 16939 TABLE public gv_residents asliving_app
            """;

        var tables = PgRestoreCommand.ParseDataTables(output);

        // บรรทัด TABLE เฉย ๆ เป็นโครงตาราง ไม่ใช่ข้อมูล จึงต้องไม่ถูกนับ
        tables.Should().BeEquivalentTo(["gv_residents", "gv_payments"]);
    }

    [Fact]
    public void สารบัญว่างได้รายการว่าง()
    {
        PgRestoreCommand.ParseDataTables(string.Empty).Should().BeEmpty();
    }

    /// <summary>
    /// เคสที่กันคือผู้ใช้หยิบไฟล์สำรองของระบบอื่นมาใส่
    /// ซึ่งกู้คืนผ่านได้แต่จะเหลือฐานข้อมูลที่ไม่มีตารางที่โปรแกรมต้องใช้เลย
    /// </summary>
    [Fact]
    public void ไฟล์ของระบบอื่นต้องถูกปฏิเสธ()
    {
        var other = PgRestoreCommand.ParseDataTables(
            "3171; 0 16939 TABLE DATA public wp_posts someone");

        PgRestoreCommand.LooksLikeAstarLivingDump(other).Should().BeFalse();
    }

    [Fact]
    public void ไฟล์ที่ขาดตารางสำคัญไปตารางเดียวก็ต้องถูกปฏิเสธ()
    {
        PgRestoreCommand.LooksLikeAstarLivingDump(["gv_residents", "gv_payments"])
            .Should().BeFalse("ขาด gv_users ซึ่งแปลว่ากู้คืนแล้วจะล็อกอินไม่ได้");
    }

    [Fact]
    public void ไฟล์ของระบบนี้ต้องผ่าน()
    {
        PgRestoreCommand.LooksLikeAstarLivingDump(
            ["gv_residents", "gv_payments", "gv_users", "gv_projects"])
            .Should().BeTrue();
    }
}
