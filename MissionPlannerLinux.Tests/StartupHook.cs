using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using GMap.NET;
using MissionPlanner;
using MissionPlanner.Comms;
using MissionPlanner.Controls;
using MissionPlanner.Controls.BackstageView;
using MissionPlanner.GCSViews;
using MissionPlanner.GCSViews.ConfigurationView;
using MissionPlanner.Plugin;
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
            for (; state == "failed" && !asked; Thread.Sleep(20))
                Answer();
            while (state == "start" && Dialog() == null)
                Thread.Sleep(20);
            if (state == "start")
                Console.WriteLine("ready");
            return;
        }

        while (!(MainV2.instance is { Visible: true, IsHandleCreated: true } && MainV2.View?.current != null))
        {
            Answer();
            Thread.Sleep(50);
        }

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
            case "done":
                // the work of a box ends a second after this is ready, and the program is told to end just then
                var report = new ProgressReporterDialogue();
                report.DoWork += sender => Thread.Sleep(1000);
                var cancel = report.Controls.Find("btnCancel", true).First();
                cancel.VisibleChanged += (sender, e) =>
                {
                    if (!cancel.Visible)
                        System.Diagnostics.Process.Start("kill", "-TERM " + Environment.ProcessId);
                };
                MainV2.instance.BeginInvoke((Action) (() => report.RunBackgroundOperationAsync()));
                break;
            case "page":
                Do(() =>
                {
                    MainV2.View.AddScreen(new MainSwitcher.Screen("Asks", new Asks(), true));
                    MainV2.View.ShowScreen("Asks");
                });
                break;
            case "clock":
                // the aircraft banks and flies on, before and after the clock is set back. Its last packet comes before.
                MainV2.comPort.BaseStream = new CommsInjection();
                MainV2.comPort.MAV.packetsnotlost = 100;
                MainV2.comPort.MAV.lastvalidpacket = DateTime.UtcNow;
                var lost = System.Diagnostics.Stopwatch.StartNew();
                var clock = Environment.GetEnvironmentVariable("FAKETIME_TIMESTAMP_FILE");
                foreach (var (time, roll) in new[] { ("+0", 10), ("-1h", 20) })
                {
                    System.IO.File.WriteAllText(clock, time);
                    var waits = System.Diagnostics.Stopwatch.StartNew();
                    var place = 47 + roll / 100.0;
                    do
                    {
                        Thread.Sleep(100);
                        var at = MainV2.comPort.MAV.cs;
                        (at.roll, at.lat, at.lng) = (roll, place, 8);
                    // the map's turn in the page's loop leaves its place there
                    } while (waits.ElapsedMilliseconds < 2000 || waits.ElapsedMilliseconds < 15000 &&
                             (FlightData.myhud.roll != roll || adsb.CurrentPosition.Lat != place || !Painted()));

                    Console.WriteLine($"at {DateTime.Now:HH} h roll {FlightData.myhud.roll} lat {adsb.CurrentPosition.Lat} painted {Painted()}");
                }

                MainV2.comPort.MAV.cs.armed = true;
                SpinWait.SpinUntil(() => MainV2.comPort.MAV.cs.messageHigh.StartsWith("WARNING No Data") && MainV2.comPort.MAV.cs.linkqualitygcs == 0, 20000);
                Console.WriteLine($"after {lost.Elapsed.TotalSeconds:0} s link {MainV2.comPort.MAV.cs.linkqualitygcs}% {MainV2.comPort.MAV.cs.messageHigh}");
                break;
            case "pages":
            case "ground":
                // but for the box that says that it connects
                Console.WriteLine("open at the start: " + string.Join(", ", Planner.Forms().Where(form => !(form is ProgressReporterDialogue))
                    .Select(form => form.GetType().Name)));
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
            case "plugins":
                Do(() =>
                {
                    foreach (var plugin in PluginLoader.Plugins)
                        Console.WriteLine("plugin " + plugin.Assembly.GetName().Name);
                    MainV2.View.ShowScreen("FlightPlanner");
                    FlightPlanner.instance.redrawPolygonSurvey(new List<PointLatLngAlt>
                        { new PointLatLngAlt(47.50, 8.50), new PointLatLngAlt(47.50, 8.51), new PointLatLngAlt(47.51, 8.51), new PointLatLngAlt(47.51, 8.50) });
                });
                foreach (var name in new[] { "SimpleGrid", "Survey (Gridv2)", "Face Map", "Make Terrain DAT", "Obtain From Module" })
                    Open(name, FlightPlanner.instance.contextMenuStrip1);
                Do(() => MainV2.View.ShowScreen("FlightData"));
                if (SpinWait.SpinUntil(() => Has(FlightData.instance.contextMenuStripMap, "a user's item"), 20000))
                    Console.WriteLine("users item");
                Open("Stats", FlightData.instance.contextMenuStripMap);
                Do(() =>
                {
                    // its tab is shown from the second start on
                    var tab = FlightData.instance.TabListOriginal.First(page => page.Name == "tabDroneID");
                    FlightData.instance.tabControlactions.TabPages.Add(tab);
                    FlightData.instance.tabControlactions.SelectedTab = tab;
                    Console.WriteLine("opened by Drone ID: " + tab.Controls.Cast<Control>().Single(page => page.Visible).GetType().Name);
                });
                Thread.Sleep(1000);
                Picture("Drone ID");
                break;
        }

        Console.WriteLine("ready");
    }

    // The HUD has been painted in the last second of the clock.
    static bool Painted() => Math.Abs((DateTime.Now - (DateTime) typeof(HUD).GetField("starttime",
        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(FlightData.myhud)).TotalSeconds) < 1;

    // Clicks on the menu's item with this text, and closes the window that it opens.
    static void Open(string text, ToolStrip menu)
    {
        MainV2.instance.BeginInvoke((Action) (() =>
        {
            try
            {
                Items(menu.Items).First(item => item.Text == text).PerformClick();
            }
            catch (Exception e)
            {
                Console.WriteLine(text + ": " + e);
            }
        }));
        if (!SpinWait.SpinUntil(() => Dialog() is { Visible: true }, 5000))
        {
            Console.WriteLine("nothing opened by " + text);
            return;
        }

        Thread.Sleep(1500);
        Picture(text);
        for (Form dialog; (dialog = Dialog()) != null; Thread.Sleep(100))
            MainV2.instance.Invoke((Action) (() =>
            {
                Console.WriteLine("opened by " + text + ": " + dialog.Text);
                dialog.Close();
            }));
    }

    static bool Has(ToolStrip menu, string text)
    {
        var has = false;
        MainV2.instance.Invoke((Action) (() => has = Items(menu.Items).Any(item => item.Text == text)));
        return has;
    }

    static IEnumerable<ToolStripItem> Items(ToolStripItemCollection items) => items.Cast<ToolStripItem>()
        .SelectMany(item => item is ToolStripMenuItem menu ? Items(menu.DropDownItems).Prepend(item) : new[] { item });

    static void Picture(string name) => System.Diagnostics.Process.Start("import", new[]
        { "-window", "root", Environment.GetEnvironmentVariable("PICTURES") + "/plugin " + name + ".png" }).WaitForExit();

    // The plugin for Drone ID tells a new user something as it loads. No other question is expected then.
    static void Answer()
    {
        if (Dialog() is { IsHandleCreated: true } dialog && dialog.Controls.Cast<Control>().Any(c => c.Text.Contains("Drone ID")))
            dialog.BeginInvoke((Action) dialog.Close);
    }

    static Form Dialog() => Planner.Forms().LastOrDefault(form => form.Modal);

    internal static BackstageView Find(Control control) => control as BackstageView ??
        control.Controls.Cast<Control>().Select(Find).FirstOrDefault(found => found != null);

    // A page that asks as it closes, as ConfigHWCompass2 does after a change.
    sealed class Asks : MyUserControl, IDeactivate
    {
        public void Deactivate() => Console.WriteLine("answer " +
            CustomMessageBox.Show("Reboot required, reboot now?", "Reboot", CustomMessageBox.MessageBoxButtons.YesNo));
    }
}
