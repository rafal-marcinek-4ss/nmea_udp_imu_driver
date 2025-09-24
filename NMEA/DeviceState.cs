using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace NMEA_TCPIP_DRIVER.NMEA
{
    public sealed class DeviceState
    {
        public string Name { get; private set; }

        public double? Heading { get; private set; }
        public double? Roll { get; private set; }
        public double? Pitch { get; private set; }
        
        public DeviceStatus HLStatus = new DeviceStatus(); // HIGH LEVEL STATUSES

        public DateTimeOffset LastUpdate { get; private set; }

        private readonly object _lock = new object();

        public DeviceState(string name)
        {
            Name = name;
        }

        public void UpdateFrom(NmeaSentence s)
        {
            var raw = s.Raw;
            if (string.IsNullOrEmpty(raw)) return;

            int star = raw.LastIndexOf('*');
            if (raw[0] != '$' && raw[0] != '!') return;
            if (star <= 0) return;

            var payload = raw.Substring(1, star - 1);
            var tokens = payload.Split(',');
            if (tokens.Length == 0) return;

            lock (_lock)
            {
                if (tokens[0] == "PIXSE")
                {
                    if (tokens.Length < 2) return;
                    var msg = tokens[1];

                    switch (msg)
                    {
                        case "TIME__":
                            if (tokens.Length >= 3 && Helpers.TryParseTime(tokens[2], out var utc))
                            {
                                LastUpdate = utc;
                            }
                            break;

                        case "ATITUD":
                            if (tokens.Length >= 4 && Helpers.TryParseFloat(tokens[2], out var pitch) && Helpers.TryParseFloat(tokens[3], out var roll))
                            {
                                Pitch = pitch;
                                Roll = roll;
                            }
                            break;

                        case "HT_STS":
                            if (tokens.Length >= 3 && Helpers.TryDecodeStatusHex(tokens[2], out var status))
                            {
                                HLStatus.SystemOk = status[0];
                                HLStatus.SystemInit = status[1];
                                HLStatus.SystemError = status[2];
                                HLStatus.SystemWarning = status[3];
                                HLStatus.ElectronicError = status[4];
                                HLStatus.ElectronicOk = status[5];
                                HLStatus.TemperatureOk = status[6];
                                HLStatus.TemperatureError = status[7];
                            }
                            break;
                    }
                }

                if (tokens[0] == "HEHDT")
                {
                    if (tokens.Length >= 3 && Helpers.TryParseFloat(tokens[1], out var heading))
                    {
                        Heading = heading;
                    }
                }  
            }
        }

    }
}
