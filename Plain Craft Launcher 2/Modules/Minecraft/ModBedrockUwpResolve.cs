using System.IO;
using System.Net;
using System.Text.RegularExpressions;

namespace PCL;

/// <summary>
///     把 UWP 版本的 Update ID 解析成下载直链。<br/>
///     分支说明（技术来源：LeviLauncher 的实现思路）：<br/>
///     · 微软 Windows Update 的 SOAP 接口 <c>GetExtendedUpdateInfo2</c> 能把
///       Update ID（ReleaseId）换成带签名的 CDN 下载链接。<br/>
///     · 之前用 <c>UpdateSession</c> 会一直返回 InvalidSecurity —— 正确的方法是
///       <c>GetExtendedUpdateInfo2</c>，且必须带
///       <c>WindowsUpdateTicketsToken</c>（TicketType=AAD）与
///       <c>Windows-Update-Agent</c> 的 User-Agent。<br/>
///     · 返回的链接带时效签名，用前要现取；HTML 里的 &amp;amp; 必须解码成 &amp;。<br/>
///     · 只取 <c>tlu.dl.delivery.mp.microsoft.com</c> 上的链接 —— 那是游戏本体载荷，
///       同响应里其它链接可能是辅助文件。
/// </summary>
internal static class ModBedrockUwpResolve
{
    /// <summary>
    ///     FE3 交付服务地址。<br/>
    ///     分支说明：必须使用 <c>/secured</c> 路径，这是 Windows 更新客户端实际使用的地址；
    ///     不带 <c>/secured</c> 的旧地址对部分（尤其是较旧的）UWP 包会返回错误或空结果。
    /// </summary>
    private const string UpdateEndpoint =
        "https://fe3.delivery.mp.microsoft.com/ClientWebService/client.asmx/secured";

    /// <summary>
    ///     设备属性。<br/>
    ///     分支说明：FE3 的 <c>GetExtendedUpdateInfo2</c> 要求带 <c>deviceAttributes</c>，
    ///     缺少它时部分旧版本无法返回下载链接。内容与 Windows 更新客户端一致。
    /// </summary>
    private const string DeviceAttributes =
        "<deviceAttributes>E:BranchReadinessLevel=CBB&amp;OSArchitecture=AMD64&amp;App=WU&amp;" +
        "InstallationType=Client&amp;AppVer=10.0.17134.471&amp;OSVersion=10.0.17134.472&amp;" +
        "DeviceFamily=Windows.Desktop</deviceAttributes>";

    /// <summary>Windows Update 客户端的 UA，SOAP 接口认这个。</summary>
    private const string WindowsUpdateAgentUa =
        "Windows-Update-Agent/10.0.19041.2546 Client-Protocol/1.81";

