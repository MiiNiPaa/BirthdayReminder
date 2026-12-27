using System;
using System.Drawing;

namespace BirthdayReminder
{
    internal static class UniverseColors
    {
        public static Color Background(Universe universe)
        {
            return Color.FromArgb(unchecked((int)0xff000000) | universe.Color);
        }

        public static Color TextOn(Color background)
        {
            double luminance = 0.2126 * LinearChannel(background.R)
                + 0.7152 * LinearChannel(background.G) + 0.0722 * LinearChannel(background.B);
            return luminance > 0.179 ? Color.Black : Color.White;
        }

        private static double LinearChannel(byte channel)
        {
            double srgb = channel / 255.0;
            return srgb <= 0.04045 ? srgb / 12.92 : Math.Pow((srgb + 0.055) / 1.055, 2.4);
        }
    }
}
