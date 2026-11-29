using System.Security.Cryptography;
using System.Xml.Linq;

namespace GroupsOnTaskbar.Tests;

public sealed class PackageAssetTests
{
    [Fact]
    public void AppProject_EmbedsApplicationIconIntoWinExe()
    {
        var projectPath = Path.Combine(AppProjectPath, "GroupsOnTaskbar.App.csproj");
        var project = XDocument.Load(projectPath);

        var applicationIcon = project
            .Descendants()
            .Single(element => element.Name.LocalName == "ApplicationIcon")
            .Value;

        Assert.Equal(@"Assets\AppIcon.ico", applicationIcon);
    }

    [Fact]
    public void AppProject_DisablesTrimmingForWinRtProjectionMetadata()
    {
        var projectPath = Path.Combine(AppProjectPath, "GroupsOnTaskbar.App.csproj");
        var project = XDocument.Load(projectPath);
        var publishTrimmed = project
            .Descendants()
            .Where(element => element.Name.LocalName == "PublishTrimmed")
            .ToArray();

        Assert.NotEmpty(publishTrimmed);
        Assert.All(
            publishTrimmed,
            element => Assert.False(bool.Parse(element.Value)));
    }

    [Fact]
    public void ApplicationIcon_ContainsTheExpectedMultiSizeFrames()
    {
        var iconPath = Path.Combine(AppAssetsPath, "AppIcon.ico");
        var iconBytes = File.ReadAllBytes(iconPath);

        Assert.True(iconBytes.Length > 80_000, "The branded multi-size app icon should not regress to the template icon.");
        Assert.Equal(0, BitConverter.ToUInt16(iconBytes, 0));
        Assert.Equal(1, BitConverter.ToUInt16(iconBytes, 2));
        Assert.Equal(7, BitConverter.ToUInt16(iconBytes, 4));
    }

    [Theory]
    [InlineData("AppIcon.ico", "D23EAE2A6EC72FB35507084167DC26E8FFDA4F8737F84DDE43DE41C46F5C5464")]
    [InlineData("StoreLogo.png", "7E2B2359DAED775AE33982C2E2B12F8E1C553CFC7BD12FB627211329381015A2")]
    [InlineData("Square44x44Logo.scale-200.png", "FBC2618DD459EC67CA7141C0ABB92CA7E118F87A0E6FFC9D8335DD9E99594257")]
    public void BrandedPackageArtwork_HasApprovedSourceContent(string fileName, string expectedHash)
    {
        var hash = SHA256.HashData(File.ReadAllBytes(Path.Combine(AppAssetsPath, fileName)));

        Assert.Equal(expectedHash, Convert.ToHexString(hash));
    }

    [Theory]
    [InlineData("StoreLogo.png", 2_500)]
    [InlineData("Square44x44Logo.scale-200.png", 7_000)]
    [InlineData("Square150x150Logo.scale-200.png", 50_000)]
    [InlineData("Wide310x150Logo.scale-200.png", 35_000)]
    [InlineData("SplashScreen.scale-200.png", 90_000)]
    public void BrandedPackageArtwork_IsNotTheTemplatePlaceholder(string fileName, long minimumBytes)
    {
        var assetPath = Path.Combine(AppAssetsPath, fileName);

        Assert.True(File.Exists(assetPath), $"Missing package artwork: {fileName}");
        Assert.True(new FileInfo(assetPath).Length >= minimumBytes, $"{fileName} is unexpectedly small.");
    }

    [Fact]
    public void PackageManifest_ReferencesAvailableVisualAssets()
    {
        var manifestPath = Path.Combine(AppProjectPath, "Package.appxmanifest");
        var manifest = XDocument.Load(manifestPath);
        var referencedAssetPaths = manifest
            .Descendants()
            .Attributes()
            .Where(attribute =>
                attribute.Name.LocalName == "Logo"
                || attribute.Name.LocalName.EndsWith("Logo", StringComparison.Ordinal)
                || attribute.Name.LocalName == "Image")
            .Select(attribute => attribute.Value)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        Assert.NotEmpty(referencedAssetPaths);

        foreach (var reference in referencedAssetPaths)
        {
            var assetPath = Path.Combine(AppProjectPath, reference.Replace('\\', Path.DirectorySeparatorChar));
            if (File.Exists(assetPath))
            {
                continue;
            }

            var directory = Path.GetDirectoryName(assetPath)!;
            var baseName = Path.GetFileNameWithoutExtension(assetPath);
            Assert.True(
                Directory.GetFiles(directory, $"{baseName}.*.png").Length > 0,
                $"The manifest asset '{reference}' has no source or scale-qualified file.");
        }
    }

    private static string RepositoryRoot
    {
        get
        {
            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            while (directory is not null)
            {
                if (File.Exists(Path.Combine(directory.FullName, "GroupsOnTaskbar.sln")))
                {
                    return directory.FullName;
                }

                directory = directory.Parent;
            }

            throw new DirectoryNotFoundException("Could not locate the repository root.");
        }
    }

    private static string AppProjectPath =>
        Path.Combine(RepositoryRoot, "src", "GroupsOnTaskbar.App");

    private static string AppAssetsPath =>
        Path.Combine(AppProjectPath, "Assets");
}
