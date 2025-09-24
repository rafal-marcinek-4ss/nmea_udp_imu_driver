using NMEA_TCPIP_DRIVER.NMEA;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace NMEA_TCPIP_DRIVER.DataHandler
{   


    public sealed class DeviceDescriptor
    {
        public string Name;
        public string Host;
        public int Port;
    }

    public sealed class DataHandler : IDisposable
    {
        private readonly ConcurrentDictionary<string, DeviceState> _states =
            new ConcurrentDictionary<string, DeviceState>();

        private readonly Dictionary<string, DeviceDescriptor> _byName;
        private readonly int _tickMs;

        private CancellationTokenSource _cts;
        private Task _loop;

        public DataHandler(IEnumerable<DeviceDescriptor> descriptors, Action<Action<NmeaSentence>> subscribe, int tickMs = 1000)
        {
            if (descriptors == null) throw new ArgumentNullException("descriptors");
            if (subscribe == null) throw new ArgumentNullException("subscribe");

            _byName = descriptors.ToDictionary(d => d.Name, StringComparer.Ordinal);
            _tickMs = Math.Max(200, tickMs);

            subscribe(HandleSentence);

        }

        private void HandleSentence (NmeaSentence s)
        {
            if (s == null || string.IsNullOrEmpty(s.DeviceName)) return;

            var st = _states.GetOrAdd(s.DeviceName, name => new DeviceState(name));
            st.UpdateFrom(s);
        }

        public void Start()
        {
            if (_loop != null) return;
            _cts = new CancellationTokenSource();
            _loop = Task.Run(() => LoopAsync(_cts.Token));
        }

        public async Task StopAsync()
        {
            if (_cts == null) return;
            try { _cts.Cancel(); } catch { }
            var t = _loop; _loop = null;
            if (t != null) { try { await t.ConfigureAwait(false); } catch { } }
            _cts.Dispose(); _cts = null;
        }

        public void Dispose() { try { StopAsync().GetAwaiter().GetResult(); } catch { } }

        private async Task LoopAsync(CancellationToken ct)
        {
            while ( !ct.IsCancellationRequested)
            {
                try
                {
                    foreach (var st in _states.Values.OrderBy(v => v.Name, StringComparer.Ordinal))
                    {
                        Console.WriteLine($"{st.Name} | {st.LastUpdate}");
                        Console.WriteLine($"PITCH: {st.Pitch} | ROLL: {st.Roll} | HEADING: {st.Heading}");
                    }
                }
                catch { }

                await Task.Delay(_tickMs, ct).ConfigureAwait(false);
            }

            
        }
    }
}
