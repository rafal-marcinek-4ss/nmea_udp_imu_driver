using NMEA_TCPIP_DRIVER.Config;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.IO;
using NMEA_TCPIP_DRIVER.UDP;
using System.Threading;
using NMEA_TCPIP_DRIVER.DataHandler;

namespace NMEA_TCPIP_DRIVER
{
    internal class Program
    {
        static void Main(string[] args)
        {
            var json = File.ReadAllText("config.json");
            var cfg = NmeaDriverConfig.FromJson(json);

            var descriptors = cfg.Devices.Select(d => new DeviceDescriptor
            {
                Name = d.Name,
                Host = d.Host,
                Port = d.Port
            }).ToList();
           
            using (var driver = new UdpDriver(cfg))
            {
                driver.OnDeviceStatusChanged += (status, name) => Console.WriteLine(name + " -> " + status);


                var handler = new DataHandler.DataHandler(
                    descriptors: descriptors,
                    subscribe: h => driver.OnSentence += h,
                    tickMs: 1000);

                handler.Start();




                var cts = new CancellationTokenSource();
                Console.CancelKeyPress += (o, e) => { e.Cancel = true; cts.Cancel(); };

                driver.StartAllAsync(cts.Token).GetAwaiter().GetResult();
                try { Task.Delay(Timeout.Infinite, cts.Token).GetAwaiter().GetResult(); } catch { }
                driver.StopAllAsync().GetAwaiter().GetResult();
            }


        }
    }
}
