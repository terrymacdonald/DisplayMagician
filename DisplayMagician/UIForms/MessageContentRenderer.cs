using Markdig;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace DisplayMagician.UIForms
{
    internal static class MessageContentRenderer
    {
        private const string MediaHost = "displaymagician-message-media.invalid";
        private static readonly NLog.Logger logger = NLog.LogManager.GetCurrentClassLogger();
        private static readonly Regex PublishedImage = new Regex(
            @"(?<![\w:/.-])(?:https://sync\.displaymagician\.com)?/sync/media/(?<hash>[a-f0-9]{64})\.(?<extension>png|jpe?g|gif|webp)(?![\w/?#])",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex CachedImage = new Regex(
            @"^/(?<hash>[a-f0-9]{64})\.(?<extension>png|jpg|gif|webp)$",
            RegexOptions.CultureInvariant);
        private static readonly MarkdownPipeline MarkdownPipeline = new MarkdownPipelineBuilder().UseAdvancedExtensions().Build();

        internal static async Task InitializeAsync(WebView2 view)
        {
            await view.EnsureCoreWebView2Async();
            CoreWebView2 browser = view.CoreWebView2;
            browser.Settings.IsScriptEnabled = false;
            browser.Settings.AreHostObjectsAllowed = false;
            browser.Settings.IsWebMessageEnabled = false;
            browser.Settings.AreDefaultScriptDialogsEnabled = false;
            browser.Settings.AreDefaultContextMenusEnabled = false;
            browser.Settings.AreDevToolsEnabled = false;

            browser.NavigationStarting += (_, args) =>
            {
                // NavigateToString uses about:blank as its document URL.
                if (string.Equals(args.Uri, "about:blank", StringComparison.OrdinalIgnoreCase))
                    return;

                args.Cancel = true;
                if (args.IsUserInitiated)
                    OpenExternalLink(args.Uri);
            };
            browser.FrameNavigationStarting += (_, args) => args.Cancel = true;
            browser.NewWindowRequested += (_, args) =>
            {
                args.Handled = true;
                if (args.IsUserInitiated)
                    OpenExternalLink(args.Uri);
            };
            browser.LaunchingExternalUriScheme += (_, args) => args.Cancel = true;
            browser.DownloadStarting += (_, args) => args.Cancel = true;
            browser.PermissionRequested += (_, args) => args.State = CoreWebView2PermissionState.Deny;

            browser.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All, CoreWebView2WebResourceRequestSourceKinds.All);
            browser.WebResourceRequested += async (_, args) =>
            {
                if (string.Equals(args.Request.Uri, "about:blank", StringComparison.OrdinalIgnoreCase))
                    return;

                args.Response = browser.Environment.CreateWebResourceResponse(null, 403, "Blocked", "");
                if (args.ResourceContext != CoreWebView2WebResourceContext.Image || args.Request.Method != "GET")
                    return;

                if (!Uri.TryCreate(args.Request.Uri, UriKind.Absolute, out Uri address) ||
                    address.Scheme != Uri.UriSchemeHttps || address.Host != MediaHost || !address.IsDefaultPort ||
                    address.UserInfo.Length != 0 || address.Query.Length != 0)
                    return;

                Match match = CachedImage.Match(address.AbsolutePath);
                if (!match.Success)
                    return;

                CoreWebView2Deferral deferral = args.GetDeferral();
                using CancellationTokenSource timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                string fileName = address.AbsolutePath[1..];
                try
                {
                    var image = await new ControlServicePipeClient().ReadMessageMediaAsync(fileName, timeout.Token);
                    if (image.HasValue)
                    {
                        string extension = match.Groups["extension"].Value;
                        string contentType = extension == "jpg" ? "image/jpeg" : "image/" + extension;
                        if (image.Value.ContentType == contentType &&
                            CryptographicOperations.FixedTimeEquals(SHA256.HashData(image.Value.Content), Convert.FromHexString(match.Groups["hash"].Value)))
                        {
                            image.Value.Content.Position = 0;
                            args.Response = browser.Environment.CreateWebResourceResponse(image.Value.Content,
                                200, "OK", $"Content-Type: {contentType}\r\nX-Content-Type-Options: nosniff");
                        }
                        else
                        {
                            image.Value.Content.Dispose();
                        }
                    }
                }
                catch (Exception ex) when (ex is IOException or TimeoutException or OperationCanceledException or FormatException or InvalidOperationException or System.Runtime.InteropServices.COMException)
                {
                    logger.Warn(ex, $"MessageContentRenderer/InitializeAsync: Could not serve the verified message image {fileName}.");
                }
                finally
                {
                    deferral.Complete();
                }
            };
        }

        internal static string CreateDocument(string content, string format)
        {
            string rewritten = PublishedImage.Replace(content, match =>
            {
                string hash = match.Groups["hash"].Value.ToLowerInvariant();
                string extension = match.Groups["extension"].Value.ToLowerInvariant();
                return $"https://{MediaHost}/{hash}.{(extension == "jpeg" ? "jpg" : extension)}";
            });
            string html = string.Equals(format, "html", StringComparison.OrdinalIgnoreCase)
                ? rewritten : Markdown.ToHtml(rewritten, MarkdownPipeline);

            return $"<!DOCTYPE html><html><head><meta charset='utf-8'>"
                + $"<meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'none'; img-src https://{MediaHost}; style-src 'unsafe-inline'; base-uri 'none'; form-action 'none'\">"
                + "<style>body{font-family:'Segoe UI',sans-serif;padding:20px;line-height:1.45;color:#1a1a1a;}"
                + "pre{background:#f4f4f4;padding:10px;overflow:auto;} code{font-family:Consolas,monospace;}"
                + "table{border-collapse:collapse;} th,td{border:1px solid #ddd;padding:6px 8px;} img{max-width:100%;}</style></head>"
                + $"<body>{html}</body></html>";
        }

        internal static void OpenExternalLink(string address)
        {
            if (!Uri.TryCreate(address, UriKind.Absolute, out Uri uri) || uri.Scheme != Uri.UriSchemeHttps
                || uri.Host == MediaHost || uri.UserInfo.Length != 0)
                return;

            try
            {
                using Process browser = Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception || ex is InvalidOperationException)
            {
                logger.Warn(ex, $"MessageContentRenderer/OpenExternalLink: Could not open {uri.GetLeftPart(UriPartial.Authority)} in the browser.");
            }
        }
    }
}
