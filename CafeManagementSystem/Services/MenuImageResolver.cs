using System.Collections.Concurrent;

namespace CafeManagementSystem.Services
{
    internal static class MenuImageResolver
    {
        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(6) };
        private static readonly ConcurrentDictionary<string, byte[]> Cache = new(StringComparer.OrdinalIgnoreCase);

        public static async Task<byte[]?> ResolveAsync(string hinhAnh, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(hinhAnh)) return null;

            string key = hinhAnh.Trim();
            if (Cache.TryGetValue(key, out var cached)) return cached;

            var bytes = await LoadAsync(key, cancellationToken);
            if (bytes is { Length: > 0 })
                Cache.TryAdd(key, bytes);

            return bytes;
        }

        private static async Task<byte[]?> LoadAsync(string hinhAnh, CancellationToken cancellationToken)
        {
            if (Uri.TryCreate(hinhAnh, UriKind.Absolute, out var uri)
                && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
            {
                try
                {
                    return await Http.GetByteArrayAsync(uri, cancellationToken);
                }
                catch (HttpRequestException)
                {
                    return null;
                }
                catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    return null;
                }
            }

            string baseDir = AppContext.BaseDirectory;
            string[] localCandidates =
            {
                hinhAnh,
                Path.Combine(baseDir, hinhAnh),
                Path.Combine(baseDir, "Images", hinhAnh),
                Path.Combine(baseDir, "Images", "Menu", hinhAnh),
                Path.Combine(baseDir, "Assets", hinhAnh)
            };

            foreach (string path in localCandidates)
            {
                if (!File.Exists(path)) continue;

                try
                {
                    return await File.ReadAllBytesAsync(path, cancellationToken);
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            }

            string serverBase = AppSession.ServerUrl.TrimEnd('/');
            if (!Uri.TryCreate(serverBase, UriKind.Absolute, out var serverUri)
                || (serverUri.Scheme != Uri.UriSchemeHttp && serverUri.Scheme != Uri.UriSchemeHttps))
                return null;

            string safeRel = hinhAnh.TrimStart('/').Replace('\\', '/');
            string[] serverUrls =
            {
                $"{serverBase}/images/menu/{safeRel}",
                $"{serverBase}/images/{safeRel}"
            };

            foreach (string url in serverUrls)
            {
                try
                {
                    using var response = await Http.GetAsync(url, cancellationToken);
                    string? contentType = response.Content.Headers.ContentType?.MediaType;
                    if (response.IsSuccessStatusCode
                        && contentType?.StartsWith("image/", StringComparison.OrdinalIgnoreCase) == true)
                        return await response.Content.ReadAsByteArrayAsync(cancellationToken);
                }
                catch (HttpRequestException)
                {
                }
                catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                }
            }

            return null;
        }
    }
}
