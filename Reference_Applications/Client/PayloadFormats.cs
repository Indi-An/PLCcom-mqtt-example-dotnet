using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;

// The payload-format encoding logic lives in its own WPF-free type so the client
// tool unit tests can call it directly, mirroring the Java ClientToolPayloadFormatTest.
[assembly: InternalsVisibleTo("PLCcom.Mqtt.ClientTool.Tests")]

namespace PLCcom.Mqtt.SampleApplications.Client;

/// <summary>
/// Converts between the payload editor text and the raw bytes to publish, according
/// to the selected payload format. Mirrors the Java client tool so both tools behave
/// identically: Plaintext and JSON are sent verbatim as UTF-8 (JSON is validated
/// first), Base64 and Hex are decoded into raw bytes.
/// </summary>
internal static class PayloadFormats
{
    internal const string Plaintext = "Plaintext";
    internal const string Json = "JSON";
    internal const string Base64 = "Base64";
    internal const string Hex = "Hex";

    // Small template inserted when switching an empty editor to JSON.
    internal const string JsonTemplate = "{\n  \"msg\": \"Hello from PLCcom MQTT Client Tool\"\n}";

    private static readonly JsonSerializerOptions PrettyJson = new JsonSerializerOptions { WriteIndented = true };

    /// <summary>
    /// STRICT: converts editor text into the bytes to publish. Plaintext and JSON are
    /// sent verbatim as UTF-8 (JSON is validated first and throws when malformed);
    /// Base64 and Hex are decoded into raw bytes and throw on invalid input.
    /// </summary>
    internal static byte[] EncodePublishPayload(string payloadFormat, string text)
    {
        string actualText = text ?? string.Empty;
        if (payloadFormat == Base64)
        {
            return Convert.FromBase64String(CollapseWhitespace(actualText));
        }

        if (payloadFormat == Hex)
        {
            return DecodeHex(actualText);
        }

        if (payloadFormat == Json)
        {
            using (JsonDocument.Parse(actualText))
            {
                // Parsing validates the JSON; the exact text is sent unchanged below.
            }

            return Encoding.UTF8.GetBytes(actualText);
        }

        return Encoding.UTF8.GetBytes(actualText); // Plaintext
    }

    /// <summary>
    /// Controls the MQTT 5 Payload Format Indicator (UTF-8 flag): only Plaintext and
    /// JSON are text formats, Base64 and Hex carry binary data.
    /// </summary>
    internal static bool IsTextPayloadFormat(string payloadFormat)
    {
        return payloadFormat == Plaintext || payloadFormat == Json;
    }

    /// <summary>
    /// LENIENT: decodes editor text into raw bytes using the given format, never
    /// throwing. Invalid Base64/Hex falls back to the UTF-8 bytes of the raw text so
    /// switching formats can never lose what the user typed. Used only for the
    /// on-screen conversion; the actual publish uses the strict <see cref="EncodePublishPayload"/>.
    /// </summary>
    internal static byte[] DecodePayloadBytesLenient(string format, string text)
    {
        string actualText = text ?? string.Empty;
        try
        {
            if (format == Base64)
            {
                return Convert.FromBase64String(CollapseWhitespace(actualText));
            }

            if (format == Hex)
            {
                return DecodeHex(actualText);
            }
        }
        catch (Exception ex) when (ex is FormatException || ex is ArgumentException)
        {
            // Malformed Base64/Hex: keep the raw text so nothing is lost.
        }

        return Encoding.UTF8.GetBytes(actualText);
    }

    /// <summary>
    /// Renders raw bytes as editor text in the given format. JSON keeps an existing
    /// JSON object/array unchanged and otherwise wraps the text into a small
    /// <c>{"msg": ...}</c> object.
    /// </summary>
    internal static string EncodePayloadText(string format, byte[] bytes)
    {
        byte[] actualBytes = bytes ?? Array.Empty<byte>();
        if (format == Base64)
        {
            return Convert.ToBase64String(actualBytes);
        }

        if (format == Hex)
        {
            return ToHex(actualBytes);
        }

        if (format == Json)
        {
            string text = Encoding.UTF8.GetString(actualBytes);
            if (LooksLikeJsonDocument(text))
            {
                return text;
            }

            return JsonSerializer.Serialize(new Dictionary<string, string> { ["msg"] = text }, PrettyJson);
        }

        return Encoding.UTF8.GetString(actualBytes); // Plaintext
    }

    /// <summary>
    /// Returns <see langword="true"/> when the text, after trimming, starts with
    /// '{' or '[' and parses as a JSON object or array.
    /// </summary>
    internal static bool LooksLikeJsonDocument(string text)
    {
        if (text == null)
        {
            return false;
        }

        string trimmed = text.Trim();
        if (trimmed.Length == 0 || (trimmed[0] != '{' && trimmed[0] != '['))
        {
            return false;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(trimmed);
            JsonValueKind kind = document.RootElement.ValueKind;
            return kind == JsonValueKind.Object || kind == JsonValueKind.Array;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>
    /// Removes every whitespace character from the text.
    /// </summary>
    internal static string CollapseWhitespace(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        StringBuilder builder = new StringBuilder(text.Length);
        foreach (char character in text)
        {
            if (!char.IsWhiteSpace(character))
            {
                builder.Append(character);
            }
        }

        return builder.ToString();
    }

    /// <summary>
    /// Decodes a hex string into raw bytes. Whitespace is ignored and case does not
    /// matter; an odd number of digits or a non-hex character throws.
    /// </summary>
    internal static byte[] DecodeHex(string text)
    {
        string hex = CollapseWhitespace(text);
        if ((hex.Length & 1) == 1)
        {
            throw new FormatException("Hex payload must have an even number of digits");
        }

        byte[] bytes = new byte[hex.Length / 2];
        for (int index = 0; index < bytes.Length; index++)
        {
            int high = HexDigit(hex[index * 2]);
            int low = HexDigit(hex[(index * 2) + 1]);
            if (high < 0 || low < 0)
            {
                throw new FormatException("Hex payload contains a non-hex character");
            }

            bytes[index] = (byte)((high << 4) | low);
        }

        return bytes;
    }

    /// <summary>
    /// Encodes raw bytes as an upper-case hex string.
    /// </summary>
    internal static string ToHex(byte[] bytes)
    {
        byte[] data = bytes ?? Array.Empty<byte>();
#if NETFRAMEWORK
        // net48 has no Convert.ToHexString; BitConverter yields the same upper-case hex.
        return BitConverter.ToString(data).Replace("-", string.Empty);
#else
        return Convert.ToHexString(data);
#endif
    }

    private static int HexDigit(char character)
    {
        if (character >= '0' && character <= '9')
        {
            return character - '0';
        }

        if (character >= 'a' && character <= 'f')
        {
            return character - 'a' + 10;
        }

        if (character >= 'A' && character <= 'F')
        {
            return character - 'A' + 10;
        }

        return -1;
    }
}
