using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MissionPlannerLinux.Tests
{
    // The ends of the program, which is a process of its own here. All start at the same time.
    [TestClass]
    public class EndTests
    {
        static readonly Dictionary<string, Running> running = new Dictionary<string, Running>();
        static string[] before;

        static string[] Files() => Directory.GetFileSystemEntries(Running.Folder, "*", SearchOption.AllDirectories)
            .Select(file => file + " " + File.GetLastWriteTimeUtc(file).Ticks).OrderBy(file => file).ToArray();

        [ClassInitialize]
        public static void StartAll(TestContext context)
        {
            before = Files();
            foreach (var state in new[] { "window", "twice", "clicked", "plain", "start", "failed", "box", "done", "page", "pages" })
                running[state] = new Running(state);
        }

        [ClassCleanup(ClassCleanupBehavior.EndOfClass)]
        public static void EndAll() => running.Values.ToList().ForEach(program => program.Kill());

        static string Terminated(string state) =>
            running[state].EndsBy(() => App.Run("kill", "-TERM " + running[state].Id));

        // As many times as the close button is clicked, 0.1 s apart.
        static void Click(string state, int times)
        {
            // the class is what a desktop finds its icon by
            var window = App.Run("xdotool", "search --all --pid " + running[state].Id + " --class \"^MissionPlanner$\"").Split('\n').First();
            for (var i = 0; i < times; i++)
            {
                if (i > 0)
                    Thread.Sleep(100);
                Desktop.AskToClose(long.Parse(window));
            }
        }

        [TestMethod]
        public void ClosingEndsIt() => running["window"].EndsBy(() => Click("window", 1));

        [TestMethod]
        public void ClosingTwiceEndsIt() => running["twice"].EndsBy(() => Click("twice", 2));

        [TestMethod]
        public void TerminatedWhileItCloses() => running["clicked"].EndsBy(() =>
        {
            Click("clicked", 1);
            App.Run("kill", "-TERM " + running["clicked"].Id);
        });

        [TestMethod]
        public void TerminatedIsClosed()
        {
            StringAssert.Contains(Terminated("plain"), "hudshow False");
            StringAssert.Contains(running["plain"].Settings, "<CHK_hudshow>False<", "changed on the page Planner");
        }

        [TestMethod]
        public void TerminatedWhileItStarts() => StringAssert.Contains(Terminated("start"), "answer None");

        [TestMethod]
        public void TerminatedAfterAFailedStart() => Terminated("failed");

        [TestMethod]
        public void TerminatedWithAQuestionOpen() => StringAssert.Contains(Terminated("box"), "answer None");

        // as at the end of a connection. This one tells itself.
        [TestMethod]
        public void TerminatedAsABoxIsDone() => running["done"].Ends(60);

        [TestMethod]
        public void TerminatedWhenAPageAsksAsItCloses() => StringAssert.Contains(Terminated("page"), "answer None");

        // An hour back. What waits for a time would stand still until that comes again.
        [TestMethod]
        public void GoesOnWhenTheClockIsSetBack()
        {
            var clock = Path.GetTempFileName();
            File.WriteAllText(clock, "+0");
            var program = new Running("clock", clock: clock);
            try
            {
                var said = program.Ready();
                var turns = Regex.Matches(said, @"at (\d\d) h (roll .*)");
                Assert.AreEqual((2, "roll 10 lat 47.1 painted True", "roll 20 lat 47.2 painted True"),
                    (turns.Count, turns[0].Groups[2].Value, turns[1].Groups[2].Value));
                Assert.AreNotEqual(turns[0].Groups[1].Value, turns[1].Groups[1].Value, "the clock is as it was");
                var lost = Regex.Match(said, @"after (\d+) s link 0% WARNING No Data for (\d+) Seconds");
                Assert.IsTrue(lost.Success, said.Substring(said.IndexOf("\nafter") + 1));
                Assert.AreEqual(int.Parse(lost.Groups[1].Value), int.Parse(lost.Groups[2].Value), 3, lost.Value);
            }
            finally
            {
                program.Kill();
            }
        }

        [TestMethod]
        public void WritesNothingBesideItself()
        {
            var said = Terminated("pages");
            CollectionAssert.AreEqual(before, Files(), string.Join("\n", Files().Except(before)));
            Assert.IsFalse(said.Contains("log4net:"), said);
        }
    }
}
