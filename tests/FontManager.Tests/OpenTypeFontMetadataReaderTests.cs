using System.Buffers.Binary;
using System.IO;
using System.Text;
using FontManager.Core.Services;
using Xunit;

namespace FontManager.Tests;

/// <summary>
/// Regressietests voor de bugfix op 2026-08-18: <see cref="FontFileMetadataReader"/> delegeert
/// nu naar <see cref="OpenTypeFontMetadataReader"/>, die OpenType-tabellen rechtstreeks uit de
/// bestandsbytes parseert in plaats van via WPF's Fonts.GetFontFamilies — dat laatste bleek bij
/// het snel achter elkaar inlezen van veel losse fontbestanden metadata van het ene bestand aan
/// een ander bestandspad te kunnen koppelen (Herberts "Bariol"/"F25 Bank Printer"-bugrapport).
/// Deze tests bouwen minimale, synthetische sfnt-bestanden in het geheugen op, zodat de parsing
/// deterministisch getest kan worden zonder een echt fontbestand nodig te hebben.
/// </summary>
public class OpenTypeFontMetadataReaderTests : IDisposable
{
    private readonly string _tempFile;

    public OpenTypeFontMetadataReaderTests()
    {
        _tempFile = Path.Combine(Path.GetTempPath(), $"fontmanager-opentype-tests-{Guid.NewGuid():N}.ttf");
    }

    public void Dispose()
    {
        if (File.Exists(_tempFile))
        {
            File.Delete(_tempFile);
        }
    }

    [Fact]
    public void TryRead_ReadsFamilyAndFace_FromCompatibleNameRecords()
    {
        var nameTable = BuildNameTable(new[]
        {
            (PlatformId: (ushort)3, EncodingId: (ushort)1, LanguageId: (ushort)0x0409, NameId: (ushort)1, Text: "Test Family"),
            (PlatformId: (ushort)3, EncodingId: (ushort)1, LanguageId: (ushort)0x0409, NameId: (ushort)2, Text: "Bold"),
        });

        var bytes = BuildSfntFile(0x00010000, new() { ["name"] = nameTable });
        File.WriteAllBytes(_tempFile, bytes);

        var ok = FontFileMetadataReader.TryRead(_tempFile, out var metadata);

        Assert.True(ok);
        Assert.Equal("Test Family", metadata.FamilyName);
        Assert.Equal("Bold", metadata.FaceName);
        Assert.Equal(400, metadata.Weight); // Geen OS/2-tabel: terugval op Regular/400.
    }

    [Fact]
    public void TryRead_PrefersTypographicNames_OverCompatibleNames()
    {
        var nameTable = BuildNameTable(new[]
        {
            (PlatformId: (ushort)3, EncodingId: (ushort)1, LanguageId: (ushort)0x0409, NameId: (ushort)1, Text: "Compatible Family"),
            (PlatformId: (ushort)3, EncodingId: (ushort)1, LanguageId: (ushort)0x0409, NameId: (ushort)2, Text: "Regular"),
            (PlatformId: (ushort)3, EncodingId: (ushort)1, LanguageId: (ushort)0x0409, NameId: (ushort)16, Text: "Typographic Family"),
            (PlatformId: (ushort)3, EncodingId: (ushort)1, LanguageId: (ushort)0x0409, NameId: (ushort)17, Text: "Black"),
        });

        var bytes = BuildSfntFile(0x00010000, new() { ["name"] = nameTable });
        File.WriteAllBytes(_tempFile, bytes);

        var ok = FontFileMetadataReader.TryRead(_tempFile, out var metadata);

        Assert.True(ok);
        Assert.Equal("Typographic Family", metadata.FamilyName);
        Assert.Equal("Black", metadata.FaceName);
    }

    [Fact]
    public void TryRead_ReadsWeightWidthAndItalic_FromOs2Table()
    {
        var nameTable = BuildNameTable(new[]
        {
            (PlatformId: (ushort)3, EncodingId: (ushort)1, LanguageId: (ushort)0x0409, NameId: (ushort)1, Text: "Weighted Family"),
            (PlatformId: (ushort)3, EncodingId: (ushort)1, LanguageId: (ushort)0x0409, NameId: (ushort)2, Text: "Bold Italic"),
        });

        // widthClass 2 valt binnen FontMetadataFormatter.DescribeStretch's "<= 2 => Condensed"-bucket
        // (dat is een vereenvoudigde 3-brede indeling, geen 1-op-1 vertaling van de 9 OpenType-
        // breedteklassen — widthClass 3 zou daar dus "Normal" opleveren, niet "Condensed").
        var os2Table = BuildOs2Table(weight: 700, widthClass: 2, italic: true);

        var bytes = BuildSfntFile(0x00010000, new()
        {
            ["name"] = nameTable,
            ["OS/2"] = os2Table,
        });
        File.WriteAllBytes(_tempFile, bytes);

        var ok = FontFileMetadataReader.TryRead(_tempFile, out var metadata);

        Assert.True(ok);
        Assert.Equal(700, metadata.Weight);
        Assert.Equal("Bold", metadata.WeightLabel);
        Assert.Equal("Condensed", metadata.StretchLabel);
        Assert.True(metadata.IsItalic);
    }

