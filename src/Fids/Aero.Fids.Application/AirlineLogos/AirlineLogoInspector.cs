using System.Buffers.Binary;
using System.Globalization;
using System.Xml;
using Aero.Fids.Domain;

namespace Aero.Fids.Application.AirlineLogos;

public sealed record AirlineLogoImageInfo(string ContentType, int Width, int Height);

/// <summary>
/// Checks an uploaded logo and reads its width and height from the bytes, with no image library. The type comes from the bytes, never from the
/// file name or the browser's content type. PNG, JPEG and WebP are read from their headers. An SVG is parsed as XML and <b>rejected</b> (not
/// sanitized, so the stored file is the uploaded file) when it has a script, a foreign object, an event handler attribute, a DOCTYPE, or a
/// reference that is not to something inside the same file.
/// </summary>
public static class AirlineLogoInspector
{
    public const string Png = "image/png";
    public const string Jpeg = "image/jpeg";
    public const string WebP = "image/webp";
    public const string Svg = "image/svg+xml";

    private const string _svgNamespace = "http://www.w3.org/2000/svg";

    private static readonly string[] _forbiddenElements =
    [
        "script", "foreignObject", "iframe", "embed", "object", "applet", "audio", "video", "canvas",
        // These two can change an attribute, such as an href, after the checks.
        "set", "animate",
    ];

    public static AirlineLogoImageInfo Inspect(byte[] data)
    {
        if (data.Length == 0)
            throw new FidsValidationException("The file is empty.");
        if (data.Length > AirlineLogoRules.MaxFileBytes)
            throw new FidsValidationException($"The file is larger than {AirlineLogoRules.MaxFileBytes / 1024 / 1024} MB.");

        var info = ReadPng(data) ?? ReadJpeg(data) ?? ReadWebP(data) ?? ReadSvg(data)
            ?? throw new FidsValidationException("Only PNG, JPEG, WebP and SVG images are accepted.");

        if (info.Width < 1 || info.Height < 1)
            throw new FidsValidationException("The image has no width or height.");
        if (info.Width > AirlineLogoRules.MaxDimension || info.Height > AirlineLogoRules.MaxDimension)
            throw new FidsValidationException(
                $"The image is {info.Width}×{info.Height} px. The largest allowed is {AirlineLogoRules.MaxDimension}×{AirlineLogoRules.MaxDimension} px.");
        return info;
    }

