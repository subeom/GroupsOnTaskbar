using GroupsOnTaskbar.App.Activation;

namespace GroupsOnTaskbar_App;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        try
        {
            if (ActivationCoordinator.RedirectToMainInstance())
            {
                return;
            }

            WinRT.ComWrappersSupport.InitializeComWrappers();
            XamlGeneratedProgram.XamlGeneratedMain();
        }
        finally
        {
            ActivationCoordinator.Shutdown();
        }
    }
}
