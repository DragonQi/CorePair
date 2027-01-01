using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Text;
using System.Linq;
using System.Runtime.InteropServices;

namespace CorePair
{
    internal sealed class Typeface
    {
        public readonly string Name;
        public readonly FontStyle Style;
        public readonly int Weight;

        public Typeface(string name, int weight)
        {
            Name = name;
            Style = weight == 700 ? FontStyle.Bold : FontStyle.Regular;
            Weight = weight;
        }

        public Font Create(int pixels)
        {
            try { return new Font(Name, pixels, Style, GraphicsUnit.Pixel); }
            catch (ArgumentException) { return new Font("Segoe UI", pixels, FontStyle.Regular, GraphicsUnit.Pixel); }
        }
    }

    internal static class Fonts
    {
        private static readonly Dictionary<string, Typeface> Faces = Enumerate();

        [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
        [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern uint GetGlyphIndicesW(IntPtr dc, string text, int length, [Out] ushort[] glyphs, uint flags);

        private static bool Suitable(IntPtr dc, Font font)
        {
            const string text = "0123456789,%°CPUGBRAM";
            var glyphs = new ushort[text.Length];
            IntPtr handle = font.ToHfont();
            IntPtr old = SelectObject(dc, handle);
            try
            {
                return old != IntPtr.Zero && GetGlyphIndicesW(dc, text, text.Length, glyphs, 1) == text.Length &&
                       glyphs.All(n => n != 0xffff && n != 0);
            }
            finally { SelectObject(dc, old); DeleteObject(handle); }
        }

        private static Dictionary<string, Typeface> Enumerate()
        {
            var result = new Dictionary<string, Typeface>(StringComparer.OrdinalIgnoreCase);
            IntPtr dc = CreateCompatibleDC(IntPtr.Zero);
            try
            {
                using (var collection = new InstalledFontCollection())
                foreach (var face in collection.Families)
                using (face)
                try
                {
                    string name = face.Name;
                    if (name.Length == 0 || name[0] == '@' || name.Any(char.IsControl) ||
                        name == "Marlett" || name == "Symbol" || name.Contains("dings") ||
                        name.Contains("Icons") || name.Contains("Assets") || name.Contains("Emoji") ||
                        name.Contains("Historic") || name.Contains(" Symbol") || !face.IsStyleAvailable(FontStyle.Regular))
                        continue;
                    using (var font = new Font(face, 20, FontStyle.Regular, GraphicsUnit.Pixel))
                        if (font.Name == name && Suitable(dc, font))
                            result[name] = new Typeface(name, face.IsStyleAvailable(FontStyle.Bold) ? 700 : 400);
                }
                catch (Exception ex) { Console.Error.WriteLine("Font skipped: " + ex.GetType().Name); }
            }
            catch (Exception ex) { Console.Error.WriteLine("Fonts: " + ex.GetType().Name); }
            finally { DeleteDC(dc); }
            if (!result.ContainsKey("Segoe UI")) result["Segoe UI"] = new Typeface("Segoe UI", 700);
            return result;
        }

        public static bool Has(string name) { return Faces.ContainsKey(name); }

        public static Typeface Resolve(string name, int weight)
        {
            Typeface face;
            if (!Faces.TryGetValue(name, out face)) face = Faces["Segoe UI"];
            if (weight == 400) return new Typeface(face.Name, 400);
            Typeface semi;
            if (weight == 600 && Faces.TryGetValue(face.Name + " Semibold", out semi))
                return new Typeface(semi.Name, 600);
            return face;
        }

        public static string[] Names()
        {
            return Faces.Keys.Where(n => !(n.EndsWith(" Semibold", StringComparison.OrdinalIgnoreCase) &&
                Has(n.Substring(0, n.Length-9)))).OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).ToArray();
        }
    }
}
