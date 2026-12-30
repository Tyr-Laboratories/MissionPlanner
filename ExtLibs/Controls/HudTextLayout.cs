using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace MissionPlanner.Controls
{
    /// <summary>
    /// A text at the bottom of the HUD: its size, the widest that it gets, where it stands when all have room, and
    /// else its side and its row, counted from the bottom.
    /// </summary>
    public sealed class HudText
    {
        public string Id;
        public SizeF Size;
        public float Widest;
        public PointF Today;
        public bool Right;
        public int Row;

        /// <summary>
        /// The width that is kept for it, so that a value which changes in flight moves no other text.
        /// </summary>
        internal float Room => Math.Max(Size.Width, Widest);
    }

    /// <summary>
    /// Keeps the HUD's texts apart at every size of the HUD. It draws nothing.
    /// </summary>
    public static class HudTextLayout
    {
        /// <summary>
        /// The size of ARMED, and of DISARMED and SAFE. Below a font size of 10 it shrinks with the HUD.
        /// </summary>
        public static float ArmedSize(int fontsize, bool armed)
        {
            return armed ? Math.Min(fontsize + 20, fontsize * 3) : Math.Min(fontsize + 10, fontsize * 2);
        }

        public static float FailsafeSize(int fontsize)
        {
            return Math.Min(fontsize + 20, fontsize * 3);
        }

        /// <summary>
        /// The tops of texts under one another: where each is wanted, or where the one before it ends if that
        /// is lower.
        /// </summary>
        public static float[] Stack(float[] wantedTops, float[] heights)
        {
            var tops = new float[wantedTops.Length];
            for (var i = 0; i < tops.Length; i++)
                tops[i] = i == 0 ? wantedTops[i] : Math.Max(wantedTops[i], tops[i - 1] + heights[i - 1]);
            return tops;
        }

        /// <summary>
        /// Places the texts inside the area. Where they stand today is kept if they are apart there. Otherwise
        /// each goes to its side of its row, or of the next row up that has room. When the rows are higher than
        /// the area, all texts shrink, down to the factor smallest. The result is that factor.
        /// </summary>
        public static float Place(IList<HudText> texts, RectangleF area, float smallest, out RectangleF[] places)
        {
            places = texts.Select(t => Today(t, t.Size.Width, area)).ToArray();
            var rooms = texts.Select(t => Today(t, t.Room, area)).ToArray();
            if (rooms.All(area.Contains) && AreApart(rooms))
                return 1;

            smallest = Math.Min(smallest, 1);
            for (var factor = 1f;; factor = Math.Max(factor * 0.9f, smallest))
            {
                var height = PlaceInRows(texts, area, factor, places);
                if (height <= area.Height || factor <= smallest)
                    return factor;
            }
        }

        // Where a text stands today. One at the right that is too long for there moves left, to stay inside.
        static RectangleF Today(HudText text, float width, RectangleF area)
        {
            var x = text.Right ? Math.Min(text.Today.X, area.Right - width) : text.Today.X;
            return new RectangleF(x, text.Today.Y, width, text.Size.Height);
        }

        /// <summary>
        /// Fills the rows from the area's bottom up, each as high as its highest text. The result is their height.
        /// </summary>
        static float PlaceInRows(IList<HudText> texts, RectangleF area, float factor, RectangleF[] places)
        {
            var gap = texts.Max(t => t.Size.Height) * factor / 2;
            var lefts = new List<float>();
            var rights = new List<float>();
            var heights = new List<float>();
            var rows = new int[texts.Count];
            for (var i = 0; i < texts.Count; i++)
            {
                var room = texts[i].Room * factor;
                var row = texts[i].Row;
                for (;; row++)
                {
                    while (lefts.Count <= row)
                    {
                        lefts.Add(area.Left);
                        rights.Add(area.Right);
                        heights.Add(0);
                    }
                    // An empty row takes any text, so that one which is wider than the area ends the search.
                    if (rights[row] - lefts[row] >= room || heights[row] == 0)
                        break;
                }

                var width = texts[i].Size.Width * factor;
                places[i] = new RectangleF(texts[i].Right ? rights[row] - width : lefts[row], 0, width, texts[i].Size.Height * factor);
                if (texts[i].Right)
                    rights[row] -= room + gap;
                else
                    lefts[row] += room + gap;
                heights[row] = Math.Max(heights[row], places[i].Height);
                rows[i] = row;
            }

            for (var i = 0; i < texts.Count; i++)
                places[i].Y = area.Bottom - heights.Take(rows[i] + 1).Sum();
            return heights.Sum();
        }

        /// <summary>
        /// Breaks a text at its spaces into lines that fit the width.
        /// </summary>
        public static string[] Lines(string text, float width, Func<string, float> measure)
        {
            var lines = new List<string>();
            foreach (var word in text.Split(' '))
            {
                var longer = lines.Count == 0 ? word : lines[lines.Count - 1] + " " + word;
                if (lines.Count > 0 && measure(longer) <= width)
                    lines[lines.Count - 1] = longer;
                else
                    lines.Add(word);
            }

            return lines.ToArray();
        }

        static bool AreApart(RectangleF[] places)
        {
            for (var i = 0; i < places.Length; i++)
                for (var j = i + 1; j < places.Length; j++)
                    if (places[i].IntersectsWith(places[j]))
                        return false;
            return true;
        }
    }
}
