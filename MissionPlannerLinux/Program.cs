using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace MissionPlannerLinux
{
    // Mission Planner for Linux on .NET. The pages are MissionPlannerLib's, and this is their window.
    static class Program
    {
        internal static int Main(string[] args)
        {
            // .NET has the character sets of Windows, and knows them only when it is told. The page Help is written in
            // one, and drawings and maps of others can be.
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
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
