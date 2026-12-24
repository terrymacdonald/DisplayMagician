using Markdig;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;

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

        // Single-document dialogs keep the empty text box visible until navigation succeeds or fails.
        internal static async Task ShowMarkdownAsync(WebView2 view, TextBoxBase fallback, string markdown, string fallbackText)
        {
            Form owner = view.FindForm();
            bool showingFallback = false;
            bool CanUpdate() => owner != null && !owner.IsDisposed && !owner.Disposing && owner.Visible && !showingFallback;

            void ShowFallback()
            {
                showingFallback = true;
                fallback.Text = fallbackText;
                fallback.Show();
                view.Hide();
            }

            try
            {
                string html = CreateDocument(markdown, "md");
                var navigate = await InitializeAsync(view);
                if (!CanUpdate())
                    return;

                view.CoreWebView2.ProcessFailed += (_, e) =>
                {
                    if (!CanUpdate() ||
                        e.ProcessFailedKind is not (CoreWebView2ProcessFailedKind.BrowserProcessExited or CoreWebView2ProcessFailedKind.RenderProcessExited))
                        return;

                    ShowFallback();
                    logger.Warn($"MessageContentRenderer/ShowMarkdownAsync: {view.Name} failed with {e.ProcessFailedKind} ({e.Reason}). Showing text.");
                };

                bool rendered = await navigate(html).WaitAsync(TimeSpan.FromSeconds(15));
                if (!CanUpdate())
                    return;

                if (rendered)
                {
                    view.Show();
                    fallback.Hide();
                }
                else
                {
                    ShowFallback();
                    logger.Warn($"MessageContentRenderer/ShowMarkdownAsync: Could not display Markdown in {view.Name}. Showing text.");
                }
            }
            catch (Exception ex)
            {
                if (!CanUpdate())
                    return;

                ShowFallback();
                logger.Warn(ex, $"MessageContentRenderer/ShowMarkdownAsync: Could not render Markdown in {view.Name}. Showing text.");
            }
        }

        internal static async Task<Func<string, Task<bool>>> InitializeAsync(WebView2 view)
        {
            await view.EnsureCoreWebView2Async().WaitAsync(TimeSpan.FromSeconds(15));
            CoreWebView2 browser = view.CoreWebView2;
            // Some WebView2 runtimes report NavigateToString as a data URL. Allow only the supplied document.
            string documentUri = null;
            bool navigationPending = false;
            ulong? navigationId = null;
            TaskCompletionSource<bool> navigation = null;
            int documentSequence = 0;
            browser.Settings.IsScriptEnabled = false;
            browser.Settings.AreHostObjectsAllowed = false;
            browser.Settings.IsWebMessageEnabled = false;
            browser.Settings.AreDefaultScriptDialogsEnabled = false;
            browser.Settings.AreDefaultContextMenusEnabled = false;
            browser.Settings.AreDevToolsEnabled = false;

            browser.NavigationStarting += (_, args) =>
            {
                bool isBlank = string.Equals(args.Uri, "about:blank", StringComparison.OrdinalIgnoreCase);
                if (navigationPending && !args.IsUserInitiated && (isBlank || string.Equals(args.Uri, documentUri, StringComparison.Ordinal)))
                {
                    navigationPending = false;
                    navigationId = args.NavigationId;
                    return;
                }
                if (isBlank)
                    return;

                args.Cancel = true;
                if (args.IsUserInitiated)
                    OpenExternalLink(args.Uri);
            };
            browser.NavigationCompleted += (_, args) =>
            {
                if (navigationId == args.NavigationId)
                {
                    navigationId = null;
                    navigation?.TrySetResult(args.IsSuccess);
                }
            };
            view.Disposed += (_, _) => navigation?.TrySetResult(false);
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
            browser.WebResourceRequested += (_, args) =>
            {
                if (string.Equals(args.Request.Uri, "about:blank", StringComparison.OrdinalIgnoreCase)
                    || (documentUri != null && string.Equals(args.Request.Uri, documentUri, StringComparison.Ordinal)))
                    return;

                args.Response = browser.Environment.CreateWebResourceResponse(null, 403, "Blocked", "");
                if (args.ResourceContext != CoreWebView2WebResourceContext.Image || args.Request.Method != "GET")
                    return;

                var image = ReadVerifiedImage(args.Request.Uri, Path.Combine(Program.AppMessagesPath, "media"));
                if (image.Bytes != null)
                {
                    args.Response = browser.Environment.CreateWebResourceResponse(new MemoryStream(image.Bytes, writable: false),
                        200, "OK", $"Content-Type: {image.ContentType}\r\nX-Content-Type-Options: nosniff");
                }
            };

            return html =>
            {
                navigation?.TrySetResult(false);
                var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                navigation = completion;
                navigationId = null;
                // A reselected message must have a distinct URI from any earlier navigation still in flight.
                html += $"\n<!-- Message document {++documentSequence} -->";
                documentUri = GetDocumentUri(html);
                navigationPending = true;
                try
                {
                    view.NavigateToString(html);
                }
                catch
                {
                    navigationPending = false;
                    completion.TrySetResult(false);
                    throw;
                }
                return completion.Task;
            };

            static string GetDocumentUri(string html) =>
                "data:text/html;charset=utf-8;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes(html));
        }

        internal static string CreateDocument(string content, string format)
        {
            string rewritten = PublishedImage.Replace(content, match =>
            {
                string fileName = DisplayMagician.Messaging.MessageSyncService.GetMediaFileName(
                    match.Groups["hash"].Value, "." + match.Groups["extension"].Value);
                return $"https://{MediaHost}/{fileName}";
            });
            string html = string.Equals(format, "html", StringComparison.OrdinalIgnoreCase)
                ? rewritten : Markdown.ToHtml(rewritten, MarkdownPipeline);

            return $"<!DOCTYPE html><html><head><meta charset='utf-8'>"
                + $"<meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'none'; img-src https://{MediaHost}; style-src 'unsafe-inline'; base-uri 'none'; form-action 'none'\">"
                + "<style>html,body{background-color:#fff!important;}body{font-family:'Segoe UI',sans-serif;padding:20px;line-height:1.45;color:#1a1a1a;}"
                + "pre{background:#f4f4f4;padding:10px;overflow:auto;} code{font-family:Consolas,monospace;}"
                + "table{border-collapse:collapse;} th,td{border:1px solid #ddd;padding:6px 8px;} img{max-width:100%;}</style></head>"
                + $"<body>{html}</body></html>";
        }

        private static (byte[] Bytes, string ContentType) ReadVerifiedImage(string address, string mediaFolder)
        {
            if (!Uri.TryCreate(address, UriKind.Absolute, out Uri uri) || uri.Scheme != Uri.UriSchemeHttps
                || uri.Host != MediaHost || !uri.IsDefaultPort || uri.UserInfo.Length != 0 || uri.Query.Length != 0)
                return default;

            Match match = CachedImage.Match(uri.AbsolutePath);
            if (!match.Success)
                return default;

            string path = Path.Combine(mediaFolder, uri.AbsolutePath.Substring(1));
            try
            {
                using FileStream file = File.OpenRead(path);
                long length = file.Length;
                if (length <= 0 || length > DisplayMagician.Messaging.MessageSyncService.MaximumImageBytes)
                {
                    logger.Warn($"MessageContentRenderer/ReadVerifiedImage: Cached image {path} exceeds the renderer size limit or is empty.");
                    return default;
                }

                byte[] bytes = new byte[(int)length];
                file.ReadExactly(bytes);
                if (!SHA256.HashData(bytes).AsSpan().SequenceEqual(Convert.FromHexString(match.Groups["hash"].Value)))
                {
                    logger.Warn($"MessageContentRenderer/ReadVerifiedImage: Cached image {path} failed hash verification.");
                    return default;
                }
                string extension = match.Groups["extension"].Value;
                return (bytes, extension == "jpg" ? "image/jpeg" : $"image/{extension}");
            }
            catch (FileNotFoundException) { /* A missing image is deferred to client sync. */ }
            catch (DirectoryNotFoundException) { /* The cache may not exist before the first sync. */ }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                logger.Warn(ex, $"MessageContentRenderer/ReadVerifiedImage: Could not read cached image {path}.");
            }
            return default;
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
