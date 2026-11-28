using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace GroupsOnTaskbar.Tests;

public sealed class ProjectStaticContractTests
{
    [Fact]
    public void App_project_is_unpackaged_self_contained_x64()
    {
        var document = LoadAppProject();
        var expectedProperties = new Dictionary<string, string>
        {
            ["OutputType"] = "WinExe",
            ["TargetFramework"] = "net10.0-windows10.0.26100.0",
            ["TargetPlatformMinVersion"] = "10.0.22000.0",
            ["RootNamespace"] = "GroupsOnTaskbar_App",
            ["ApplicationManifest"] = "app.manifest",
            ["Platforms"] = "x64",
            ["RuntimeIdentifier"] = "win-x64",
            ["UseWinUI"] = "true",
            ["WindowsPackageType"] = "None",
            ["WindowsAppSDKSelfContained"] = "true",
            ["SelfContained"] = "true",
            ["PublishSingleFile"] = "false",
            ["Nullable"] = "enable",
            ["ImplicitUsings"] = "enable"
        };

        foreach (var (name, expectedValue) in expectedProperties)
        {
            Assert.Equal(
                expectedValue,
                Assert.Single(document.Descendants(name)).Value.Trim(),
                ignoreCase: false);
        }

        Assert.Contains(
            "DISABLE_XAML_GENERATED_MAIN",
            Assert.Single(document.Descendants("DefineConstants")).Value,
            StringComparison.Ordinal);

        var propertyNames = document
            .Descendants()
            .Where(element => element.Parent?.Name.LocalName == "PropertyGroup")
            .Select(element => element.Name.LocalName)
            .ToHashSet(StringComparer.Ordinal);
        var removedPackageProperties = new[]
        {
            "EnableMsixTooling",
            "HasPackageAndPublishMenu",
            "HasPackageAndPublishMenuAddedByProject",
            "PublishProfile",
            "PublishReadyToRun",
            "PublishTrimmed",
            "GenerateAppxPackageOnBuild",
            "AppxPackageSigningEnabled",
            "PackageCertificateThumbprint"
        };
        Assert.DoesNotContain(
            propertyNames,
            propertyName => removedPackageProperties.Contains(
                propertyName,
                StringComparer.Ordinal));
        Assert.DoesNotContain(
            document.Descendants("ProjectCapability"),
            node => string.Equals(
                (string?)node.Attribute("Include"),
                "Msix",
                StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void App_project_uses_only_the_unpackaged_Windows_packages()
    {
        var document = LoadAppProject();
        var packageReferences = document
            .Descendants("PackageReference")
            .Select(element => (
                Name: (string?)element.Attribute("Include"),
                Version: (string?)element.Attribute("Version")))
            .OrderBy(reference => reference.Name, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(
            [
                ("Microsoft.Windows.SDK.BuildTools", "10.0.26100.7705"),
                ("Microsoft.WindowsAppSDK", "2.4.0")
            ],
            packageReferences);
        Assert.Contains(
            document.Descendants("ProjectReference"),
            element => string.Equals(
                (string?)element.Attribute("Include"),
                @"..\GroupsOnTaskbar.Core\GroupsOnTaskbar.Core.csproj",
                StringComparison.Ordinal));
    }

    [Fact]
    public void App_project_copies_its_assets_as_loose_content()
    {
        var document = LoadAppProject();
        var applicationIcon = Assert.Single(
                document.Descendants("ApplicationIcon"))
            .Value.Trim()
            .Replace('\\', '/');

        Assert.Equal("Assets/AppIcon.ico", applicationIcon);
        Assert.True(
            File.Exists(RepositoryPathLocator.Get(
                "src",
                "GroupsOnTaskbar.App",
                applicationIcon)),
            $"The configured application icon was not found: {applicationIcon}");

        var contentItems = document
            .Descendants("Content")
            .Select(element => (
                Element: element,
                Include: ((string?)element.Attribute("Include") ?? string.Empty)
                    .Replace('\\', '/')))
            .Where(item => item.Include.StartsWith(
                "Assets/",
                StringComparison.Ordinal))
            .ToArray();
        var expectedAssets = new[]
        {
            "Assets/AppIcon.ico",
            "Assets/LockScreenLogo.scale-200.png",
            "Assets/SplashScreen.scale-200.png",
            "Assets/Square150x150Logo.scale-200.png",
            "Assets/Square44x44Logo.scale-200.png",
            "Assets/Square44x44Logo.targetsize-24_altform-unplated.png",
            "Assets/Square44x44Logo.targetsize-48_altform-lightunplated.png",
            "Assets/StoreLogo.png",
            "Assets/Wide310x150Logo.scale-200.png"
        };

        Assert.All(
            expectedAssets,
            asset => Assert.Contains(
                contentItems,
                item => string.Equals(
                    item.Include,
                    asset,
                    StringComparison.Ordinal)));
        Assert.All(
            contentItems,
            item =>
            {
                Assert.Equal(
                    "PreserveNewest",
                    GetItemMetadata(
                        item.Element,
                        "CopyToOutputDirectory"));
                Assert.Equal(
                    "PreserveNewest",
                    GetItemMetadata(
                        item.Element,
                        "CopyToPublishDirectory"));
            });
    }

    [Fact]
    public void Removed_MSIX_artifacts_are_not_required()
    {
        Assert.False(File.Exists(RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.App",
            "Package.appxmanifest")));
        Assert.False(File.Exists(RepositoryPathLocator.Get(
            "scripts",
            "New-DevelopmentPackage.ps1")));
    }

    [Fact]
    public void App_uses_an_unpackaged_per_user_data_root()
    {
        var source = File.ReadAllText(RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.App",
            "App.xaml.cs"));

        Assert.DoesNotContain("ApplicationData.Current", source, StringComparison.Ordinal);
        Assert.DoesNotContain("Windows.Storage", source, StringComparison.Ordinal);
        Assert.Contains(
            "Environment.SpecialFolder.LocalApplicationData",
            source,
            StringComparison.Ordinal);
        Assert.Matches(
            @"Path\.Combine\s*\(\s*[^,]+,\s*""GroupsOnTaskbar""\s*\)",
            source);
        Assert.DoesNotContain(
            "Directory.CreateDirectory",
            source,
            StringComparison.Ordinal);
    }

    [Fact]
    public void Launch_settings_contain_only_the_unpackaged_Project_profile()
    {
        var contents = File.ReadAllText(RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.App",
            "Properties",
            "launchSettings.json"));
        using var document = JsonDocument.Parse(contents);
        var profile = Assert.Single(
            document.RootElement
                .GetProperty("profiles")
                .EnumerateObject());

        Assert.Equal("GroupsOnTaskbar.App (Unpackaged)", profile.Name);
        Assert.Equal(
            "Project",
            profile.Value.GetProperty("commandName").GetString());
        Assert.DoesNotContain("MsixPackage", contents, StringComparison.Ordinal);
    }

    [Fact]
    public void User_documentation_has_no_deleted_package_commands()
    {
        var paths = new[]
        {
            RepositoryPathLocator.Get("README.md"),
            RepositoryPathLocator.Get("docs", "manual-acceptance.md")
        };
        var removedReferences = new[]
        {
            "New-DevelopmentPackage",
            "Add-AppxPackage",
            "MsixPackage",
            "%LOCALAPPDATA%\\Packages\\GroupsOnTaskbar",
            "Developer Mode",
            "Import-Certificate",
            "MSIX"
        };

        foreach (var path in paths)
        {
            var contents = File.ReadAllText(path);
            foreach (var reference in removedReferences)
            {
                Assert.DoesNotContain(reference, contents, StringComparison.Ordinal);
            }

            Assert.Contains(
                "%LOCALAPPDATA%\\GroupsOnTaskbar",
                contents,
                StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Solution_maps_the_App_only_to_x64()
    {
        var solutionPath = RepositoryPathLocator.Get("GroupsOnTaskbar.sln");
        var lines = File.ReadAllLines(solutionPath);
        var projectLine = Assert.Single(
            lines,
            line => line.Contains(
                @"src\GroupsOnTaskbar.App\GroupsOnTaskbar.App.csproj",
                StringComparison.Ordinal));
        var match = Regex.Match(
            projectLine,
            @"Project\(""[^""]+""\)\s*=\s*""GroupsOnTaskbar\.App"",\s*""[^""]+"",\s*""\{(?<guid>[0-9A-Fa-f-]+)\}""",
            RegexOptions.CultureInvariant);
        Assert.True(match.Success, "The App project GUID was not found.");

        var projectPrefix = $"{{{match.Groups["guid"].Value}}}.";
        var appMappings = lines
            .Select(line => line.Trim())
            .Where(line => line.StartsWith(
                projectPrefix,
                StringComparison.Ordinal))
            .OrderBy(line => line, StringComparer.Ordinal)
            .ToArray();
        var expectedMappings = new[]
        {
            $"{{{match.Groups["guid"].Value}}}.Debug|x64.ActiveCfg = Debug|x64",
            $"{{{match.Groups["guid"].Value}}}.Debug|x64.Build.0 = Debug|x64",
            $"{{{match.Groups["guid"].Value}}}.Release|x64.ActiveCfg = Release|x64",
            $"{{{match.Groups["guid"].Value}}}.Release|x64.Build.0 = Release|x64"
        }.OrderBy(line => line, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(expectedMappings, appMappings);
    }

    [Fact]
    public void Solution_maps_the_Windows_tests_only_to_x64()
    {
        var lines = File.ReadAllLines(
            RepositoryPathLocator.Get("GroupsOnTaskbar.sln"));
        var projectLine = Assert.Single(
            lines,
            line => line.Contains(
                @"tests\GroupsOnTaskbar.Windows.Tests\GroupsOnTaskbar.Windows.Tests.csproj",
                StringComparison.Ordinal));
        var match = Regex.Match(
            projectLine,
            @"Project\(""[^""]+""\)\s*=\s*""GroupsOnTaskbar\.Windows\.Tests"",\s*""[^""]+"",\s*""\{(?<guid>[0-9A-Fa-f-]+)\}""",
            RegexOptions.CultureInvariant);
        Assert.True(match.Success, "The Windows test project GUID was not found.");

        var projectPrefix = $"{{{match.Groups["guid"].Value}}}.";
        var mappings = lines
            .Select(line => line.Trim())
            .Where(line => line.StartsWith(
                projectPrefix,
                StringComparison.Ordinal))
            .OrderBy(line => line, StringComparer.Ordinal)
            .ToArray();
        var expectedMappings = new[]
        {
            $"{{{match.Groups["guid"].Value}}}.Debug|x64.ActiveCfg = Debug|x64",
            $"{{{match.Groups["guid"].Value}}}.Debug|x64.Build.0 = Debug|x64",
            $"{{{match.Groups["guid"].Value}}}.Release|x64.ActiveCfg = Release|x64",
            $"{{{match.Groups["guid"].Value}}}.Release|x64.Build.0 = Release|x64"
        }.OrderBy(line => line, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(expectedMappings, mappings);
    }

    [Fact]
    public void App_manifest_preserves_Windows_compatibility_and_DPI_awareness()
    {
        var manifest = XDocument.Load(RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.App",
            "app.manifest"));
        XNamespace assembly = "urn:schemas-microsoft-com:asm.v1";
        XNamespace compatibility =
            "urn:schemas-microsoft-com:compatibility.v1";
        XNamespace windowsSettings =
            "http://schemas.microsoft.com/SMI/2016/WindowsSettings";

        Assert.Contains(
            manifest.Descendants(compatibility + "supportedOS"),
            element => string.Equals(
                (string?)element.Attribute("Id"),
                "{8e0f7a12-bfb3-4fe8-b9a5-48fd50a15a9a}",
                StringComparison.OrdinalIgnoreCase));
        Assert.Single(
            manifest.Descendants(assembly + "assemblyIdentity"),
            element => string.Equals(
                (string?)element.Attribute("name"),
                "Microsoft.Windows.Common-Controls",
                StringComparison.Ordinal)
                && string.Equals(
                    (string?)element.Attribute("version"),
                    "6.0.0.0",
                    StringComparison.Ordinal));
        Assert.Equal(
            "PerMonitorV2",
            Assert.Single(
                manifest.Descendants(windowsSettings + "dpiAwareness"))
                .Value.Trim());
    }

    [Fact]
    public void Unpackaged_documentation_and_launch_profile_are_consistent()
    {
        var readme = File.ReadAllText(
            RepositoryPathLocator.Get("README.md"));
        var acceptance = File.ReadAllText(
            RepositoryPathLocator.Get("docs", "manual-acceptance.md"));
        using var launchProfile = JsonDocument.Parse(
            File.ReadAllText(
                RepositoryPathLocator.Get(
                    "src",
                    "GroupsOnTaskbar.App",
                    "Properties",
                    "launchSettings.json")));
        var combinedDocumentation = readme + Environment.NewLine + acceptance;
        var requiredCommands = new[]
        {
            "dotnet restore GroupsOnTaskbar.sln",
            "dotnet build GroupsOnTaskbar.sln -c Release -p:Platform=x64",
            "dotnet test tests/GroupsOnTaskbar.Tests/GroupsOnTaskbar.Tests.csproj -c Release",
            "dotnet publish src/GroupsOnTaskbar.App/GroupsOnTaskbar.App.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -p:Platform=x64 -o artifacts/publish/win-x64",
            "artifacts\\publish\\win-x64\\GroupsOnTaskbar.App.exe",
            @"%LOCALAPPDATA%\GroupsOnTaskbar\settings-v1.json",
            @"%LOCALAPPDATA%\GroupsOnTaskbar\Logs\taskbar-groups.log",
            @"%LOCALAPPDATA%\GroupsOnTaskbar\Logs\taskbar-groups.previous.log"
        };

        Assert.All(
            requiredCommands,
            value => Assert.Contains(
                value,
                readme,
                StringComparison.Ordinal));
        Assert.All(
            requiredCommands,
            value => Assert.Contains(
                value,
                acceptance,
                StringComparison.Ordinal));

        Assert.All(
            [readme, acceptance],
            contents => Assert.DoesNotContain(
                contents
                    .Split(["\r\n", "\n"], StringSplitOptions.None)
                    .Select(line => line.Trim()),
                line => string.Equals(
                    line,
                    "dotnet build GroupsOnTaskbar.sln -c Release",
                    StringComparison.Ordinal)));

        var removedTerms = new[]
        {
            "MsixPackage",
            "New-DevelopmentPackage.ps1",
            "Add-AppxPackage",
            "TrustedPeople",
            "Developer Mode",
            "certificate"
        };
        Assert.All(
            removedTerms,
            value => Assert.DoesNotContain(
                value,
                combinedDocumentation,
                StringComparison.OrdinalIgnoreCase));

        Assert.Equal(
            ["GroupsOnTaskbar.App (Unpackaged)"],
            launchProfile
                .RootElement
                .GetProperty("profiles")
                .EnumerateObject()
                .Select(property => property.Name)
                .ToArray());
        Assert.Equal(
            "Project",
            launchProfile
                .RootElement
                .GetProperty("profiles")
                .GetProperty("GroupsOnTaskbar.App (Unpackaged)")
                .GetProperty("commandName")
                .GetString());
        Assert.DoesNotContain(
            File.ReadAllText(
                RepositoryPathLocator.Get(
                    "src",
                    "GroupsOnTaskbar.App",
                    "Properties",
                    "launchSettings.json")),
            "MsixPackage",
            StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Activation_uses_same_user_broker_without_AppLifecycle()
    {
        var activationPath = RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.App",
            "Activation");
        var removedFileName = "Activation" + "Coordinator.cs";
        Assert.False(File.Exists(Path.Combine(activationPath, removedFileName)));

        var productionSource = Directory
            .EnumerateFiles(
                RepositoryPathLocator.Get("src"),
                "*.cs",
                SearchOption.AllDirectories)
            .Select(File.ReadAllText)
            .ToArray();
        var forbiddenTerms = new[]
        {
            "Microsoft.Windows." + "AppLifecycle",
            "App" + "Instance",
            "RedirectActivation" + "ToAsync",
            "Activation" + "Coordinator"
        };

        Assert.All(
            productionSource,
            source => Assert.All(
                forbiddenTerms,
                term => Assert.DoesNotContain(
                    term,
                    source,
                    StringComparison.Ordinal)));
    }

    [Fact]
    public void Program_and_UI_route_activation_through_runtime_context()
    {
        var programSource = File.ReadAllText(RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.App",
            "Program.cs"));
        var appSource = File.ReadAllText(RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.App",
            "App.xaml.cs"));
        var runtimeSource = File.ReadAllText(RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.App",
            "Activation",
            "AppRuntimeContext.cs"));

        Assert.Contains(
            "AppRuntimeContext.DispatchAsync",
            programSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "AppRuntimeContext.SetActivationHandlerAsync",
            appSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "HandleBrokerActivationAsync",
            appSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "ConcurrentQueue<ActivationRequest>",
            runtimeSource,
            StringComparison.Ordinal);
        Assert.Contains(
            "MaxPendingActivations",
            runtimeSource,
            StringComparison.Ordinal);
    }

    private static XDocument LoadAppProject() =>
        XDocument.Load(RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.App",
            "GroupsOnTaskbar.App.csproj"));

    private static string? GetItemMetadata(XElement element, string name) =>
        (string?)element.Attribute(name)
        ?? element.Element(name)?.Value.Trim();
}