    private static AirlineLogoImageInfo? ReadPng(byte[] d)
    {
        ReadOnlySpan<byte> signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        if (d.Length < 8 || !d.AsSpan(0, 8).SequenceEqual(signature))
            return null;
        // The first chunk must be IHDR: length(4) "IHDR" width(4) height(4).
        if (d.Length < 24 || !d.AsSpan(12, 4).SequenceEqual("IHDR"u8))
            throw new FidsValidationException("The PNG file is damaged.");
        return Sized(Png, BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(16)), BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(20)));
    }

    private static AirlineLogoImageInfo? ReadJpeg(byte[] d)
    {
        if (d.Length < 4 || d[0] != 0xFF || d[1] != 0xD8)
            return null;

        var i = 2;
        while (i + 9 < d.Length)
        {
            if (d[i] != 0xFF)
            {
                i++;
                continue;
            }

            var marker = d[i + 1];
            if (marker == 0xFF)
            {
                i++;
                continue;
            }
            // SOF0..SOF15 except DHT (C4), JPG (C8) and DAC (CC) carry the frame size.
            if (marker is >= 0xC0 and <= 0xCF && marker is not (0xC4 or 0xC8 or 0xCC))
                return Sized(Jpeg, BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(i + 7)), BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(i + 5)));
            // Markers without a length: TEM, RSTn, SOI, EOI. Start of scan means the headers ended without a frame.
            if (marker is 0x01 or (>= 0xD0 and <= 0xD9) || marker == 0x00)
            {
                i += 2;
                continue;
            }
            if (marker == 0xDA)
                break;

            i += 2 + BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(i + 2));
        }

        throw new FidsValidationException("The JPEG file is damaged.");
    }

    private static AirlineLogoImageInfo? ReadWebP(byte[] d)
    {
        if (d.Length < 12 || !d.AsSpan(0, 4).SequenceEqual("RIFF"u8) || !d.AsSpan(8, 4).SequenceEqual("WEBP"u8))
            return null;
        if (d.Length < 30)
            throw new FidsValidationException("The WebP file is damaged.");

        var kind = d.AsSpan(12, 4);
        if (kind.SequenceEqual("VP8X"u8))
            return Sized(WebP, 1 + (d[24] | d[25] << 8 | d[26] << 16), 1 + (d[27] | d[28] << 8 | d[29] << 16));
        if (kind.SequenceEqual("VP8L"u8) && d[20] == 0x2F)
        {
            var bits = BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(21));
            return Sized(WebP, 1 + (bits & 0x3FFF), 1 + ((bits >> 14) & 0x3FFF));
        }
        if (kind.SequenceEqual("VP8 "u8) && d[23] == 0x9D && d[24] == 0x01 && d[25] == 0x2A)
            return Sized(WebP, BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(26)) & 0x3FFF, BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(28)) & 0x3FFF);

        throw new FidsValidationException("The WebP file is damaged.");
    }

    private static AirlineLogoImageInfo? ReadSvg(byte[] d)
    {
        // Text only. A binary file that is none of the types above is not an SVG.
        if (Array.IndexOf(d, (byte)0, 0, Math.Min(d.Length, 512)) >= 0)
            return null;

        XmlReaderSettings settings = new()
        {
            // A DOCTYPE could define entities (billion laughs) or point to an external file, so it is not read at all.
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersFromEntities = 0,
            MaxCharactersInDocument = AirlineLogoRules.MaxFileBytes * 2,
            IgnoreComments = true,
        };

        try
        {
            using var reader = XmlReader.Create(new MemoryStream(d), settings);
            string? width = null, height = null, viewBox = null;
            var inStyle = false;
            var depth = 0;
            while (reader.Read())
            {
                switch (reader.NodeType)
                {
                    case XmlNodeType.Element:
                        depth++;
                        if (depth == 1)
                        {
                            if (reader.LocalName != "svg" || reader.NamespaceURI != _svgNamespace)
                                return null;
                            width = reader.GetAttribute("width");
                            height = reader.GetAttribute("height");
                            viewBox = reader.GetAttribute("viewBox");
                        }
                        inStyle = CheckElement(reader);
                        if (reader.IsEmptyElement)
                            depth--;
                        break;
                    case XmlNodeType.EndElement:
                        inStyle = false;
                        depth--;
                        break;
                    case XmlNodeType.Text or XmlNodeType.CDATA when inStyle:
                        CheckCss(reader.Value);
                        break;
                }
            }

            return depth == 0 && TrySvgSize(width, height, viewBox, out var w, out var h)
                ? new AirlineLogoImageInfo(Svg, w, h)
                : throw new FidsValidationException("The SVG has no width and height. Give the svg element a width and height, or a viewBox.");
        }
        catch (XmlException ex)
        {
            throw new FidsValidationException($"The SVG is not valid or not allowed ({ex.Message.TrimEnd('.')}). A DOCTYPE is not accepted.");
        }
    }


    // Returns whether the element is a style element, whose text is checked too.
    private static bool CheckElement(XmlReader reader)
    {
        var isStyle = reader.LocalName.Equals("style", StringComparison.OrdinalIgnoreCase) && !reader.IsEmptyElement;
        if (_forbiddenElements.Contains(reader.LocalName, StringComparer.OrdinalIgnoreCase))
            throw new FidsValidationException($"The SVG has a <{reader.LocalName}> element, which is not allowed.");
        if (!reader.HasAttributes)
            return isStyle;

        while (reader.MoveToNextAttribute())
        {
            var name = reader.LocalName;
            var value = reader.Value;
            if (name.StartsWith("on", StringComparison.OrdinalIgnoreCase))
                throw new FidsValidationException($"The SVG has an event handler attribute ({reader.Name}), which is not allowed.");
            if (name.Equals("href", StringComparison.OrdinalIgnoreCase) && !value.TrimStart().StartsWith('#'))
                throw new FidsValidationException("The SVG refers to something outside the file (href). Only references inside the file (#id) are allowed.");
            if (name.Equals("style", StringComparison.OrdinalIgnoreCase))
                CheckCss(value);
            else if (value.Contains("javascript:", StringComparison.OrdinalIgnoreCase) || value.Contains("data:text/html", StringComparison.OrdinalIgnoreCase))
                throw new FidsValidationException("The SVG has a script reference, which is not allowed.");
            else
                CheckUrls(value);
        }
        reader.MoveToElement();
        return isStyle;
    }

    private static void CheckCss(string css)
    {
        if (css.Contains("@import", StringComparison.OrdinalIgnoreCase) || css.Contains("javascript:", StringComparison.OrdinalIgnoreCase)
            || css.Contains("expression(", StringComparison.OrdinalIgnoreCase) || css.Contains("behavior:", StringComparison.OrdinalIgnoreCase))
            throw new FidsValidationException("The SVG style has an import or script, which is not allowed.");
        CheckUrls(css);
    }

    // url(#id) is fine; url(http://...), url(data:...) or url(file) is a reference outside the file.
    private static void CheckUrls(string text)
    {
        var from = 0;
        while ((from = text.IndexOf("url(", from, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            from += 4;
            while (from < text.Length && (char.IsWhiteSpace(text[from]) || text[from] is '\'' or '"'))
                from++;
            if (from >= text.Length || text[from] != '#')
                throw new FidsValidationException("The SVG refers to something outside the file (url()). Only references inside the file (#id) are allowed.");
        }
    }

    private static bool TrySvgSize(string? width, string? height, string? viewBox, out int w, out int h)
    {
        w = h = 0;
        var hasWidth = TryLength(width, out var wd);
        var hasHeight = TryLength(height, out var ht);
        if (!hasWidth || !hasHeight)
        {
            var parts = viewBox?.Split([' ', ',', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
            if (parts is { Length: 4 }
                && double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var vw)
                && double.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var vh) && vw > 0 && vh > 0)
            {
                // With one of the two given, the viewBox ratio gives the other.
                wd = hasWidth ? wd : hasHeight ? ht * vw / vh : vw;
                ht = hasHeight ? ht : hasWidth ? wd * vh / vw : vh;
            }
            else
                return false;
        }

        w = (int)Math.Round(wd, MidpointRounding.AwayFromZero);
        h = (int)Math.Round(ht, MidpointRounding.AwayFromZero);
        return true;
    }

    // Unitless and px lengths; pt is converted. Percentages and other units say nothing about the size.
    private static bool TryLength(string? text, out double px)
    {
        px = 0;
        var value = text?.Trim();
        if (string.IsNullOrEmpty(value))
            return false;

        var factor = 1.0;
        if (value.EndsWith("px", StringComparison.OrdinalIgnoreCase))
            value = value[..^2];
        else if (value.EndsWith("pt", StringComparison.OrdinalIgnoreCase))
        {
            value = value[..^2];
            factor = 4.0 / 3.0;
        }
        return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out px) && (px *= factor) > 0;
    }

    private static AirlineLogoImageInfo Sized(string type, long width, long height) =>
        new(type, (int)Math.Min(width, int.MaxValue), (int)Math.Min(height, int.MaxValue));
}
