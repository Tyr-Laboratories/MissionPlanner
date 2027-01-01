using System;
using System.Collections;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using MissionPlanner;

namespace MissionPlannerLinux
{
    // Mission Planner, as the window's thread sees it. Its forms belong to a thread of their own.
    static class Planner
    {
        // As the main form says itself. Its pages do not find back from less. A smaller window shows a part of it.
        public static readonly Size Smallest = new Size(640, 450);

        public static Form[] Forms()
        {
            lock (((ICollection) Application.OpenForms).SyncRoot)
                return Application.OpenForms.Cast<Form>().ToArray();
        }

        static Control ear;

        // Starts it, and returns when it hears what is posted.
        public static Thread Start(string[] args)
        {
            using (var hears = new ManualResetEventSlim())
            {
                var thread = new Thread(() =>
                {
                    // what is posted to a form is lost when the form closes
                    ear = new Control();
                    ear.CreateControl();
                    hears.Set();
                    MissionPlanner.Program.Main(args);
                }) { IsBackground = true, Name = "Main" };
                thread.Start();
                hears.Wait();
                return thread;
            }
        }

        // Runs it on Mission Planner's thread, when that gets to it. The window's thread never waits for it.
        public static void Post(Action action) => ear.BeginInvoke(action);

        // The window is the screen that the forms know.
        public static void SetScreen(Size window) =>
            Screen.PrimaryScreen.Bounds = Screen.PrimaryScreen.WorkingArea = new Rectangle(0, 0,
                Math.Max(window.Width, Smallest.Width), Math.Max(window.Height, Smallest.Height));

        // The main form is as large as the screen. Maximized, its own frame lies outside.
        public static void Fill() => Post(() =>
        {
            var size = Screen.PrimaryScreen.Bounds.Size;
            foreach (var form in Forms().Where(form => form.WindowState == FormWindowState.Maximized))
                XplatUI.driver.SetWindowPos(form.Handle, 0, 0, size.Width, size.Height);
        });

        public static void Maximize()
        {
            if (MainV2.instance is { Visible: true, WindowState: not FormWindowState.Maximized })
                Post(() => MainV2.instance.WindowState = FormWindowState.Maximized);
        }

        // True in the main form's own loop. It does not run while that form loads, which must not be closed then,
        // and it runs also when the loading has failed. A dialog has a loop of its own.
        static bool IsInMainLoop => Application.MessageLoop && Application.MWFThread.Current.Context?.MainForm is MainV2;

        // As the button of its frame. It is of no use while a dialog is open, as on Windows.
        public static void Close() => Post(CloseMain);

        static bool closing;

        // The main form handles messages while it closes. A second close in there would take its end from it.
        static void CloseMain()
        {
            if (!IsInMainLoop || closing)
                return;
            closing = true;
            try
            {
                MainV2.instance.Close();
            }
            finally
            {
                // a page can have said no
                closing = false;
            }
        }

        // For a system that shuts down, with nobody there to answer: what is asked stays unanswered. A page can
        // ask as it closes too, so this is called again and again until the end.
        public static void End() => Post(() =>
        {
            if (Forms().LastOrDefault(form => form.Modal) is { } dialog)
                dialog.Close();
            else
                CloseMain();
        });
    }
}
