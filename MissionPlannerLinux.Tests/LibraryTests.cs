using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Resources.Extensions;
using System.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using MissionPlanner.Controls;
using MissionPlanner.Utilities;
using Org.BouncyCastle.Crypto.Parameters;

namespace MissionPlannerLinux.Tests
{
    [TestClass]
    public class LibraryTests
    {
        [TestMethod]
        public void HasThePagesAndNoExamplePlugins()
        {
            var types = typeof(MissionPlanner.MainV2).Assembly.GetTypes();
            Assert.IsTrue(types.Any(t => t.Name == "GridPlugin"));
            var plugins = types.Where(t => typeof(MissionPlanner.Plugin.Plugin).IsAssignableFrom(t) && !t.IsAbstract);
            // The second grid is ExtLibs/SimpleGrid, which the library takes in.
            Assert.AreEqual("MissionPlanner.Grid.GridPlugin,MissionPlanner.SimpleGrid.GridPlugin",
                string.Join(",", plugins.Select(t => t.FullName).OrderBy(n => n)));
        }

        // What the title says, and the icon for a desktop's menu.
        [TestMethod]
        public void TheProgramHasItsVersionAndItsIcon()
        {
            FileVersionInfo Of(string file) => FileVersionInfo.GetVersionInfo(Path.Combine(Running.Folder, file));
            StringAssert.StartsWith(Of("MissionPlannerLib.dll").FileVersion, "1.3.");
            Assert.AreEqual(Of("MissionPlannerLib.dll").FileVersion, Of("MissionPlanner.dll").ProductVersion);
            Assert.IsTrue(File.Exists(Path.Combine(Running.Folder, "mpdesktop150.png")));
        }

        // .NET gives each digit that a value has, and .NET Framework only those that are sure.
        [TestMethod]
        public void TheStatusTabShowsTheSureDigits()
        {
            var text = typeof(MissionPlanner.GCSViews.FlightData).GetMethod("StatusText", BindingFlags.NonPublic | BindingFlags.Static);
            var shown = new object[] { 8.4999998f, 0.1f, 0.1 + 0.2, 7, "Manual", null }.Select(value => text.Invoke(null, new[] { value }));
            CollectionAssert.AreEqual(new object[] { "8.5", "0.1", "0.3", "7", "Manual", null }, shown.ToArray());
        }

        // .NET has no BinaryFormatter any more. A form that has such an object in its resources does not open.
        [TestMethod]
        public void EachResourceLoads()
        {
            var failed = new List<string>();
            var count = 0;
            foreach (var file in Directory.GetFiles(AppContext.BaseDirectory, "*.dll", SearchOption.AllDirectories))
            {
                Assembly library;
                try
                {
                    library = Assembly.LoadFrom(file);
                }
                catch (Exception e) when (e is BadImageFormatException || e is FileLoadException)
                {
                    // a native library, or one that .NET has itself
                    continue;
                }

                foreach (var name in library.GetManifestResourceNames().Where(name => name.EndsWith(".resources") && !name.StartsWith("Test.")))
                    using (var stream = library.GetManifestResourceStream(name))
                    using (var resources = new DeserializingResourceReader(stream))
                        for (var entry = resources.GetEnumerator(); entry.MoveNext(); count++)
                            try
                            {
                                _ = entry.Value;
                            }
                            catch (PlatformNotSupportedException)
                            {
                                failed.Add(name + " " + entry.Key);
                            }
            }

            Assert.IsTrue(count > 10000, count + " resources");
            Assert.AreEqual("", string.Join("\n", failed));
        }

        // Each request goes to a proxy here, which takes none further.
        [TestMethod]
        public void NoStatisticsAreSent()
        {
            var proxy = new TcpListener(IPAddress.Loopback, 0);
            proxy.Start();
            var before = (HttpClient.DefaultProxy, Tracking.OptOut);
            try
            {
                HttpClient.DefaultProxy = new WebProxy("127.0.0.1", ((IPEndPoint) proxy.LocalEndpoint).Port);
                Tracking.OptOut = false;
                Tracking.AddPage("page", "title");
                Tracking.AddEvent("category", "action", "label", "");
                Tracking.AddException(new System.Exception("fault"));
                Thread.Sleep(1000);
                Assert.IsFalse(proxy.Pending());
            }
            finally
            {
                (HttpClient.DefaultProxy, Tracking.OptOut) = before;
                proxy.Stop();
            }
        }

        // The first key of RFC 8032. Setup's page Secure AP reads such a file.
        [TestMethod]
        public void AKeyForFirmwareComesFromItsSeed()
        {
            var key = SignedFW.GenerateKey(Convert.FromHexString("9D61B19DEFFD5A60BA844AF492EC2CC44449C5697B326919703BAC031CAE7F60"));
            Assert.AreEqual("D75A980182B10AB7D54BFED3C964073A0EE172F3DAA62325AF021A68F707511A",
                Convert.ToHexString(((Ed25519PublicKeyParameters) key.Public).GetEncoded()));
        }

