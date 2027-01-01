using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using GMap.NET;
using GMap.NET.MapProviders;
using GMap.NET.WindowsForms;
using MissionPlanner.Controls;
using MissionPlanner.Maps;
using MissionPlanner.Utilities;

namespace MissionPlanner.GCSViews
{
    /// <summary>
    /// The choice between the online maps, which are the dropdown's, and the maps on the user's drives, and
    /// Prefetch to a drive. With no setting for the drives there is no choice, and the page is as it was.
    /// </summary>
    public partial class FlightPlanner
    {
        const string OfflineKey = "OfflineMaps";

        // Whether the offline maps are shown. The dropdown keeps the user's online map meanwhile.
        bool offline;

        readonly RadioButton rad_online = new RadioButton {Text = "Online maps", AutoSize = true};
        readonly RadioButton rad_offline = new RadioButton {Text = "Offline maps", AutoSize = true};
        readonly Panel pnl_sources = new Panel {Name = "pnl_sources", AutoScroll = true};

        // Where the page has the dropdown, and what is under it, with its distance from it.
        int mapTop;
        int panelRest;
        Dictionary<Control, int> underMap;

        // What the list of sources has now: their names, or what it says without any.
        string[] listed;

        void InitOfflineMaps()
        {
            if (!MapDrives.Enabled)
                return;

            // A user who has picked an online map before stays with it.
            var saved = Settings.Instance[OfflineKey];
            offline = saved == null ? string.IsNullOrEmpty(Settings.Instance["MapType"]) : saved == true.ToString();
            Settings.Instance[OfflineKey] = offline.ToString();

            mapTop = comboBoxMapType.Top;
            panelRest = panel3.Height - comboBoxMapType.Bottom;
            underMap = new Control[] {lbl_status, BUT_InjectCustomMap, progressBarInjectCustomMap}
                .ToDictionary(control => control, control => control.Top - comboBoxMapType.Bottom);
            rad_online.Checked = !offline;
            rad_offline.Checked = offline;
            rad_offline.CheckedChanged += (sender, e) => ShowOffline(rad_offline.Checked);
            panel3.Controls.AddRange(new Control[] {rad_online, rad_offline, pnl_sources});

            // The drives are looked at in the background, and the page follows once it has a window.
            OfflineMaps.Instance.Changed += () => InWindow(() =>
            {
                ListSources();
                ReloadMaps(map => map == OfflineMaps.Instance);
            });
            HandleCreated += (sender, e) =>
            {
                listed = null;
                ListSources();
            };
            ListSources();
            OfflineMaps.Instance.Watch();

            // Google's maps can be picked long after the start here, and their first pictures come too early.
            GoogleMapProviderBase.VersionsKnown += () => InWindow(() => ReloadMaps(map => map is GoogleMapProviderBase));
        }

        // In the program's own window, since this page has none until it is opened, and Flight Data's map is
        // drawn before that.
        static void InWindow(Action what)
        {
            var window = MainV2.instance;
            if (window != null && window.IsHandleCreated && !window.IsDisposed)
                window.BeginInvoke(what);
        }

        void ListSources()
        {
            // A tick changes no name, and leaves the list where the user has scrolled it to.
            var names = OfflineMaps.Instance.Sources.Select(source => source.Name).ToArray();
            var none = MapDrives.AnyDrive ? "No maps on the USB drive" : "No USB drive detected";
            var now = names.Length > 0 ? names : new[] {none};
            if (listed != null && listed.SequenceEqual(now))
                return;
            listed = now;
            pnl_sources.SuspendLayout();
            foreach (var old in pnl_sources.Controls.Cast<Control>().ToArray())
                old.Dispose();
            pnl_sources.Controls.Clear();
            foreach (var name in names)
            {
                var box = new CheckBox
                    {Text = name.Replace("&", "&&"), AutoEllipsis = true, Checked = !OfflineMaps.Instance.Hidden(name)};
                box.CheckedChanged += (sender, e) =>
                {
                    OfflineMaps.Instance.Show(name, ((CheckBox) sender).Checked);
                    Settings.Instance.Save();
                };
                toolTip1.SetToolTip(box, name);
                pnl_sources.Controls.Add(box);
            }

            if (names.Length == 0)
                pnl_sources.Controls.Add(new Label {Text = none});
            ThemeManager.ApplyThemeTo(pnl_sources);
            pnl_sources.ResumeLayout();
            LayOutMaps();
        }

