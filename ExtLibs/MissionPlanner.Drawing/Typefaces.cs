using System.Collections.Concurrent;
using System.Linq;
using SkiaSharp;

namespace System.Drawing
{
    /// <summary>
    /// Finds every typeface. A search of the system's fonts takes about a millisecond, and a control can
    /// make a font in each paint, so each name is searched once.
    /// </summary>
    public static class Typefaces
    {
        // For a name that the system does not know, or for no name, it can give a typeface that has no
        // name, no size and no letters. One of these is used then.
        static readonly string[] Fallbacks = { "Microsoft Sans Serif", "Liberation Sans", "DejaVu Sans" };

        internal static Func<string, SKTypeface> Ask = name => SKTypeface.FromFamilyName(name);

        internal static readonly ConcurrentDictionary<string, SKTypeface> Known =
            new ConcurrentDictionary<string, SKTypeface>();

        public static SKTypeface Default => Find(null);

        public static SKTypeface Find(string name) => Known.GetOrAdd(name ?? "", Search);

        static SKTypeface Search(string name) =>
            new[] { name }.Concat(Fallbacks).Select(Ask).FirstOrDefault(t => !string.IsNullOrEmpty(t?.FamilyName)) ??
            SKTypeface.Default;
    }
}
