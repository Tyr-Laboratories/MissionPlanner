using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace MissionPlannerLinux
{
    // Mission Planner for Linux on .NET. The pages are MissionPlannerLib's, and this is their window.
    static class Program
    {
        internal static int Main(string[] args)
        {
            using (var window = new Window("Mission Planner"))
            {
                Hwnd.Gpu = window.Chip;
                XplatUIMine.PaintAsked = window.Wake;
                new DesktopClipboard(window).Serve();
                // .NET ends a program at once that does not take this signal
                using (PosixSignalRegistration.Create(PosixSignal.SIGTERM, signal =>
                       {
                           signal.Cancel = true;
                           window.Ends = true;
                           window.Wake();
                       }))
                {
                    window.Run(Planner.Start(args));
                }
            }

            return 0;
        }
    }
}
