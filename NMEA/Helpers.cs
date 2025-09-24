using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Globalization;
using System.Threading.Tasks;
using System.Threading;


namespace NMEA_TCPIP_DRIVER.NMEA
{
    public static class Helpers
    {
        public static async Task Quiet(Task t)
        {
            try { await t.ConfigureAwait(false); } catch { }
        }

        public static bool ValidateCheckSum(string line, out string talker, out string type)
        {
            talker = null; type = null;
            var starIdx = line.LastIndexOf('*');
            if (starIdx <= 0 || starIdx + 3 > line.Length) return false;

            var payload = line.Substring(1, starIdx - 1);
            var sumStr = line.Substring(starIdx + 1, 2);

            int calc = 0;
            for (int i = 0; i < payload.Length; i++) calc ^= (byte)payload[i];
            var calcStr = calc.ToString("X2");
            bool ok = string.Equals(sumStr, calcStr, StringComparison.Ordinal);

            if (payload.Length > 5)
            {
                talker = payload.Substring(0, 2);
                var len = Math.Min(3, payload.Length - 2);
                type = payload.Substring(2, len);
            }
            return ok;
         
        }


        public static bool TryParseTime(string hhmmss, out DateTime utc)
        {
            utc = default(DateTime);

            if (string.IsNullOrWhiteSpace(hhmmss) || hhmmss.Length < 6) return false;

            hhmmss = hhmmss.Trim();
            string hh = hhmmss.Substring(0, 2);
            string mm = hhmmss.Substring(2, 2);
            string ss = hhmmss.Substring(4, 2);

            int h, m, s;
            if (!int.TryParse(hh, out h)) return false;
            if (!int.TryParse(mm, out m)) return false;
            if (!int.TryParse(ss, out s)) return false;

            int micros = 0;
            int dot = hhmmss.IndexOf('.');
            if (dot >= 0 && dot + 1 < hhmmss.Length)
            {
                var frac = hhmmss.Substring(dot + 1);
                if (frac.Length > 6) frac = frac.Substring(0, 6);
                while (frac.Length < 6) frac += "0";
                int tmp;
                if (int.TryParse(frac, out tmp)) micros = tmp;
            }

            var now = DateTime.UtcNow;
            try
            {
                utc = new DateTime(now.Year, now.Month, now.Day, h, m, s, DateTimeKind.Utc).AddTicks(micros * 10);
                return true;
            }
            catch { return false; }

        }

        public static bool TryParseFloat(string s, out float v)
        {
            return float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v);
        }

        public static bool TryDecodeStatusHex(string s, out bool[] status)
        {
            status = null;

            try
            {
                uint value = Convert.ToUInt32(s, 16);

                int[] indices = { 0, 1, 2, 3, 8, 9, 16, 17 };

                status = new bool[indices.Length];

                for (int i = 0; i < indices.Length; i++)
                {
                    int bit = indices[i];
                    status[i] = ((value >> bit) & 1) == 1;
                }
                return true;
            }
            catch
            {
                return false;
            }
        }
    }
}
