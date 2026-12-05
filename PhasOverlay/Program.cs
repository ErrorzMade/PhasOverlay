#if !PORTABLE
using Velopack;
#endif

namespace PhasOverlay
{
    public static class Program
    {
        [STAThread]
        public static void Main()
        {
#if !PORTABLE
            // First thing, before App: the installer and updater launch the exe with hook arguments and wait for it to exit.
            VelopackApp.Build()
                .OnRestarted(v => AppUpdater.JustUpdatedTo = v.ToString())
                .Run();

#endif
            var app = new App();
            app.InitializeComponent();
            app.Run();
        }
    }
}
