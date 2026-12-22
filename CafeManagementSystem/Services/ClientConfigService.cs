using System.Text.Json;

namespace CafeManagementSystem.Services
{
    public sealed class ClientConfigModel
    {
        public string ServerUrl { get; set; } = "http://localhost:5000";
    }

    public static class ClientConfigService
    {
        private const string DefaultLocalUrl = "http://localhost:5000";
        private static readonly JsonSerializerOptions _jsonOpts = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };

        private static string AppDirConfigPath => Path.Combine(AppContext.BaseDirectory, "client-config.json");

        private static string UserFallbackConfigPath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "TheUitCoffee",
            "client-config.json");

        public static string NormalizeUrl(string? rawUrl)
        {
            string url = (rawUrl ?? string.Empty).Trim().TrimEnd('/');
            if (string.IsNullOrWhiteSpace(url))
                return DefaultLocalUrl;

            if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                bool isLocal = url.StartsWith("localhost", StringComparison.OrdinalIgnoreCase)
                               || url.StartsWith("127.", StringComparison.OrdinalIgnoreCase)
                               || url.StartsWith("192.168.", StringComparison.OrdinalIgnoreCase)
                               || url.StartsWith("10.", StringComparison.OrdinalIgnoreCase);

                url = (isLocal ? "http://" : "https://") + url;
            }

            return url.TrimEnd('/');
        }

        public static string LoadServerUrl()
        {
            foreach (var path in new[] { AppDirConfigPath, UserFallbackConfigPath })
            {
                try
                {
                    if (!File.Exists(path)) continue;
                    string json = File.ReadAllText(path);
                    var cfg = JsonSerializer.Deserialize<ClientConfigModel>(json, _jsonOpts);
                    if (!string.IsNullOrWhiteSpace(cfg?.ServerUrl))
                        return NormalizeUrl(cfg.ServerUrl);
                }
                catch { }
            }

            return DefaultLocalUrl;
        }

        public static void SaveServerUrl(string rawUrl)
        {
            string normalized = NormalizeUrl(rawUrl);
            string json = JsonSerializer.Serialize(new ClientConfigModel { ServerUrl = normalized }, _jsonOpts);

            try
            {
                File.WriteAllText(AppDirConfigPath, json);
                return;
            }
            catch { }

            try
            {
                string? dir = Path.GetDirectoryName(UserFallbackConfigPath);
                if (!string.IsNullOrWhiteSpace(dir))
                    Directory.CreateDirectory(dir);
                File.WriteAllText(UserFallbackConfigPath, json);
            }
            catch { }
        }
    }
}