    [Fact]
    public void TryRead_ReturnsFalse_ForTooShortFile()
    {
        File.WriteAllBytes(_tempFile, new byte[] { 1, 2, 3 });

        var ok = FontFileMetadataReader.TryRead(_tempFile, out _);

        Assert.False(ok);
    }

    [Fact]
    public void TryRead_ReturnsFalse_ForUnrecognizedSfntVersion()
    {
        var nameTable = BuildNameTable(new[]
        {
            (PlatformId: (ushort)3, EncodingId: (ushort)1, LanguageId: (ushort)0x0409, NameId: (ushort)1, Text: "Whatever"),
        });

        // Bewust een ongeldige sfnt-versie-tag, alsof een willekeurig bestand toevallig de
        // .ttf-extensie heeft zonder een echt fontbestand te zijn.
        var bytes = BuildSfntFile(0x12345678, new() { ["name"] = nameTable });
        File.WriteAllBytes(_tempFile, bytes);

        var ok = FontFileMetadataReader.TryRead(_tempFile, out _);

        Assert.False(ok);
    }

    [Fact]
    public void TryRead_ReturnsFalse_WhenNoNameTablePresent()
    {
        var bytes = BuildSfntFile(0x00010000, new() { ["OS/2"] = BuildOs2Table(400, 5, false) });
        File.WriteAllBytes(_tempFile, bytes);

        var ok = FontFileMetadataReader.TryRead(_tempFile, out _);

        Assert.False(ok);
    }

    /// <summary>Bouwt een minimaal, geldig sfnt-bestand op met de meegegeven tabellen.</summary>
    private static byte[] BuildSfntFile(uint sfntVersion, Dictionary<string, byte[]> tables)
    {
        var numTables = tables.Count;
        var headerSize = 12 + (numTables * 16);
        var dataOffset = headerSize;

        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);

        WriteUInt32BigEndian(writer, sfntVersion);
        WriteUInt16BigEndian(writer, (ushort)numTables);
        WriteUInt16BigEndian(writer, 0); // searchRange
        WriteUInt16BigEndian(writer, 0); // entrySelector
        WriteUInt16BigEndian(writer, 0); // rangeShift

        var offsets = new Dictionary<string, int>();
        var currentOffset = dataOffset;
        foreach (var (tag, data) in tables)
        {
            offsets[tag] = currentOffset;
            currentOffset += data.Length;
        }

        foreach (var (tag, data) in tables)
        {
            writer.Write(Encoding.ASCII.GetBytes(tag));
            WriteUInt32BigEndian(writer, 0); // checksum, niet gevalideerd door de parser
            WriteUInt32BigEndian(writer, (uint)offsets[tag]);
            WriteUInt32BigEndian(writer, (uint)data.Length);
        }

        foreach (var (_, data) in tables)
        {
            writer.Write(data);
        }

        writer.Flush();
        return stream.ToArray();
    }

    private static byte[] BuildNameTable(
        (ushort PlatformId, ushort EncodingId, ushort LanguageId, ushort NameId, string Text)[] records)
    {
        using var stringStream = new MemoryStream();
        var recordInfos = new List<(ushort PlatformId, ushort EncodingId, ushort LanguageId, ushort NameId, int Offset, int Length)>();

        foreach (var record in records)
        {
            var textBytes = Encoding.BigEndianUnicode.GetBytes(record.Text);
            recordInfos.Add((record.PlatformId, record.EncodingId, record.LanguageId, record.NameId, (int)stringStream.Position, textBytes.Length));
            stringStream.Write(textBytes);
        }

        var stringStorageOffset = 6 + (records.Length * 12);

        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);

        WriteUInt16BigEndian(writer, 0); // format
        WriteUInt16BigEndian(writer, (ushort)records.Length); // count
        WriteUInt16BigEndian(writer, (ushort)stringStorageOffset);

        foreach (var info in recordInfos)
        {
            WriteUInt16BigEndian(writer, info.PlatformId);
            WriteUInt16BigEndian(writer, info.EncodingId);
            WriteUInt16BigEndian(writer, info.LanguageId);
            WriteUInt16BigEndian(writer, info.NameId);
            WriteUInt16BigEndian(writer, (ushort)info.Length);
            WriteUInt16BigEndian(writer, (ushort)info.Offset);
        }

        writer.Write(stringStream.ToArray());
        writer.Flush();
        return stream.ToArray();
    }

    private static byte[] BuildOs2Table(int weight, int widthClass, bool italic)
    {
        // 64 bytes is genoeg om t/m fsSelection (offset 62, lengte 2) te dekken.
        var data = new byte[64];
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(4), (ushort)weight);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(6), (ushort)widthClass);
        var fsSelection = (ushort)(italic ? 0x0001 : 0x0000);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(62), fsSelection);
        return data;
    }

    private static void WriteUInt32BigEndian(BinaryWriter writer, uint value)
    {
        Span<byte> buffer = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(buffer, value);
        writer.Write(buffer);
    }

    private static void WriteUInt16BigEndian(BinaryWriter writer, ushort value)
    {
        Span<byte> buffer = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(buffer, value);
        writer.Write(buffer);
    }
}
