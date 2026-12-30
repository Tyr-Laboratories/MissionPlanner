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
        /// Places the texts between top and bottom. Where they stand today is kept if they are apart there.
        /// Otherwise each goes to its side of its row, or of the next row up that has room. When they need more
        /// rows than there are, all of them shrink, down to the factor smallest. The result is that factor.
        /// </summary>
        public static float Place(IList<HudText> texts, float width, float top, float bottom, float smallest,
            out RectangleF[] places)
        {
            places = texts.Select(t => new RectangleF(t.Today, t.Size)).ToArray();
            var rooms = texts.Select(t => new RectangleF(t.Today, new SizeF(t.Room, t.Size.Height))).ToArray();
            if (rooms.All(p => p.Left >= 0 && p.Right <= width && p.Top >= top && p.Bottom <= bottom) && AreApart(rooms))
                return 1;

            var rowHeight = texts.Max(t => t.Size.Height);
            smallest = Math.Min(smallest, 1);
            for (var factor = 1f;; factor = Math.Max(factor * 0.9f, smallest))
            {
                var highest = PlaceInRows(texts, width, bottom, rowHeight * factor, factor, places);
                if (highest >= top || factor <= smallest)
                    return factor;
            }
        }

        static float PlaceInRows(IList<HudText> texts, float width, float bottom, float rowHeight, float factor,
            RectangleF[] places)
        {
            var gap = rowHeight / 2;
            var lefts = new List<float>();
            var rights = new List<float>();
            var highest = bottom;
            for (var i = 0; i < texts.Count; i++)
            {
                var size = new SizeF(texts[i].Size.Width * factor, texts[i].Size.Height * factor);
                var room = texts[i].Room * factor;
                var row = texts[i].Row;
                for (;; row++)
                {
                    while (lefts.Count <= row)
                    {
                        lefts.Add(0);
                        rights.Add(width);
                    }
                    // An empty row takes any text, so that one which is wider than the HUD ends the search.
                    if (rights[row] - lefts[row] >= room || lefts[row] == 0 && rights[row] == width)
                        break;
                }

                var y = bottom - (row + 1) * rowHeight;
                if (texts[i].Right)
                {
                    places[i] = new RectangleF(new PointF(rights[row] - size.Width, y), size);
                    rights[row] -= room + gap;
                }
                else
                {
                    places[i] = new RectangleF(new PointF(lefts[row], y), size);
                    lefts[row] += room + gap;
                }

                highest = Math.Min(highest, y);
            }

            return highest;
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
