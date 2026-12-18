using System;
using System.Buffers.Text;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using DisplayMagician.Contracts;
using NLog;
using StoredMessage = DisplayMagician.Messaging.LocalMessage;

namespace DisplayMagician.UserAgent.Messaging;

internal sealed class UserMessageStore
{
    private static readonly Logger Logger = LogManager.GetCurrentClassLogger();
    private static readonly Regex MediaFileName = new(@"\A(?<hash>[a-fA-F0-9]{64})\.(?<extension>png|jpg|gif|webp)\z", RegexOptions.CultureInvariant);
    private readonly string _messagesDirectory;
    private readonly DisplayMagician.Messaging.MessageSyncService _messageSyncService;

    public UserMessageStore(string userDataPath, DisplayMagician.Messaging.MessageSyncService messageSyncService)
    {
        _messagesDirectory = Path.Combine(userDataPath ?? throw new ArgumentNullException(nameof(userDataPath)), "Messages");
        _messageSyncService = messageSyncService ?? throw new ArgumentNullException(nameof(messageSyncService));
    }

    public MessageListResult GetMessages()
    {
        MessageView[] messages = _messageSyncService.GetMessages()
            .OrderByDescending(message => message.ReceivedUtc)
            .ThenByDescending(message => message.PublishedUtc ?? DateTime.MinValue)
            .Select(CreateView)
            .ToArray();
        return new MessageListResult
        {
            Messages = messages,
            UnreadCount = messages.Count(message => !message.IsRead)
        };
    }

    public bool SetReadState(IEnumerable<string>? messageIds, bool isRead)
    {
        HashSet<string> ids = new((messageIds ?? Array.Empty<string>()).Where(id => !string.IsNullOrWhiteSpace(id)), StringComparer.OrdinalIgnoreCase);
        if (ids.Count == 0)
        {
            return false;
        }

        return _messageSyncService.SetReadState(ids, isRead);
    }

    public ControlResponse ReadMediaChunk(MessageMediaRequest request)
    {
        Match match = MediaFileName.Match(request.FileName ?? string.Empty);
        if (!match.Success || request.Offset < 0 || request.Offset % ControlProtocol.MessageMediaChunkLength != 0)
            return new ControlResponse { ErrorCode = ControlErrorCode.InvalidRequest, Message = "The message image request is invalid." };

        string path = Path.Combine(_messagesDirectory, "media", request.FileName!.ToLowerInvariant());
        try
        {
            using var image = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (image.Length <= 0 || image.Length > ControlProtocol.MaximumMessageMediaLength || request.Offset >= image.Length ||
                !CryptographicOperations.FixedTimeEquals(SHA256.HashData(image), Convert.FromHexString(match.Groups["hash"].Value)))
            {
                return new ControlResponse { ErrorCode = ControlErrorCode.ValidationFailed, Message = "The cached message image could not be verified." };
            }

            image.Position = request.Offset;
            byte[] chunk = new byte[Math.Min(ControlProtocol.MessageMediaChunkLength, (int)image.Length - request.Offset)];
            image.ReadExactly(chunk);
            string extension = match.Groups["extension"].Value;
            return new ControlResponse
            {
                IsSuccessful = true,
                MessageMedia = new MessageMediaChunk
                {
                    Base64UrlData = Base64Url.EncodeToString(chunk),
                    ContentType = extension == "jpg" ? "image/jpeg" : "image/" + extension,
                    TotalLength = (int)image.Length
                }
            };
        }
        catch (FileNotFoundException) { /* Media can arrive on a later sync. */ }
        catch (DirectoryNotFoundException) { /* The cache may not exist yet. */ }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
        {
            Logger.Warn(ex, "UserMessageStore/ReadMediaChunk: Could not verify or read message media {0}.", request.FileName);
            return new ControlResponse { ErrorCode = ControlErrorCode.ExecutionFailed, Message = "The cached message image could not be read." };
        }
        return new ControlResponse { ErrorCode = ControlErrorCode.ResourceNotFound, Message = "The message image is not cached." };
    }

    private MessageView CreateView(StoredMessage message)
    {
        return new MessageView
        {
            Id = message.Id,
            Title = message.Title,
            Content = ReadContent(message),
            Format = message.Format,
            PublishedUtc = message.PublishedUtc,
            ReceivedUtc = message.ReceivedUtc,
            IsRead = message.IsRead,
            ShowOnStartup = message.ShowOnStartup,
            IsFaulty = message.IsFaulty,
            Kind = message.Kind,
            ReleaseVersion = message.ReleaseVersion,
            ReleaseChannel = message.ReleaseChannel,
            UpdateAction = message.UpdateAction
        };
    }

    private string ReadContent(StoredMessage message)
    {
        if (string.IsNullOrWhiteSpace(message.MarkdownFileName) || !string.Equals(Path.GetFileName(message.MarkdownFileName), message.MarkdownFileName, StringComparison.Ordinal))
        {
            return string.Empty;
        }

        string contentPath = Path.Combine(_messagesDirectory, message.MarkdownFileName);
        try
        {
            return File.Exists(contentPath) ? File.ReadAllText(contentPath) : string.Empty;
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
        {
            Logger.Warn(ex, "UserMessageStore/ReadContent: Could not read message content (messageId={0}, path={1}).", message.Id, contentPath);
            return string.Empty;
        }
    }

}
