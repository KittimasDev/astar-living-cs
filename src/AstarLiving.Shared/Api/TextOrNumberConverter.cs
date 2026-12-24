using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AstarLiving.Shared.Api;

/// <summary>
/// อ่านเลขที่เอกสารที่ส่งมาเป็นตัวเลขก็ได้ ข้อความก็ได้ — หน้าเว็บเดิมส่ง inv_no เป็นตัวเลข
/// </summary>
public sealed class TextOrNumberConverter : JsonConverter<string>
{
    public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType == JsonTokenType.Number
            ? reader.GetDecimal().ToString(CultureInfo.InvariantCulture)
            : reader.GetString();

    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value);
}
