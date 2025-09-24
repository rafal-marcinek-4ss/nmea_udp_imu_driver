using NMEA_TCPIP_DRIVER.Config;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Runtime.Remoting.Messaging;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace NMEA_TCPIP_DRIVER.NMEA
{

    public enum NmeaDeviceStatus { Disconnected, Connecting, Connected, Faulted }

    public sealed class NmeaUdpDevice : IDisposable
    {
        private readonly NmeaDeviceConfig _cfg;
        private readonly NmeaSettings _nmea;

        private CancellationTokenSource _cts;
        private Task _loopTask;
        private Task _serviceTask;

        private readonly ConcurrentQueue<NmeaSentence> _outgoing = new ConcurrentQueue<NmeaSentence>();
        private readonly object _stateLock = new object();
        private NmeaDeviceStatus _status = NmeaDeviceStatus.Disconnected;
        private DateTimeOffset _lastReceive = DateTimeOffset.MinValue;

        public event Action<NmeaDeviceStatus> OnStatusChanged;
        public event Action<NmeaSentence> OnSentence;

        public string Name { get { return _cfg.Name; } }

        public NmeaUdpDevice(NmeaDeviceConfig cfg, NmeaSettings nmea)
        {
            _cfg = cfg;
            _nmea = nmea;
        }

        public Task StartAsync(CancellationToken ct = default(CancellationToken))
        {
            if (_loopTask != null) return Task.CompletedTask;
            _cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            _loopTask = Task.Run(() => RunAsync(_cts.Token));
            _serviceTask = Task.Run(() => ServiceLoopAsync(_cts.Token));
            return Task.CompletedTask;
        }

        public async Task StopAsync()
        {
            if (_cts == null) return;
            try { _cts.Cancel(); } catch { }
            if (_loopTask != null) await Task.WhenAll(Helpers.Quiet(_loopTask), Helpers.Quiet(_serviceTask));
            _loopTask = null;
            _serviceTask = null;
            SetStatus(NmeaDeviceStatus.Disconnected);
        }

        public void Dispose()
        {
            try { StopAsync().GetAwaiter().GetResult(); } catch { }
        }

        private async Task RunAsync(CancellationToken ct)
        {
            var reconnect = _cfg.Reconnect;
            var delay = TimeSpan.FromMilliseconds(Math.Max(100, reconnect.InitialDelayMs));
            var maxDelay = TimeSpan.FromMilliseconds(Math.Max(reconnect.InitialDelayMs, reconnect.MaxDelayMs));
            var rnd = new Random();

            while (!ct.IsCancellationRequested)
            {
                UdpClient client = null;
                try
                {
                    SetStatus(NmeaDeviceStatus.Connecting);

                    IPAddress localIp = IPAddress.Any;

                    if (!string.IsNullOrWhiteSpace(_cfg.Socket.LocalAddress))
                    {
                        IPAddress tmp;
                        if (IPAddress.TryParse(_cfg.Socket.LocalAddress, out tmp)) localIp = tmp;
                        else
                        {
                            var he = Dns.GetHostEntry(_cfg.Socket.LocalAddress);
                            localIp = he.AddressList.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork) ?? IPAddress.Any;
                        }
                    }


                    var localEp = new IPEndPoint(localIp, _cfg.Port);
                    client = new UdpClient(localEp);
                    client.Client.ReceiveTimeout = _cfg.Socket.ReceiveTimeoutMs;
                    client.Client.SendTimeout = _cfg.Socket.SendTimeoutMs;

                    IPAddress expectedSenderIp = null;
                    if (!string.IsNullOrEmpty(_cfg.Host))
                    {
                        IPAddress ip;
                        if (IPAddress.TryParse(_cfg.Host, out ip)) expectedSenderIp = ip;
                        else
                        {
                            try
                            {
                                var he = await Dns.GetHostEntryAsync(_cfg.Host).ConfigureAwait(false);
                                expectedSenderIp = he.AddressList.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork) ?? he.AddressList.FirstOrDefault();
                            }
                            catch (Exception rex)
                            {

                            }
                        }
                    }

                    _lastReceive = DateTimeOffset.UtcNow;
                    delay = TimeSpan.FromMilliseconds(Math.Max(100, reconnect.InitialDelayMs));
                    SetStatus(NmeaDeviceStatus.Connected);

                    while (!ct.IsCancellationRequested)
                    {
                        var recvTask = client.ReceiveAsync();
                        var completed = await Task.WhenAny(recvTask, Task.Delay(_cfg.Socket.ReceiveTimeoutMs, ct)).ConfigureAwait(false);

                        if (completed != recvTask)
                        {
                            continue;
                        }

                        UdpReceiveResult res;
                        try { res = recvTask.Result; }
                        catch (AggregateException aex) { }
                        catch (Exception ex) { }


                        //_lastReceive = DateTimeOffset.UtcNow;

                        if (expectedSenderIp != null && !res.RemoteEndPoint.Address.Equals(expectedSenderIp))
                            continue;

                        bool anyAccepted = false;
                        var lines = ExtractNmeaSentences(res.Buffer);
                        foreach(var line in lines)
                        {
                            if (line[0] != '$' && line[0] != '!') continue;
                            
                            string talker, type;
                            bool ok = Helpers.ValidateCheckSum(line, out talker, out type);
                            if (!ok && !_nmea.EmitInvalid) continue;

                            var snt = new NmeaSentence
                            {
                                DeviceName = Name,
                                Timestamp = DateTimeOffset.UtcNow,
                                Raw = line,
                                ChecksumValid = ok,
                                Talker = talker,
                                Type = type
                            };


                            _outgoing.Enqueue(snt);
                            anyAccepted = true;
                        }

                        if (anyAccepted)
                        {
                            _lastReceive = DateTimeOffset.UtcNow;

                            if (_status != NmeaDeviceStatus.Connected)
                                SetStatus(NmeaDeviceStatus.Connected);
                        }
                    }

                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    SetStatus(NmeaDeviceStatus.Faulted);
                }
                finally
                {
                    try { if (client != null) client.Close(); } catch { }
                }

                if (!ct.IsCancellationRequested)
                {
                    SetStatus(NmeaDeviceStatus.Disconnected);
                    var jitter = TimeSpan.FromMilliseconds(rnd.Next(0, Math.Max(0, _cfg.Reconnect.JitterMs)));
                    var toWait = delay + jitter;
                    await Task.Delay(toWait, ct).ConfigureAwait(false);
                    var next = TimeSpan.FromMilliseconds(delay.TotalMilliseconds * _cfg.Reconnect.Multiplier);
                    delay = next <= maxDelay ? next : maxDelay;
                }

            }
        }

        private static IEnumerable<string> SafeAsciiLine(byte[] buffer)
        {
            if (buffer == null || buffer.Length == 0) yield break;

            var s = Encoding.ASCII.GetString(buffer);
            s = s.Replace("\r\n", "\n").Replace("\r", "\n");

            var parts = s.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);

            foreach (var p in parts)
            {
                var line = p.Trim();
                if (line.Length == 0) continue;
                yield return line;
            }
        }

        private static IEnumerable<string> ExtractNmeaSentences(byte[] buffer)
        {
            if (buffer == null || buffer.Length == 0) yield break;

            var s = Encoding.ASCII.GetString(buffer);
            var sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '\r' || c == '\n' || (c >= 0x20 && c <= 0x7E))
                    sb.Append(c);
            }
            var cleaned = sb.ToString();
            var rx = new Regex(@"(?:(?:\$|!)[^\r\n\$]*?\*[0-9A-Fa-f]{2})", RegexOptions.Compiled);
            var m = rx.Match(cleaned);
            while (m.Success)
            {
                var sentence = m.Value.Trim();

                if (sentence.Length > 0)
                    yield return sentence;
                m = m.NextMatch();
            }
        }

        private async Task ServiceLoopAsync(CancellationToken ct)
        {
            var interval = TimeSpan.FromMilliseconds(Math.Max(200, _cfg.ServiceIntervalMs));
            var sw = Stopwatch.StartNew();
            while (!ct.IsCancellationRequested)
            {
                var emitted = 0;
                NmeaSentence sentence;

                while (emitted < 200 && _outgoing.TryDequeue(out sentence))
                {
                    try { var h = OnSentence; if (h != null) h(sentence); }
                    catch (Exception ex) { }
                    emitted++;
                }

                if(_status == NmeaDeviceStatus.Connected)
                {
                    var silence = DateTimeOffset.UtcNow - _lastReceive;
                    if (silence.TotalMilliseconds > _cfg.HeartbeatTimeoutMs)
                    {
                        SetStatus(NmeaDeviceStatus.Disconnected);
                    }
                }

                var toWait = interval - sw.Elapsed;
                if (toWait < TimeSpan.Zero) toWait = TimeSpan.Zero;
                await Task.Delay(toWait, ct).ConfigureAwait(false);
                sw.Restart();
            }
        }

        private void SetStatus(NmeaDeviceStatus s)
        {
            lock (_stateLock)
            {
                if (_status == s) return;
                _status = s;
            }
            try { var h = OnStatusChanged; if (h != null) h(s); }
            catch (Exception ex) { Console.WriteLine(ex); };
        }
    }
    
    
}
