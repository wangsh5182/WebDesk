using System;
using System.Drawing;
using System.Globalization;

namespace WebDesktop
{
    internal static class BrowserRegions
    {
        // Web content supplies geometry only. Bound both parsing work and region complexity.
        internal static Rectangle[] Decode(string message, string prefix, Size bounds)
        {
            if (message == null || message.Length > 32768 || !message.StartsWith(prefix, StringComparison.Ordinal))
                return null;
            if (message.Length == prefix.Length) return new Rectangle[0];
            string[] values = message.Substring(prefix.Length).Split(',');
            if (values.Length % 4 != 0 || values.Length > 4 * 768) return null;
            Rectangle[] result = new Rectangle[values.Length / 4];
            int count = 0;
            int[] edge = new int[4];
            for (int i = 0; i < values.Length; i += 4)
            {
                for (int n = 0; n < 4; ++n)
                {
                    int value;
                    if (!Int32.TryParse(values[i + n], NumberStyles.None, CultureInfo.InvariantCulture, out value))
                        return null;
                    edge[n] = Math.Min(value, n % 2 == 0 ? bounds.Width : bounds.Height);
                }
                if (edge[2] > edge[0] && edge[3] > edge[1])
                    result[count++] = Rectangle.FromLTRB(edge[0], edge[1], edge[2], edge[3]);
            }
            if (result.Length != count) Array.Resize(ref result, count);
            return result;
        }

        internal static string Script(string prefix)
        {
            using (var stream = typeof(BrowserRegions).Assembly.GetManifestResourceStream("WebDesktop.SearchOnly.js"))
            using (var reader = new System.IO.StreamReader(stream))
                return reader.ReadToEnd().Replace("MESSAGE_PREFIX", prefix);
        }
    }
}
