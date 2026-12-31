using System;
using System.Collections;
using System.Linq;
using System.Reflection;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// Under Mono on Linux, each page or box that closes leaves the records of all windows inside it behind for good.
    /// Mono waits for the X server's word that a window is gone, and drops that word where the window's parent is gone
    /// too (XplatUIX11.GetMessage in Mono 6.8). This takes out the records of the windows that are gone.
    /// </summary>
    public static class ClosedWindows
    {
        const BindingFlags Inside = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

        static readonly Type Record = Type.GetType("System.Windows.Forms.Hwnd, System.Windows.Forms");

        static readonly Hashtable All =
            Record?.GetField("windows", BindingFlags.Static | BindingFlags.NonPublic)?.GetValue(null) as Hashtable;

        static readonly FieldInfo Gone = Record?.GetField("zombie", Inside);
        static readonly FieldInfo ToPaint = Record?.GetField("expose_pending", Inside);
        static readonly FieldInfo ToPaintFrame = Record?.GetField("nc_expose_pending", Inside);
        static readonly MethodInfo Dispose = Record?.GetMethod("Dispose", Inside, null, Type.EmptyTypes, null);

        /// <summary>
        /// For the windows' own thread, some time after they closed: what was still on its way to them has then come.
        /// One that Mono still means to paint stays until Mono has taken it out of its queue.
        /// </summary>
        public static void Forget()
        {
            if (All == null || Gone == null || ToPaint == null || ToPaintFrame == null || Dispose == null)
                return;

            object[] gone;
            lock (All)
                gone = All.Values.Cast<object>().Distinct().Where(record =>
                    (bool) Gone.GetValue(record) && !(bool) ToPaint.GetValue(record) &&
                    !(bool) ToPaintFrame.GetValue(record)).ToArray();
            foreach (var record in gone)
                Dispose.Invoke(record, null);
        }
    }
}