    /// <summary>
    ///     用 Update ID 换取下载直链。<br/>
    ///     失败返回 null（日志里会有原因）。
    /// </summary>
    public static async Task<string?> ResolveDownloadUrlAsync(string updateId)
    {
        try
        {
            if (!Regex.IsMatch(updateId, @"^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$"))
            {
                ModBase.Log($"[Bedrock] 无效的 Update ID：{updateId}", ModBase.LogLevel.Debug);
                return null;
            }

            var now = DateTime.UtcNow;
            var created = now.ToString("yyyy-MM-ddTHH:mm:ssZ");
            var expires = now.AddMinutes(5).ToString("yyyy-MM-ddTHH:mm:ssZ");
            var msgId = "urn:uuid:" + Guid.NewGuid();

            var body =
                "<s:Envelope xmlns:s=\"http://www.w3.org/2003/05/soap-envelope\" " +
                "xmlns:a=\"http://www.w3.org/2005/08/addressing\" " +
                "xmlns:u=\"http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-utility-1.0.xsd\">" +
                "<s:Header>" +
                "<a:Action s:mustUnderstand=\"1\">http://www.microsoft.com/SoftwareDistribution/Server/ClientWebService/GetExtendedUpdateInfo2</a:Action>" +
                $"<a:MessageID>{msgId}</a:MessageID>" +
                $"<a:To>{UpdateEndpoint}</a:To>" +
                "<o:Security s:mustUnderstand=\"1\" xmlns:o=\"http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-secext-1.0.xsd\">" +
                $"<u:Timestamp><u:Created>{created}</u:Created><u:Expires>{expires}</u:Expires></u:Timestamp>" +
                "<t:WindowsUpdateTicketsToken xmlns:t=\"http://schemas.microsoft.com/msus/2014/10/WindowsUpdateAuthorization\" u:id=\"ClientMSA\">" +
                "<t:TicketType Name=\"AAD\" Version=\"1.0\" Policy=\"MBI_SSL\"/>" +
                "</t:WindowsUpdateTicketsToken></o:Security></s:Header>" +
                "<s:Body><GetExtendedUpdateInfo2 xmlns=\"http://www.microsoft.com/SoftwareDistribution/Server/ClientWebService\">" +
                "<protocolVersion>1.81</protocolVersion>" +
                "<updateIDs><UpdateIdentity>" +
                $"<UpdateID>{updateId}</UpdateID><RevisionNumber>1</RevisionNumber>" +
                "</UpdateIdentity></updateIDs>" +
                "<infoTypes><XmlUpdateFragmentType>FileUrl</XmlUpdateFragmentType></infoTypes>" +
                DeviceAttributes +
                "</GetExtendedUpdateInfo2></s:Body></s:Envelope>";

            var request = (HttpWebRequest)WebRequest.Create(UpdateEndpoint);
            request.Method = "POST";
            request.ContentType = "application/soap+xml; charset=utf-8";
            request.UserAgent = WindowsUpdateAgentUa;
            request.Timeout = 60000;

            var bytes = System.Text.Encoding.UTF8.GetBytes(body);
            request.ContentLength = bytes.Length;
            var rs = request.GetRequestStream();
            using (rs)
                await rs.WriteAsync(bytes, 0, bytes.Length).ConfigureAwait(false);

            string responseText;
            using (var response = (HttpWebResponse)await request.GetResponseAsync().ConfigureAwait(false))
            using (var reader = new StreamReader(response.GetResponseStream(), System.Text.Encoding.UTF8))
                responseText = await reader.ReadToEndAsync().ConfigureAwait(false);

            // 从响应里挑下载链：优先 tlu.dl（游戏本体载荷），退而求其次 dl.delivery 源。
            // 分支说明：部分旧版本的响应里只有 dl.delivery.mp.microsoft.com 的链接，
            // 只认 tlu.dl 会导致这些旧版本无法解析。
            string? selected = null;
            foreach (Match m in Regex.Matches(responseText, "<Url>([^<]+)</Url>"))
            {
                var url = DecodeHtmlEntities(m.Groups[1].Value.Trim());
                if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) continue;
                if (uri.Scheme != "http" && uri.Scheme != "https") continue;
                if (!uri.Host.Contains("delivery.mp.microsoft.com", StringComparison.OrdinalIgnoreCase)) continue;

                if (uri.Host.Contains("tlu.dl.delivery.mp.microsoft.com", StringComparison.OrdinalIgnoreCase))
                {
                    ModBase.Log($"[Bedrock] Update ID 已解析出下载链（tlu.dl）：{uri.Host}");
                    return url;
                }

                selected ??= url;
            }

            if (selected is not null)
            {
                var host = Uri.TryCreate(selected, UriKind.Absolute, out var u2) ? u2.Host : "";
                ModBase.Log($"[Bedrock] Update ID 已解析出下载链（dl.delivery）：{host}");
                return selected;
            }

            ModBase.Log("[Bedrock] SOAP 响应里没找到 delivery.mp.microsoft.com 下载链接", ModBase.LogLevel.Debug);
            return null;
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, $"[Bedrock] 解析 Update ID 失败：{updateId}", ModBase.LogLevel.Debug);
            return null;
        }
    }

    /// <summary>解码 HTML 实体（&amp;amp; → &amp; 等）。</summary>
    private static string DecodeHtmlEntities(string s) =>
        s.Replace("&amp;amp;", "&")
         .Replace("&amp;lt;", "<")
         .Replace("&amp;gt;", ">")
         .Replace("&amp;quot;", "\"")
         .Replace("&amp;#39;", "'")
         .Replace("&amp;", "&");
}