using System.Net;
using System.Net.Http;
using PCL.Core.App;

namespace PCL.Network;

public static class RequestSigning
{
    internal static string SecretCdnSign(string urlWithMark)
    {
        if (!urlWithMark.EndsWithF("{CDN}"))
            return urlWithMark;
        return urlWithMark.Replace("{CDN}", "").Replace(" ", "%20");
    }
    
    /// <summary>
    ///     设置 Headers 的 UA、Referer。
    /// </summary>
    internal static void SecretHeadersSign(string url, ref HttpRequestMessage client, bool useBrowserUserAgent = false,
        string customUserAgent = "")
    {
        client.Version = HttpVersion.Version20;
        client.VersionPolicy = HttpVersionPolicy.RequestVersionOrLower;

        var hasUri = Uri.TryCreate(url, UriKind.Absolute, out var parsedUri);

        if (hasUri
            && (parsedUri.Host == "api.curseforge.com"
                || parsedUri.Host == "edge.forgecdn.net"
                || parsedUri.Host == "mediafilez.forgecdn.net"))
        {
            client.Headers.Add("x-api-key", Secrets.CurseForgeAPIKey);
        }

        // 分支说明：assets1.xboxlive.cn（基岩版 GDK 直链所在 CDN）的防盗链会**拒绝任何带
        // User-Agent 的请求**（403），实测不发 UA 才能 200。这是该 CDN 的服务器策略，
        // 所以对这个域名跳过 UA 设置；其它域名保持原有逻辑不受影响。
        if (hasUri && parsedUri.Host.Contains("xboxlive.cn", StringComparison.OrdinalIgnoreCase))
            return;

        var userAgent = !string.IsNullOrEmpty(customUserAgent)
            ? customUserAgent
            : useBrowserUserAgent
                ? $"PCL2/{ModBase.upstreamVersion}.{ModBase.versionBranchCode} PCLCE/{ModBase.versionStandardCode} Mozilla/5.0 AppleWebKit/537.36 (KHTML, like Gecko) Chrome/136.0.0.0 Safari/537.36 Edg/136.0.0.0"
                : $"PCL2/{ModBase.upstreamVersion}.{ModBase.versionBranchCode} PCLCE/{ModBase.versionStandardCode}";
        client.Headers.Add("User-Agent", userAgent);
    }
}