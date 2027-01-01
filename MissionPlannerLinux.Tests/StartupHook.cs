using System;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using GMap.NET;
using MissionPlanner;
using MissionPlanner.Controls;
using MissionPlanner.Controls.BackstageView;
using MissionPlanner.GCSViews.ConfigurationView;
using MissionPlanner.Utilities;
using MissionPlannerLinux;

// .NET calls this in a program that has DOTNET_STARTUP_HOOKS set, before its Main. It brings Mission Planner into
// the state that a test wants, which the test names in STATE, and then writes "ready". See EndTests.
internal class StartupHook
{
    public static void Initialize()
    {
        var state = Environment.GetEnvironmentVariable("STATE");
        Environment.SetEnvironmentVariable("DOTNET_STARTUP_HOOKS", null);
        GMaps.Instance.Mode = AccessMode.CacheOnly;
        new Thread(() => Prepare(state)) { IsBackground = true }.Start();
    }

    static void Prepare(string state)
    {
        if (state == "start" || state == "failed")
        {
            // the main form shows its first page as it loads, and here a question comes up then, or a fault
            var asked = false;
            MainSwitcher.ApplyTheme += page =>
            {
                if (asked)
                    return;
                asked = true;
                Settings.Instance["EndTests"] = state;
                Console.WriteLine("visible " + MainV2.instance.Visible);
                if (state == "failed")
                {
                    Console.WriteLine("ready");
                    throw new InvalidOperationException("as the test wants");
                }

                Console.WriteLine("answer " + CustomMessageBox.Show("Go on?", "Start", CustomMessageBox.MessageBoxButtons.YesNo));
                // some of what it loads handles messages meanwhile
                for (var i = 0; i < 20; i++, Thread.Sleep(10))
                    Application.DoEvents();
            };
            while (state == "start" && Dialog() == null)
                Thread.Sleep(20);
            if (state == "start")
                Console.WriteLine("ready");
            return;
        }

        while (!(MainV2.instance is { Visible: true, IsHandleCreated: true } && MainV2.View?.current != null))
            Thread.Sleep(50);
        void Do(Action action)
        {
            var done = MainV2.instance.BeginInvoke(action);
            // a page can open a dialog and wait for it
            while (!done.AsyncWaitHandle.WaitOne(50))
                MainV2.instance.BeginInvoke((Action) (() => Dialog()?.Close()));
            MainV2.instance.EndInvoke(done);
        }

        Thread.Sleep(1000);
        Do(() => Settings.Instance["EndTests"] = state);
        switch (state)
        {
            case "plain":
                Do(() => MainV2.View.ShowScreen("SWConfig"));
                Do(() =>
                {
                    var pages = Find(MainV2.View.current.Control);
                    pages.ActivatePage(pages.Pages.OfType<BackstageViewPage>().First(page => page.Page is ConfigPlanner));
                });
                Do(() =>
                {
                    var box = (CheckBox) MainV2.instance.Controls.Find("CHK_hudshow", true).First();
                    box.Checked = false;
                    Console.WriteLine("hudshow " + box.Checked);
                });
                break;
            case "box":
                // a question is open
                MainV2.instance.BeginInvoke((Action) (() => Console.WriteLine("answer " +
                    CustomMessageBox.Show("Reboot?", "Reboot", CustomMessageBox.MessageBoxButtons.YesNo))));
                while (Dialog() == null)
                    Thread.Sleep(50);
                break;
            case "page":
                Do(() =>
                {
                    MainV2.View.AddScreen(new MainSwitcher.Screen("Asks", new Asks(), true));
                    MainV2.View.ShowScreen("Asks");
                });
                break;
            case "pages":
                foreach (var name in new[] { "FlightPlanner", "HWConfig", "SWConfig", "Simulation", "Help", "FlightData" })
                {
                    Do(() => MainV2.View.ShowScreen(name));
                    Thread.Sleep(300);
                    BackstageView pages = null;
                    Do(() => pages = Find(MainV2.View.current.Control));
                    foreach (var page in pages?.Pages.OfType<BackstageViewPage>().ToArray() ?? new BackstageViewPage[0])
                    {
                        Do(() => pages.ActivatePage(page));
                        Thread.Sleep(100);
                    }
                }

                break;
        }

        Console.WriteLine("ready");
    }

    static Form Dialog() => Planner.Forms().LastOrDefault(form => form.Modal);

    static BackstageView Find(Control control) => control as BackstageView ??
        control.Controls.Cast<Control>().Select(Find).FirstOrDefault(found => found != null);

    // A page that asks as it closes, as ConfigHWCompass2 does after a change.
    sealed class Asks : MyUserControl, IDeactivate
    {
        public void Deactivate() => Console.WriteLine("answer " +
            CustomMessageBox.Show("Reboot required, reboot now?", "Reboot", CustomMessageBox.MessageBoxButtons.YesNo));
    }
}
