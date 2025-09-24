using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace NMEA_TCPIP_DRIVER.NMEA
{

    public sealed class NmeaSentence
    {
        public string DeviceName { get; set; }
        public DateTimeOffset Timestamp { get; set; }
        public string Raw { get; set; }
        public bool ChecksumValid { get; set; }
        public string Talker { get; set; }
        public string Type { get; set; }


        public NmeaSentence()
        {
            DeviceName = string.Empty;
            Raw = string.Empty;
            Talker = null;
            Type = null;
        }
    }

    public sealed class DeviceStatus
    {
        public bool? ElectronicError { get; set; }
        public bool? ElectronicOk { get; set; }
        public bool? SystemError { get; set; }
        public bool? SystemInit { get; set; }
        public bool? SystemOk { get; set; }
        public bool? SystemWarning { get; set; }
        public bool? TemperatureError { get; set; }
        public bool? TemperatureOk { get; set; }
    }
}
