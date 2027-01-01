using System;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Text;
using System.Windows.Forms;

namespace MissionPlannerLinux
{
    // Mission Planner for Linux on .NET. The pages are MissionPlannerLib's, and this is their window.
    static class Program
    {
        // What .NET has to be told before the pages use it.
        internal static void Prepare()
        {
            // It has the character sets of Windows. The page Help is written in one, and drawings and maps of others
            // can be.
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            // A system that builds nothing has its libraries under their versions' names alone.
            AssemblyLoadContext.Default.ResolvingUnmanagedDll += (assembly, name) =>
                name == "sqlite3" ? NativeLibrary.Load("libsqlite3.so.0") : IntPtr.Zero;
        }

        internal static int Main(string[] args)
        {
            Prepare();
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
