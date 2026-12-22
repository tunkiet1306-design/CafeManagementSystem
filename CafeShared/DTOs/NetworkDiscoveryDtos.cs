namespace CafeShared.DTOs
{
    /// <summary>
    /// Giao thức khám phá máy chủ tự động trong mạng nội bộ (UDP LAN Auto-Discovery - chuẩn NT106).
    /// </summary>
    public static class UdpDiscoveryConstants
    {
        public const int DefaultPort = 5001;
        public const string RequestMagic = "THE_UIT_COFFEE_DISCOVER_V1";
        public const string ResponseMagic = "THE_UIT_COFFEE_DISCOVER_V1_ACK";
    }

    public sealed class UdpDiscoveryRequest
    {
        public string Magic { get; set; } = UdpDiscoveryConstants.RequestMagic;
        public string RequestId { get; set; } = string.Empty;
        public long ClientSentUtcTicks { get; set; }
    }

    public sealed class UdpDiscoveryResponse
    {
        public string Magic { get; set; } = UdpDiscoveryConstants.ResponseMagic;
        public string RequestId { get; set; } = string.Empty;
        public string ServerId { get; set; } = string.Empty;
        public string ServiceName { get; set; } = "The UIT Coffee Server";
        public string MachineName { get; set; } = string.Empty;
        public string Environment { get; set; } = string.Empty;
        public string IpAddress { get; set; } = "127.0.0.1";
        public List<string> CandidateIps { get; set; } = new();
        public int HttpPort { get; set; } = 5000;
        public string BaseUrl { get; set; } = "http://127.0.0.1:5000";
        public string SignalRPath { get; set; } = "/cafehub";
        public string HealthStatus { get; set; } = "Healthy";
        public string DatabaseStatus { get; set; } = "Connected";
        public DateTime ServerTimeUtc { get; set; }
    }
}
