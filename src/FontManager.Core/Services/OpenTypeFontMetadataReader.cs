using System.Buffers.Binary;
using System.IO;
using System.Text;

namespace FontManager.Core.Services;

/// <summary>
/// Leest typografische metadata (familienaam, face-naam, gewicht, stijl, breedte) rechtstreeks
/// uit de binaire OpenType/TrueType-tabellen van een fontbestand ("name", "OS/2", "head"),
/// zonder WPF's <see cref="System.Windows.Media.Fonts"/>-API te gebruiken.
///
/// Waarom niet gewoon Fonts.GetFontFamilies: die route loopt intern via de gedeelde
/// "PresentationFontCache"-achtergrondservice van Windows. Op 2026-08-18 rapporteerde Herbert
/// dat een gescande map met 50 losse fontbestanden een familie ("Bariol") liet zien met een
/// bestandslocatie die daadwerkelijk bij een HEEL ANDER font ("F25 Bank Printer") hoorde — een
/// duidelijk teken van cache-verwarring tussen bestanden bij het snel achter elkaar inlezen van
/// veel losse bestanden (zie §12.13-vervolg in de architectuurdocumentatie). Rechtstreeks uit de
/// bestandsbytes lezen omzeilt die gedeelde cache volledig en is daardoor deterministisch.
///
/// Bewust dezelfde naamvoorkeur als <see cref="WpfFontNameResolver"/> (typografische naam,
/// OpenType name-ID 16/17, met voorkeur voor en-US) zodat dit consistent blijft met hoe
/// <see cref="FontScanService"/> geïnstalleerde fonts benoemt — anders zou eenzelfde font via de
/// twee routes onder een andere naam terechtkomen en nooit als "al geïnstalleerd" matchen.
/// </summary>
public static class OpenTypeFontMetadataReader
{
    private const uint TrueTypeTag = 0x00010000;
    private const uint OpenTypeCffTag = 0x4F54544F; // "OTTO"
    private const uint TrueTag = 0x74727565; // "true"
    private const uint Typ1Tag = 0x74797031; // "typ1"
    private const uint TtcTag = 0x74746366; // "ttcf"

    private const uint NameTag = 0x6E616D65; // "name"
    private const uint Os2Tag = 0x4F532F32; // "OS/2"
    private const uint HeadTag = 0x68656164; // "head"

    public static bool TryRead(string filePath, out FontFileMetadata metadata)
    {
        try
        {
            var data = File.ReadAllBytes(filePath);
            return TryParse(data, filePath, out metadata);
        }
        catch (Exception)
        {
            // Onleesbaar, corrupt, of geen echt fontbestand ondanks de extensie: overslaan.
            metadata = default;
            return false;
        }
    }

    private static bool TryParse(byte[] data, string filePath, out FontFileMetadata metadata)
    {
        metadata = default;

        if (data.Length < 12)
        {
            return false;
        }

        var span = data.AsSpan();
        var sfntVersion = BinaryPrimitives.ReadUInt32BigEndian(span);

        int baseOffset;
        if (sfntVersion == TtcTag)
        {
            // TrueType Collection: header bevat een tabel met offsets naar de losse fonts erin;
            // we lezen alleen het eerste font in de collectie.
            if (data.Length < 16)
            {
                return false;
            }

            var numFonts = BinaryPrimitives.ReadUInt32BigEndian(span[8..]);
            if (numFonts == 0)
            {
                return false;
            }

            var firstOffset = BinaryPrimitives.ReadUInt32BigEndian(span[12..]);
            if (firstOffset > int.MaxValue)
            {
                return false;
            }

            baseOffset = (int)firstOffset;
        }
        else if (sfntVersion == TrueTypeTag || sfntVersion == OpenTypeCffTag || sfntVersion == TrueTag || sfntVersion == Typ1Tag)
        {
            baseOffset = 0;
        }
        else
        {
            // Onbekend/ongeldig bestandsformaat ondanks de .ttf/.otf/.ttc/.otc-extensie.
            return false;
        }

        if (baseOffset < 0 || baseOffset + 12 > data.Length)
        {
            return false;
        }

        var numTables = BinaryPrimitives.ReadUInt16BigEndian(span[(baseOffset + 4)..]);
        var recordsStart = baseOffset + 12;

        int? nameOffset = null, nameLength = null;
        int? os2Offset = null, os2Length = null;
        int? headOffset = null, headLength = null;

        for (var i = 0; i < numTables; i++)
        {
            var recordOffset = recordsStart + (i * 16);
            if (recordOffset + 16 > data.Length)
            {
                return false;
            }

            var tag = BinaryPrimitives.ReadUInt32BigEndian(span[recordOffset..]);
            var tableOffsetRaw = BinaryPrimitives.ReadUInt32BigEndian(span[(recordOffset + 8)..]);
            var tableLengthRaw = BinaryPrimitives.ReadUInt32BigEndian(span[(recordOffset + 12)..]);

            if (tableOffsetRaw > int.MaxValue || tableLengthRaw > int.MaxValue)
            {
                continue;
            }

            var tableOffset = (int)tableOffsetRaw;
            var tableLength = (int)tableLengthRaw;

            if (tableOffset < 0 || tableLength < 0 || tableOffset + (long)tableLength > data.Length)
            {
                continue;
            }

            if (tag == NameTag)
            {
                nameOffset = tableOffset;
                nameLength = tableLength;
            }
            else if (tag == Os2Tag)
            {
                os2Offset = tableOffset;
                os2Length = tableLength;
            }
            else if (tag == HeadTag)
            {
                headOffset = tableOffset;
                headLength = tableLength;
            }
        }

        if (nameOffset is null || nameLength is null)
        {
            return false;
        }

        if (!TryReadNameTable(data, nameOffset.Value, nameLength.Value, out var familyName, out var faceName))
        {
            return false;
        }

        var weight = 400;
        var widthClass = 5;
        bool? isItalicFromOs2 = null;

        if (os2Offset is not null && os2Length is not null && os2Length.Value >= 64)
        {
            var os2 = span.Slice(os2Offset.Value, os2Length.Value);
            weight = BinaryPrimitives.ReadUInt16BigEndian(os2[4..]);
            widthClass = BinaryPrimitives.ReadUInt16BigEndian(os2[6..]);
            var fsSelection = BinaryPrimitives.ReadUInt16BigEndian(os2[62..]);
            isItalicFromOs2 = (fsSelection & 0x0001) != 0;
        }

        var isItalic = isItalicFromOs2 ?? false;
        if (isItalicFromOs2 is null && headOffset is not null && headLength is not null && headLength.Value >= 46)
        {
            var head = span.Slice(headOffset.Value, headLength.Value);
            var macStyle = BinaryPrimitives.ReadUInt16BigEndian(head[44..]);
            isItalic = (macStyle & 0x0002) != 0;
        }

        // Buiten het geldige OpenType-bereik (100-900 resp. 1-9): terugvallen op de neutrale
        // standaardwaarde in plaats van een onbetekenend label te produceren.
        if (weight is < 1 or > 1000)
        {
            weight = 400;
        }

        if (widthClass is < 1 or > 9)
        {
            widthClass = 5;
        }

        metadata = new FontFileMetadata(
            familyName,
            faceName,
            weight,
            FontMetadataFormatter.DescribeWeight(weight),
            isItalic,
            FontMetadataFormatter.DescribeStretch(widthClass),
            Path.GetExtension(filePath).TrimStart('.').ToUpperInvariant());

        return true;
    }

