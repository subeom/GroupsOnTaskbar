using GroupsOnTaskbar.Core.Activation;

namespace GroupsOnTaskbar.Tests;

public sealed class CommandLineOptionsTests
{
    [Fact]
    public void No_arguments_means_manager_mode()
    {
        var result = CommandLineOptions.Parse([]);

        Assert.True(result.IsValid);
        Assert.Equal(ApplicationMode.Manager, result.Mode);
        Assert.Null(result.GroupId);
        Assert.Null(result.Error);
    }

    [Fact]
    public void Explicit_manager_mode_is_supported()
    {
        var result = CommandLineOptions.Parse(["--manager"]);

        Assert.True(result.IsValid);
        Assert.Equal(ApplicationMode.Manager, result.Mode);
        Assert.Null(result.GroupId);
        Assert.Null(result.Error);
    }

    [Fact]
    public void Group_mode_requires_exact_guid()
    {
        var id = Guid.NewGuid();

        var result = CommandLineOptions.Parse(["--group", id.ToString("D")]);

        Assert.True(result.IsValid);
        Assert.Equal(ApplicationMode.EntryHost, result.Mode);
        Assert.Equal(id, result.GroupId);
        Assert.Null(result.Error);
    }

    [Theory]
    [InlineData("--group")]
    [InlineData("--group", "not-a-guid")]
    [InlineData("--group", "0f8fad5bd9cb469fa16570867728950e")]
    [InlineData("--group", "{0f8fad5b-d9cb-469f-a165-70867728950e}")]
    [InlineData("--group", "00000000-0000-0000-0000-000000000000")]
    [InlineData("--unknown")]
    [InlineData("--GROUP")]
    [InlineData(
        "--GROUP",
        "0f8fad5b-d9cb-469f-a165-70867728950e")]
    [InlineData("--Manager")]
    [InlineData("--manager", "extra")]
    [InlineData(
        "--group",
        "0f8fad5b-d9cb-469f-a165-70867728950e",
        "extra")]
    public void Invalid_mode_is_typed(params string[] arguments)
    {
        var result = CommandLineOptions.Parse(arguments);

        Assert.False(result.IsValid);
        Assert.False(string.IsNullOrWhiteSpace(result.Error));
        Assert.Equal(ApplicationMode.Manager, result.Mode);
        Assert.Null(result.GroupId);
    }

    [Fact]
    public void Parse_null_arguments_throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(
            () => CommandLineOptions.Parse(null!));

        Assert.Equal("arguments", exception.ParamName);
    }

    [Fact]
    public void Program_orders_claim_and_broker_before_WinUI_initialization()
    {
        var source = File.ReadAllText(RepositoryPathLocator.Get(
            "src",
            "GroupsOnTaskbar.App",
            "Program.cs"));
        var parse = source.IndexOf(
            "CommandLineOptions.Parse",
            StringComparison.Ordinal);
        var setAumid = source.IndexOf(
            "NativeMethods.SetCurrentProcessExplicitAppUserModelId",
            StringComparison.Ordinal);
        var claim = source.IndexOf(
            "SingleInstanceClaim.TryAcquireAsync",
            StringComparison.Ordinal);
        var redirect = source.IndexOf(
            "NamedPipeActivationBroker.SendAsync",
            StringComparison.Ordinal);
        var startBroker = source.IndexOf(
            "broker.StartAsync",
            StringComparison.Ordinal);
        var initializeCom = source.IndexOf(
            "WinRT.ComWrappersSupport.InitializeComWrappers",
            StringComparison.Ordinal);
        var startXaml = source.IndexOf(
            "XamlGeneratedProgram.XamlGeneratedMain",
            StringComparison.Ordinal);

        Assert.True(parse >= 0);
        Assert.True(setAumid > parse);
        Assert.True(claim > setAumid);
        Assert.True(redirect > claim);
        Assert.True(startBroker > claim);
        Assert.True(initializeCom > startBroker);
        Assert.True(startXaml > setAumid);
    }
}
