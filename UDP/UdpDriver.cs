using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using NMEA_TCPIP_DRIVER.Config;
using NMEA_TCPIP_DRIVER.NMEA;



namespace NMEA_TCPIP_DRIVER.UDP
{
    public sealed class UdpDriver : IDisposable
    {
        private readonly NmeaDriverConfig _config;

        private readonly ConcurrentDictionary<string, NmeaUdpDevice> _devices = new ConcurrentDictionary<string, NmeaUdpDevice>();

        public event Action<NmeaDeviceStatus, string> OnDeviceStatusChanged;
        public event Action<NmeaSentence> OnSentence;


        public UdpDriver(NmeaDriverConfig config)
        {
            _config = config;

            foreach(var d in _config.Devices)
            {
                var merged = Merge(d, _config);
                var dev = new NmeaUdpDevice(merged, _config.Nmea); ;
                dev.OnStatusChanged += (s) => { var h = OnDeviceStatusChanged; if (h != null) h(s, merged.Name); };
                dev.OnSentence += (s) => { var h = OnSentence; if (h != null) h(s); };
                _devices[merged.Name] = dev;
            }
        }

        private static NmeaDeviceConfig Merge(NmeaDeviceConfig device, NmeaDriverConfig root)
        {
            return new NmeaDeviceConfig
            {
                Name = device.Name,
                Host = string.IsNullOrWhiteSpace(device.Host) ? null : device.Host, 
                Port = device.Port == 0 ? 10110 : device.Port,
                ServiceIntervalMs = device.ServiceIntervalMs == 0 ? 1000 : device.ServiceIntervalMs,
                HeartbeatTimeoutMs = device.HeartbeatTimeoutMs == 0 ? 5000 : device.HeartbeatTimeoutMs,
                Reconnect = device.Reconnect ?? root.DefaultReconnect ?? new ReconnectPolicy(),
                Socket = device.Socket ?? root.DefaultSocket ?? new SocketSettings()
            };
        }

        public Task StartAllAsync(CancellationToken ct = default(CancellationToken))
        {
            var tasks = _devices.Values.Select(d => d.StartAsync(ct)).ToArray();
            return Task.WhenAll(tasks);
        }

        public Task StopAllAsync()
        {
            var tasks = _devices.Values.Select(d => d.StopAsync()).ToArray();
            return Task.WhenAll(tasks);
        }

        public void Dispose()
        {
            try { StopAllAsync().GetAwaiter().GetResult(); } catch { }
            foreach (var d in _devices.Values) { try { d.Dispose(); } catch { } }
            _devices.Clear();
        }

    }
}
