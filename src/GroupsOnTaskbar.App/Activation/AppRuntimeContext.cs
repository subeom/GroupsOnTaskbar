using GroupsOnTaskbar.Core.Activation;

namespace GroupsOnTaskbar.App.Activation;

public static class AppRuntimeContext
{
    public static CommandLineOptions Options { get; set; } =
        CommandLineOptions.Parse([]);
}