    /// <summary>
    /// Leest de OpenType "name"-tabel en bepaalt de te gebruiken familie-/face-naam: voorkeur
    /// voor de typografische naam (name-ID 16/17), terugval op de compatibele naam (1/2), en
    /// binnen elk name-ID voorkeur voor een Windows-en-US- of Macintosh-Roman-record — exact
    /// dezelfde voorkeursvolgorde als <see cref="WpfFontNameResolver"/> hanteert voor de via WPF
    /// gelezen namen, zodat beide routes voor hetzelfde font tot dezelfde naam komen.
    /// </summary>
    private static bool TryReadNameTable(byte[] data, int offset, int length, out string familyName, out string faceName)
    {
        familyName = string.Empty;
        faceName = string.Empty;

        if (length < 6)
        {
            return false;
        }

        var span = data.AsSpan(offset, length);
        var format = BinaryPrimitives.ReadUInt16BigEndian(span);
        if (format != 0 && format != 1)
        {
            return false;
        }

        var count = BinaryPrimitives.ReadUInt16BigEndian(span[2..]);
        var stringStorageOffset = BinaryPrimitives.ReadUInt16BigEndian(span[4..]);

        string? typographicFamily = null;
        string? typographicSubfamily = null;
        string? family = null;
        string? subfamily = null;

        for (var i = 0; i < count; i++)
        {
            var recordOffset = 6 + (i * 12);
            if (recordOffset + 12 > span.Length)
            {
                break;
            }

            var platformId = BinaryPrimitives.ReadUInt16BigEndian(span[recordOffset..]);
            var languageId = BinaryPrimitives.ReadUInt16BigEndian(span[(recordOffset + 4)..]);
            var nameId = BinaryPrimitives.ReadUInt16BigEndian(span[(recordOffset + 6)..]);
            var strLength = BinaryPrimitives.ReadUInt16BigEndian(span[(recordOffset + 8)..]);
            var strOffset = BinaryPrimitives.ReadUInt16BigEndian(span[(recordOffset + 10)..]);

            var absoluteStart = stringStorageOffset + strOffset;
            if (absoluteStart < 0 || absoluteStart + strLength > span.Length)
            {
                continue;
            }

            var raw = span.Slice(absoluteStart, strLength);
            var text = DecodeNameString(raw, platformId);
            if (string.IsNullOrEmpty(text))
            {
                continue;
            }

            var isPreferredLanguage =
                (platformId == 3 && languageId == 0x0409) ||
                (platformId == 1 && languageId == 0);

            switch (nameId)
            {
                case 16 when isPreferredLanguage || typographicFamily is null:
                    typographicFamily = text;
                    break;
                case 17 when isPreferredLanguage || typographicSubfamily is null:
                    typographicSubfamily = text;
                    break;
                case 1 when isPreferredLanguage || family is null:
                    family = text;
                    break;
                case 2 when isPreferredLanguage || subfamily is null:
                    subfamily = text;
                    break;
            }
        }

        familyName = typographicFamily ?? family ?? string.Empty;
        faceName = typographicSubfamily ?? subfamily ?? "Regular";

        return !string.IsNullOrWhiteSpace(familyName);
    }

    private static string? DecodeNameString(ReadOnlySpan<byte> raw, int platformId)
    {
        try
        {
            if (platformId is 3 or 0)
            {
                // Windows- resp. "Unicode"-platform: altijd UTF-16BE.
                return Encoding.BigEndianUnicode.GetString(raw);
            }

            if (platformId == 1)
            {
                // Macintosh, encoding 0 = MacRoman. Voor de overgrote meerderheid van fontnamen
                // (ASCII-bereik) is dit gelijk aan Latin1; niet-ASCII MacRoman-tekens komen in
                // fontnamen zelden voor, dus deze benadering is bewust simplistisch.
                return Encoding.Latin1.GetString(raw);
            }

            return Encoding.ASCII.GetString(raw);
        }
        catch (Exception)
        {
            return null;
        }
    }
}
