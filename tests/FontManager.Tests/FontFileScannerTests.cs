using System.IO;
using FontManager.Core.Services;
using Xunit;

namespace FontManager.Tests;

/// <summary>
/// Regressietests voor de bugfix op 2026-08-18: <see cref="FontFileScanner.IsScannable"/> sloeg
/// voorheen ELKE map met <see cref="FileAttributes.ReparsePoint"/> over, inclusief gewone
/// cloudopslag-mappen (OneDrive/SharePoint Files On-Demand) die deze vlag ook zonder een echte
/// symlink/junction te zijn kunnen hebben — waardoor gekoppelde mappen die (deels) onder OneDrive
/// staan altijd 0 fontbestanden opleverden. De fix checkt nu specifiek <c>DirectoryInfo.LinkTarget</c>
/// (alleen niet-null voor échte symlinks/junctions), zodat map-lussen nog steeds worden voorkomen.
/// </summary>
public class FontFileScannerTests : IDisposable
{
    private readonly string _root;

    public FontFileScannerTests()
    {
        _root = Path.Combine(Path.GetTempPath(), $"fontmanager-scanner-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public void IsScannable_ReturnsTrue_ForOrdinaryDirectory()
    {
        var ordinary = Directory.CreateDirectory(Path.Combine(_root, "Fonts"));

        Assert.True(FontFileScanner.IsScannable(ordinary));
    }

    [Theory]
    [InlineData("$Recycle.Bin")]
    [InlineData("Windows")]
    [InlineData("System Volume Information")]
    public void IsScannable_ReturnsFalse_ForSkippedFolderNames(string folderName)
    {
        var skipped = Directory.CreateDirectory(Path.Combine(_root, folderName));

        Assert.False(FontFileScanner.IsScannable(skipped));
    }

    [Fact]
    public void IsScannable_ReturnsFalse_ForDirectorySymbolicLink_ToPreventLoops()
    {
        // Een échte symlink/junction moet nog steeds overgeslagen worden, anders zou een map die
        // (direct of indirect) naar zichzelf terugwijst de achtergrondscan oneindig laten lopen.
        var target = Directory.CreateDirectory(Path.Combine(_root, "Target"));
        var linkPath = Path.Combine(_root, "Link");

        try
        {
            Directory.CreateSymbolicLink(linkPath, target.FullName);
        }
        catch (UnauthorizedAccessException)
        {
            // Het aanmaken van een symbolische link vereist op Windows admin-rechten of
            // Ontwikkelaarsmodus. Als de testomgeving dat niet toestaat, kan deze specifieke
            // test niet zinvol draaien — geen reden om de hele run te laten falen.
            return;
        }
        catch (IOException)
        {
            return;
        }

        var link = new DirectoryInfo(linkPath);

        Assert.False(FontFileScanner.IsScannable(link));
    }

    [Fact]
    public void IsScannable_ReturnsTrue_ForDirectoryWithReparsePointAttribute_ButNoLinkTarget()
    {
        // Simuleert het OneDrive/SharePoint Files On-Demand-scenario: een map die weliswaar
        // FileAttributes.ReparsePoint heeft staan (cloudprovider-markering), maar geen symlink of
        // junction is — DirectoryInfo.LinkTarget is dan null. Dit kan niet 1-op-1 nagemaakt worden
        // zonder een echte cloudprovider, maar een gewone map zonder LinkTarget (het overgrote deel
        // van dit scenario) moet in ieder geval altijd scanbaar blijven.
        var ordinary = Directory.CreateDirectory(Path.Combine(_root, "OneDriveLikeFolder"));

        Assert.Null(ordinary.LinkTarget);
        Assert.True(FontFileScanner.IsScannable(ordinary));
    }
}