        // A tone of 50 Hz on the X axis, and nothing on the others.
        [TestMethod]
        public void ASpectrogramShowsATone()
        {
            var file = Path.GetTempFileName();
            File.WriteAllLines(file, new[] { "FMT, 128, 89, FMT, BBnNZ, Type,Length,Name,Format,Columns", "FMT, 193, 31, ACC1, QQfff, TimeUS,SampleUS,AccX,AccY,AccZ" }
                .Concat(Enumerable.Range(0, 4096).Select(i => FormattableString.Invariant($"ACC1, {i * 1000}, {i * 1000}, {Math.Sin(2 * Math.PI * 50 * i / 1000):0.0000}, 0, 0"))));
            using (var log = new DFLogBuffer(file))
            {
                // 1000 Hz in 1024 steps, of which the lower half is shown, the lowest at the bottom
                var picture = Spectrogram.GenerateImage(log, out _, out _, "ACC1", "AccX").ToBitmap();
                Assert.AreEqual((16, 512), (picture.Width, picture.Height));
                foreach (var x in new[] { 0, 12 })
                {
                    Assert.AreEqual(System.Drawing.Color.FromArgb(191, 64, 64), picture.GetPixel(x, 511 - 51), "the tone");
                    Assert.AreEqual(System.Drawing.Color.FromArgb(128, 128, 128), picture.GetPixel(x, 100), "beside it");
                }
            }
        }

        // A camera sends such a file, and the descriptions of a log's messages come in one from ArduPilot.
        [TestMethod]
        public void APackedFileIsRead()
        {
            var packed = Convert.FromBase64String("/Td6WFoAAATm1rRGAgAhARYAAAB0L+Wj4AB3AFddAB4bSCeZ16KIhYkKUZWWc6ppnTBIm0GdYyH9H3RFCcbtHPOGM7NVpqy7TNMgwZLLliBN4a8nxydt59ed92eCMXiWHPWQHz9ABAfBM14pOeWoI9DDTuhrAAAA4TS6pRqx/SUAAXN4EGZKeh+2830BAAAAAARZWg==");
            Assert.AreEqual("Packed", new MissionPlanner.ArduPilot.Mavlink.CameraDefinition(packed).Model);
            Environment.SetEnvironmentVariable("XDG_DATA_HOME", App.NewHome());
            var file = Path.Combine(Settings.GetDataDirectory(), "LogMessagesPlane.xml");
            File.WriteAllBytes(file + ".xz", packed);
            MissionPlanner.ArduPilot.LogMetaData.GetMetaData().Wait();
            StringAssert.Contains(File.ReadAllText(file), "<model>Packed</model>");
        }

        // A drawing names a font by its file, and the style has the name of its family.
        [TestMethod]
        public void AFontsFileSaysItsFamily() =>
            Assert.AreEqual("Liberation Sans", new netDxf.Tables.TextStyle("a", "/usr/share/fonts/truetype/liberation/LiberationSans-Regular.ttf").FontFamilyName);

        // The libraries are built against older packages than the program has. .NET looks for a method that is called
        // only when it compiles the caller. Generic ones are left out, which it compiles for each use.
        [TestMethod]
        public void EveryMethodFindsWhatItCalls()
        {
            var packages = new[] { "SkiaSharp", "log4net", "SharpCompress", "Renci.SshNet", "BouncyCastle.Cryptography" };
            var faults = new List<string>();
            var methods = 0;
            foreach (var file in Directory.GetFiles(AppContext.BaseDirectory, "*.dll")
                         .Concat(Directory.GetFiles(Path.Combine(Running.Folder, "plugins"), "*.dll", SearchOption.AllDirectories)))
            {
                Assembly assembly;
                try
                {
                    assembly = Assembly.LoadFrom(file);
                }
                catch (Exception e) when (e is BadImageFormatException || e is FileLoadException)
                {
                    // as in EachResourceLoads
                    continue;
                }

                // Skia's views have one for a chip of old, which nobody uses
                if (packages.Contains(assembly.GetName().Name) || assembly.GetName().Name == "SkiaSharp.Views.Desktop.Common" || !assembly.GetReferencedAssemblies().Any(used => packages.Contains(used.Name)))
                    continue;
                Type[] types;
                try
                {
                    types = assembly.GetTypes();
                }
                catch (ReflectionTypeLoadException e)
                {
                    types = e.Types.Where(type => type != null).ToArray();
                    faults.AddRange(e.LoaderExceptions.Select(x => assembly.GetName().Name + ": " + x.Message));
                }

                foreach (var type in types.Where(type => !type.ContainsGenericParameters && type != typeof(System.Windows.Forms.XplatUIWin32)))
                    foreach (var method in type.GetMembers(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly).OfType<MethodBase>())
                        try
                        {
                            if (method.IsAbstract || method.ContainsGenericParameters)
                                continue;
                            methods++;
                            RuntimeHelpers.PrepareMethod(method.MethodHandle);
                        }
                        catch (Exception e) when (e is MissingMemberException || e is TypeLoadException && !(e is DllNotFoundException || e is EntryPointNotFoundException) || e is IOException)
                        {
                            faults.Add(assembly.GetName().Name + " " + type.FullName + "." + method.Name + ": " + e.GetType().Name + " " + e.Message);
                        }
                        catch (Exception)
                        {
                            // what Windows alone has: its libraries and COM
                        }
            }

            Assert.AreEqual("", string.Join("\n", faults));
            Assert.IsTrue(methods > 40000, "only " + methods + " methods");
        }
    }
}
