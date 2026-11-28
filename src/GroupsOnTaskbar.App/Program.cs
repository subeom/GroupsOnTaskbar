using GroupsOnTaskbar.App.Activation;
using GroupsOnTaskbar.App.Interop;
using GroupsOnTaskbar.Core.Activation;

namespace GroupsOnTaskbar_App;

internal static class Program
{
    [STAThread]
    private static int Main(string[] arguments)
    {
        var options = CommandLineOptions.Parse(arguments);
        if (!options.IsValid)
        {
            return 87;
        }

        AppRuntimeContext.Options = options;
        var appUserModelId = options.Mode == ApplicationMode.EntryHost
            ? GroupAumid.For(options.GroupId!.Value)
            : GroupAumid.Manager;
        NativeMethods.SetCurrentProcessExplicitAppUserModelId(appUserModelId);

        WinRT.ComWrappersSupport.InitializeComWrappers();

        if (ActivationCoordinator.RedirectToMainInstance())
        {
            return 0;
        }

        XamlGeneratedProgram.XamlGeneratedMain();
        return 0;
    }
}
