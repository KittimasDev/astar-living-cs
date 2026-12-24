using System.Collections.Concurrent;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.Processing;

namespace AstarLiving.Pdf;

/// <summary>
/// โหลดโลโก้โครงการมาฝังในเอกสาร — พอร์ตจาก loadLogoBuffer ใน invoice-utils.helper.ts
///
/// ย่อให้อยู่ในกรอบ 200x200 แล้วเข้ารหัสเป็น PNG เก็บผลไว้ในหน่วยความจำโดยใช้
/// path กับเวลาแก้ไขไฟล์เป็นกุญแจ เพื่อไม่ต้องย่อซ้ำทุกครั้งที่พิมพ์
///
/// ภาพสำรองตรงกับระบบเดิมสองกรณี: โครงการไม่ได้ใส่โลโก้ได้รูปคนสีเทา (public/image/profile.png)
/// ส่วนโครงการที่มีค่าแต่ไฟล์หายหรือเสียได้กล่องสีเหลือง ไม่โยน exception เพราะต้องพิมพ์เอกสารได้เสมอ
/// </summary>
public class LogoLoader
{
    private const int MaxSize = 200;

    /// <summary>FALLBACK_PNG_BUFFER ของระบบเดิม ย่อขยายเป็นกรอบสี่เหลี่ยมแบบเดียวกัน</summary>
    private static readonly Lazy<byte[]> MissingFileLogo = new(() => Resize(Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8/5+hHgAHggJ/PtG6NwAAAABJRU5ErkJggg==")));

    private static readonly Lazy<byte[]> NoLogo = new(() =>
    {
        using var stream = typeof(LogoLoader).Assembly.GetManifestResourceStream("AstarLiving.Pdf.Assets.no-logo.png")
                           ?? throw new InvalidOperationException("ไม่พบภาพสำรองของโลโก้");
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return Resize(buffer.ToArray());
    });

    private readonly ConcurrentDictionary<string, byte[]> _cache = new();

    /// <summary>
    /// คืนไบต์ของโลโก้ที่พร้อมฝังในเอกสาร
    /// </summary>
    /// <param name="physicalPath">
    /// path จริงบนดิสก์ — ผู้เรียกเป็นคนแปลงจาก path สัมพัทธ์ในฐานข้อมูลมาให้แล้ว
    /// </param>
    public byte[] Load(string? physicalPath)
    {
        if (string.IsNullOrWhiteSpace(physicalPath)) return NoLogo.Value;
        if (!File.Exists(physicalPath)) return MissingFileLogo.Value;

        try
        {
            // ใส่เวลาแก้ไขไฟล์ในกุญแจ เพื่อให้เปลี่ยนโลโก้แล้วเห็นผลทันทีโดยไม่ต้องรีสตาร์ท
            var key = $"{physicalPath}::{File.GetLastWriteTimeUtc(physicalPath).Ticks}";

            return _cache.GetOrAdd(key, _ => Resize(File.ReadAllBytes(physicalPath)));
        }
        catch (Exception)
        {
            // ไฟล์เสียหรืออ่านไม่ได้ ก็ยังต้องพิมพ์เอกสารออกมาได้
            return MissingFileLogo.Value;
        }
    }

    private static byte[] Resize(byte[] source)
    {
        using var image = Image.Load(source);

        image.Mutate(x => x.Resize(new ResizeOptions
        {
            Size = new Size(MaxSize, MaxSize),
            Mode = ResizeMode.Max,
        }));

        using var buffer = new MemoryStream();
        image.Save(buffer, new PngEncoder { CompressionLevel = PngCompressionLevel.BestCompression });
        return buffer.ToArray();
    }
}
