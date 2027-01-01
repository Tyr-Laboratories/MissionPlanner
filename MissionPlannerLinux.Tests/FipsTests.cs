using System;
using System.Collections;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using GMap.NET;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using MissionPlanner;
using MissionPlanner.GCSViews;
using MissionPlanner.Maps;
using MissionPlanner.Mavlink;
using MissionPlanner.Utilities;
using SkiaSharp;

namespace MissionPlannerLinux.Tests
{
    // Mission Planner where OpenSSL computes in its validated module alone, as on our ground station. The environment
    // of this class puts it there, and SSL_CERT_FILE names the file of the certificates that are trusted.
    [TestClass]
    public class FipsTests
    {
        static readonly ConcurrentBag<string> refused = new ConcurrentBag<string>();
        static readonly string home = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Path.GetRandomFileName())).FullName;
        static bool meant;
        static X509Certificate2 certificate;

        [ClassInitialize]
        public static void Start(TestContext context)
        {
            AppDomain.CurrentDomain.FirstChanceException += (sender, e) =>
            {
                if (e.Exception is CryptographicException && !meant)
                    refused.Add(e.Exception.Message + "\n" + new System.Diagnostics.StackTrace(1));
            };
            using (var key = ECDsa.Create(ECCurve.NamedCurves.nistP384))
            {
                var request = new CertificateRequest("CN=maps", key, HashAlgorithmName.SHA384);
                var names = new SubjectAlternativeNameBuilder();
                names.AddIpAddress(IPAddress.Loopback);
                request.CertificateExtensions.Add(names.Build());
                certificate = request.CreateSelfSigned(DateTimeOffset.Now.AddDays(-1), DateTimeOffset.Now.AddDays(1));
            }

            var trusted = Environment.GetEnvironmentVariable("SSL_CERT_FILE");
            Assert.IsNotNull(trusted, "this class needs its environment, and its filter the name FipsTests");
            File.WriteAllText(trusted, certificate.ExportCertificatePem());
            SimulatorTests.Connect(2, 1);
        }

        [ClassCleanup(ClassCleanupBehavior.EndOfClass)]
        public static void End() => SimulatorTests.End();

        // Without this the class would prove nothing.
        [TestMethod]
        public void OtherMethodsAreRefused()
        {
            meant = true;
            Assert.Throws<CryptographicException>(() => MD5.HashData(new byte[1]));
            meant = false;
        }

        [TestMethod]
        public void MapsLoadOverHttps()
        {
            byte[] tile;
            using (var bitmap = new SKBitmap(256, 256))
            {
                bitmap.Erase(SKColors.Orange);
                using (var image = SKImage.FromBitmap(bitmap))
                    tile = image.Encode(SKEncodedImageFormat.Png, 100).ToArray();
            }

            var server = new TcpListener(IPAddress.Loopback, 18443);
            server.Start();
            Task.Run(async () =>
            {
                while (true)
                {
                    var call = await server.AcceptTcpClientAsync();
                    _ = Task.Run(() =>
                    {
                        using (var secure = new SslStream(call.GetStream()))
                        {
                            secure.AuthenticateAsServer(certificate);
                            var lines = new StreamReader(secure);
                            while (lines.ReadLine() is { Length: > 0 })
                            {
                            }

                            secure.Write(System.Text.Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: image/png\r\nContent-Length: " +
                                                                            tile.Length + "\r\nConnection: close\r\n\r\n"));
                            secure.Write(tile);
                        }
                    });
                }
            });
            App.Do(() =>
            {
                GMaps.Instance.Mode = AccessMode.ServerAndCache;
                CustomMapServer.Use("https://127.0.0.1:18443/{z}/{x}/{y}");
                MainV2.View.ShowScreen("FlightPlanner");
                FlightPlanner.instance.comboBoxMapType.Text = CustomMapServer.Instance.Name;
            });
            try
            {
                App.Wait(() =>
                {
                    using (var picture = App.Picture("https-map.png"))
                        return picture.Pixels.Count(pixel => pixel.Red > 240 && Math.Abs(pixel.Green - 160) < 30 && pixel.Blue < 30) > picture.Pixels.Length / 3;
                }, 20, "no pictures of the map");
            }
            finally
            {
                App.Do(() => GMaps.Instance.Mode = AccessMode.CacheOnly);
                server.Stop();
            }
        }

        // The aircraft gets the key and signs with it, and so does Mission Planner. Neither takes what is signed with
        // another key.
        [TestMethod]
        public void SigningWorks()
        {
            var port = MainV2.comPort;
            MAVAuthKeys.AddKey("test", "a phrase that nobody knows");
            MAVAuthKeys.Save();
            var sent = new ConcurrentBag<bool>();
            var got = new ConcurrentBag<bool>();
            void Sent(object sender, MAVLink.MAVLinkMessage message) => sent.Add(message.sig != null);
            void Got(object sender, MAVLink.MAVLinkMessage message) => got.Add(message.sig != null);
            bool Signed(ConcurrentBag<bool> packets)
            {
                packets.Clear();
                App.Wait(() => packets.Count > 20, 20, "no packets");
                return packets.All(signed => signed);
            }

            Assert.IsTrue(port.setupSigning(port.MAV.sysid, port.MAV.compid, "", MAVAuthKeys.Keys["test"].Key));
            port.OnPacketReceived += Got;
            port.OnPacketSent += Sent;
            try
            {
                App.Wait(() => Signed(got), 10, "the aircraft does not sign");
                Assert.IsTrue(Signed(sent), "Mission Planner does not sign");
                Assert.IsTrue(port.setParam(port.MAV.sysid, port.MAV.compid, "WP_RADIUS", 66), "the aircraft does not take it");

                var right = MAVAuthKeys.Keys["test"];
                MAVAuthKeys.Keys.Clear();
                typeof(MAVState).GetField("signingKey", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).SetValue(port.MAV, new byte[32]);
                Thread.Sleep(500);
                got.Clear();
                Thread.Sleep(2000);
                Assert.AreEqual(0, got.Count, "Mission Planner takes a wrong signature");
                try
                {
                    port.setParam(port.MAV.sysid, port.MAV.compid, "WP_RADIUS", 55);
                }
                catch (TimeoutException)
                {
                    // nobody answers
                }

                MAVAuthKeys.Keys["test"] = right;
                Assert.IsTrue(Signed(got));
                port.MAV.param["WP_RADIUS"].Value = 1;
                Assert.AreEqual(66, port.GetParam(port.MAV.sysid, port.MAV.compid, "WP_RADIUS"), "the aircraft takes a wrong signature");
            }
            finally
            {
                port.OnPacketReceived -= Got;
                port.OnPacketSent -= Sent;
                port.setupSigning(port.MAV.sysid, port.MAV.compid, "");
            }
        }

        // All that Mission Planner does by itself, with every page, a file of parameters, a mission and a log.
        [TestMethod]
        public void NoMethodIsRefused()
        {
            PageRoundsTests.OpenEveryPage();
            var file = home + "/a.param";
            ParamFile.SaveParamFile(file, new Hashtable { ["WP_RADIUS"] = 77.0 });
            Assert.AreEqual(77.0, ParamFile.loadParamFile(file)["WP_RADIUS"]);
            var port = MainV2.comPort;
            var points = new[] { new Locationwp().Set(47.5, 8.5, 500, 16), new Locationwp().Set(47.51, 8.5, 60, 16) };
            port.setWPTotal((ushort) points.Length);
            for (ushort i = 0; i < points.Length; i++)
                Assert.AreEqual(MAVLink.MAV_MISSION_RESULT.MAV_MISSION_ACCEPTED, port.setWP(points[i], i, MAVLink.MAV_FRAME.GLOBAL_RELATIVE_ALT));
            Assert.AreEqual(points.Length, port.getWPCount(port.MAV.sysid, port.MAV.compid));
            Assert.AreEqual(points[1].lat, port.getWP(port.MAV.sysid, port.MAV.compid, 1).lat, 0.00001);
            // Mission Planner writes it all the time, and lets nobody else open it
            App.Run("cp", "\"" + Directory.GetFiles(Settings.Instance.LogDir, "*.tlog", SearchOption.AllDirectories).First() + "\" " + home + "/a.tlog");
            using (var log = new MAVLinkInterface(File.OpenRead(home + "/a.tlog")))
                Assert.IsTrue(Enumerable.Range(0, 200).Select(i => log.readPacket()).Any(packet => packet != MAVLink.MAVLinkMessage.Invalid &&
                    packet.msgid == (uint) MAVLink.MAVLINK_MSG_ID.HEARTBEAT), "the log has nothing");
            Assert.AreEqual("", string.Join("\n\n", refused.Distinct()));
        }
    }
}
