using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace stubtool.web.Editing;

/// <summary>
/// Layout details of the original file that must be preserved so a pull request only shows real edits.
/// </summary>
public sealed record JsonFileFormat(string NewLine, bool HasBom, bool HasTrailingNewLine)
{
    private static readonly byte[] c_Bom = [0xEF, 0xBB, 0xBF];

    public static JsonFileFormat Detect(ReadOnlySpan<byte> p_Content)
    {
        var s_HasBom = p_Content.StartsWith(c_Bom);
        var s_NewLine = p_Content.IndexOf("\r\n"u8) >= 0 ? "\r\n" : "\n";
        var s_HasTrailingNewLine = p_Content.EndsWith("\n"u8);
        return new JsonFileFormat(s_NewLine, s_HasBom, s_HasTrailingNewLine);
    }

    public static ReadOnlySpan<byte> StripBom(ReadOnlySpan<byte> p_Content) =>
        p_Content.StartsWith(c_Bom) ? p_Content[c_Bom.Length..] : p_Content;

    public byte[] Bom => HasBom ? c_Bom : [];
}

/// <summary>
/// Writes a JSON tree the same way stubtool does (indented, default escaping), except that values which were
/// parsed from the original file and never edited are written back verbatim. This keeps hand edits in the
/// upstream file (ex: unescaped apostrophes) intact, so an unmodified document round-trips byte for byte.
/// </summary>
public static class JsonFileWriter
{
    public static byte[] Write(JsonNode p_Root, JsonFileFormat p_Format)
    {
        using var s_Stream = new MemoryStream();
        s_Stream.Write(p_Format.Bom);

        using (var s_Writer = new Utf8JsonWriter(s_Stream, new JsonWriterOptions { Indented = true, NewLine = p_Format.NewLine }))
            WriteNode(s_Writer, p_Root);

        if (p_Format.HasTrailingNewLine)
            s_Stream.Write(Encoding.UTF8.GetBytes(p_Format.NewLine));

        return s_Stream.ToArray();
    }

    private static void WriteNode(Utf8JsonWriter p_Writer, JsonNode? p_Node)
    {
        switch (p_Node)
        {
            case null:
                p_Writer.WriteNullValue();
                break;
            case JsonObject s_Object:
                p_Writer.WriteStartObject();
                foreach (var (s_Name, s_Value) in s_Object)
                {
                    p_Writer.WritePropertyName(s_Name);
                    WriteNode(p_Writer, s_Value);
                }
                p_Writer.WriteEndObject();
                break;
            case JsonArray s_Array:
                p_Writer.WriteStartArray();
                foreach (var s_Item in s_Array)
                    WriteNode(p_Writer, s_Item);
                p_Writer.WriteEndArray();
                break;
            // Values still backed by the parsed document are untouched originals
            case JsonValue s_Value when s_Value.TryGetValue<JsonElement>(out var s_Element):
                p_Writer.WriteRawValue(s_Element.GetRawText(), skipInputValidation: true);
                break;
            default:
                p_Node.WriteTo(p_Writer);
                break;
        }
    }
}
