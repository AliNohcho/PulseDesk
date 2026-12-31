using System;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading.Tasks;
using PulseDesk.Models;

namespace PulseDesk.Services
{
    public class NetworkTelemetryService
    {
        private NetworkInterface _cachedNic;
        private string _cachedAdapterName = "";
        private string _cachedLocalIp = "";
        private DateTime _lastNicRefresh = DateTime.MinValue;
        private string _activeId;
        private long _prevRx;
        private long _prevTx;
        private long _sessionRxBytes;
        private long _sessionTxBytes;
        private DateTime _prevTime = DateTime.MinValue;
        private long? _lastPingMs;
        private DateTime _lastPingAt = DateTime.MinValue;
        private bool _pingInFlight;
        private readonly NetworkStats _reusableStats = new NetworkStats();

        public NetworkStats Collect(bool includePing)
        {
            var stats = _reusableStats;
            stats.IsConnected = false;
            stats.AdapterName = "";
            stats.LocalIp = "";
            stats.DownloadBytesPerSec = 0;
            stats.UploadBytesPerSec = 0;
            stats.PingMs = _lastPingMs;
            stats.SessionRxBytes = _sessionRxBytes;
            stats.SessionTxBytes = _sessionTxBytes;

            try
            {
                var now = DateTime.UtcNow;
                if (_cachedNic == null || (now - _lastNicRefresh).TotalSeconds >= 5.0 ||
                    _cachedNic.OperationalStatus != OperationalStatus.Up)
                {
                    _cachedNic = SelectActiveAdapter(out _cachedLocalIp);
                    _cachedAdapterName = _cachedNic != null ? _cachedNic.Name : "";
                    _lastNicRefresh = now;
                }

                if (_cachedNic != null)
                {
                    stats.IsConnected = true;
                    stats.AdapterName = _cachedAdapterName;
                    stats.LocalIp = _cachedLocalIp;

                    var ipStats = _cachedNic.GetIPStatistics();
                    long rx = ipStats.BytesReceived;
                    long tx = ipStats.BytesSent;

                    if (_activeId == _cachedNic.Id && _prevTime != DateTime.MinValue)
                    {
                        double sec = (now - _prevTime).TotalSeconds;
                        if (sec > 0.1)
                        {
                            long dRx = rx >= _prevRx ? rx - _prevRx : 0;
                            long dTx = tx >= _prevTx ? tx - _prevTx : 0;
                            stats.DownloadBytesPerSec = dRx / sec;
                            stats.UploadBytesPerSec = dTx / sec;
                            _sessionRxBytes += dRx;
                            _sessionTxBytes += dTx;
                            stats.SessionRxBytes = _sessionRxBytes;
                            stats.SessionTxBytes = _sessionTxBytes;
                        }
                    }

                    _activeId = _cachedNic.Id;
                    _prevRx = rx;
                    _prevTx = tx;
                    _prevTime = now;
                }
            }
            catch
            {
                _cachedNic = null;
            }

            if (includePing && stats.IsConnected)
                MaybeTriggerPing();

            return stats;
        }

        private void MaybeTriggerPing()
        {
            var now = DateTime.UtcNow;
            if (_pingInFlight || (now - _lastPingAt).TotalSeconds < 5.0)
                return;

            _pingInFlight = true;
            _lastPingAt = now;
            Task.Run(delegate
            {
                try
                {
                    using (var ping = new Ping())
                    {
                        var reply = ping.Send("1.1.1.1", 1000);
                        if (reply != null && reply.Status == IPStatus.Success)
                            _lastPingMs = reply.RoundtripTime;
                        else
                            _lastPingMs = null;
                    }
                }
                catch
                {
                    _lastPingMs = null;
                }
                finally
                {
                    _pingInFlight = false;
                }
            });
        }

        private static NetworkInterface SelectActiveAdapter(out string selectedIp)
        {
            selectedIp = "";
            NetworkInterface fallback = null;
            string fallbackIp = "";

            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up)
                    continue;
                if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                    nic.NetworkInterfaceType == NetworkInterfaceType.Tunnel)
                    continue;

                string desc = (nic.Description ?? "").ToLowerInvariant();
                string name = (nic.Name ?? "").ToLowerInvariant();
                if (desc.Contains("vmware") || desc.Contains("virtualbox") ||
                    desc.Contains("hyper-v") || desc.Contains("vethernet") ||
                    name.Contains("vmnet") || desc.Contains("wsl"))
                    continue;

                bool hasGw;
                string ip = GetLocalIPv4AndGateway(nic, out hasGw);
                if (hasGw && !string.IsNullOrEmpty(ip))
                {
                    selectedIp = ip;
                    return nic;
                }

                if (fallback == null && !string.IsNullOrEmpty(ip))
                {
                    fallback = nic;
                    fallbackIp = ip;
                }
            }
            selectedIp = fallbackIp;
            return fallback;
        }

        private static string GetLocalIPv4AndGateway(NetworkInterface nic, out bool hasGateway)
        {
            hasGateway = false;
            try
            {
                var props = nic.GetIPProperties();
                hasGateway = props.GatewayAddresses != null && props.GatewayAddresses.Count > 0;
                foreach (var ua in props.UnicastAddresses)
                {
                    if (ua.Address.AddressFamily == AddressFamily.InterNetwork)
                        return ua.Address.ToString();
                }
            }
            catch { }
            return "";
        }
    }
}