        void LayOutMaps()
        {
            comboBoxMapType.Visible = !offline;
            pnl_sources.Visible = offline;
            rad_online.Location = new Point(comboBoxMapType.Left, mapTop);
            var y = rad_online.Bottom;
            if (!offline)
            {
                comboBoxMapType.Top = y;
                y = comboBoxMapType.Bottom + 2;
            }

            rad_offline.Location = new Point(comboBoxMapType.Left, y);
            y = rad_offline.Bottom;
            if (offline)
            {
                // Up to eight sources, and then it scrolls. What it says without any takes two lines.
                const int most = 8;
                var rows = pnl_sources.Controls.Cast<Control>().ToArray();
                var width = panel3.ClientSize.Width - comboBoxMapType.Left - 12;
                var height = rad_online.Height * (rows[0] is Label ? 2 : 1);
                pnl_sources.AutoScrollPosition = Point.Empty;
                pnl_sources.SetBounds(comboBoxMapType.Left + 12, y, width, height * Math.Min(rows.Length, most));
                for (int i = 0; i < rows.Length; i++)
                    rows[i].SetBounds(0, i * height, width - (rows.Length > most ? SystemInformation.VerticalScrollBarWidth : 0), height);
                y = pnl_sources.Bottom;
            }

            foreach (var control in underMap)
                control.Key.Top = y + control.Value;
            panel3.Height = y + panelRest;
        }

        // The user's own click, or a tool that is about to pick an online map.
        void ShowOffline(bool show)
        {
            if (show == offline)
                return;
            offline = show;
            Settings.Instance[OfflineKey] = offline.ToString();
            rad_offline.Checked = offline;
            rad_online.Checked = !offline;
            LayOutMaps();
            if (offline)
                ApplyOfflineMaps();
            else
                comboBoxMapType_SelectedValueChanged(comboBoxMapType, EventArgs.Empty);
            Settings.Instance.Save();
        }

        void ApplyOfflineMaps()
        {
            if (!offline)
                return;
            MainMap.MapProvider = OfflineMaps.Instance;
            if (FlightData.mymap != null)
                FlightData.mymap.MapProvider = OfflineMaps.Instance;
        }

        /// <summary>Draws the page's map and Flight Data's anew, if what they show has changed.</summary>
        public static void ReloadMaps(Func<GMapProvider, bool> changed)
        {
            foreach (GMapControl map in new GMapControl[] {instance == null ? null : instance.MainMap, FlightData.mymap})
                if (map != null && map.Core.IsStarted && changed(map.MapProvider))
                    map.ReloadMap();
        }

        /// <summary>
        /// Prefetches the map that is showing to the user's drive. False if this map does not go there, and is
        /// to be prefetched as if there were no drives.
        /// </summary>
        bool PrefetchToDrive(List<RectLatLng> areas, int minzoom, int maxzoom)
        {
            var map = MainMap.MapProvider;
            if (!MapPrefetch.Possible(map))
                return false;
            using (var fetch = MapPrefetch.Start(map, areas, DateTime.Now))
            {
                if (fetch == null)
                {
                    CustomMessageBox.Show("No USB drive detected", "Prefetch");
                    return true;
                }

                var aborted = false;
                for (int zoom = minzoom; zoom <= maxzoom && !aborted && !fetch.Stopped; zoom++)
                    foreach (var area in areas)
                    {
                        using (var window = new TilePrefetcher {ShowCompleteMessage = false, SaveTile = fetch.Save, Ended = () => fetch.Stopped})
                        {
                            ThemeManager.ApplyThemeTo(window);
                            window.Start(area, zoom, map, 0, 0);
                            aborted = window.UserAborted;
                        }

                        if (aborted || fetch.Stopped)
                            break;
                    }

                // The drive can be slow to take the last of it, so the window stays alive meanwhile.
                IProgressReporterDialogue wait = new ProgressReporterDialogue {StartPosition = FormStartPosition.CenterScreen, Text = "Prefetch"};
                wait.DoWork += sender =>
                {
                    wait.UpdateProgressAndStatus(-1, "Writing to the USB drive");
                    fetch.Finish();
                    if (!aborted)
                    {
                        wait.UpdateProgressAndStatus(-1, "Saving the area's terrain");
                        fetch.Terrain(() => wait.doWorkArgs.CancelRequested);
                    }

                    wait.doWorkArgs.CancelAcknowledged = true;
                };
                ThemeManager.ApplyThemeTo(wait);
                wait.RunBackgroundOperationAsync();
                wait.Dispose();
                CustomMessageBox.Show(fetch.Message(aborted), "Prefetch");
                return true;
            }
        }

        // Said before anything is asked.
        bool NoDriveForPrefetch()
        {
            if (!MapPrefetch.Possible(MainMap.MapProvider) || MapDrives.AnyDrive)
                return false;
            CustomMessageBox.Show("No USB drive detected", "Prefetch");
            return true;
        }
    }
}
