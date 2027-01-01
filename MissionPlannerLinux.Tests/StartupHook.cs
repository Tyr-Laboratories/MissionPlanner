using System;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using GMap.NET;
using MissionPlanner;
using MissionPlanner.Controls;
using MissionPlanner.Controls.BackstageView;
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
