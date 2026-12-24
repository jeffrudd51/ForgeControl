using System.IO;
using System.Net.Http;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text.Json;

namespace ForgeControl.Services;

/// <summary>
/// What went wrong, in words for the person using it. ForgeControl's own messages stay as written; Windows' and .NET's
/// ("No connection could be made because the target machine actively refused it. (10.0.0.5:7125)") are put plainly.
/// </summary>
public static class PlainError
{
    public static string Text(Exception e)
    {
        while (e is AggregateException or System.Reflection.TargetInvocationException && e.InnerException != null) e = e.InnerException!;
        switch (e)
        {
            case HttpRequestException { StatusCode: { } code }:
                return $"It answered with an error ({(int)code}). Try again in a moment.";
            case HttpRequestException or SocketException or WebSocketException:
                return "No connection. Check the address, and that it's switched on and on your network.";
            case OperationCanceledException:
                return "No answer in time. Check that it's switched on and connected, then try again.";
            case TimeoutException when e.Message == new TimeoutException().Message:
                return "No answer in time. Check that it's switched on and connected, then try again.";
            case FileNotFoundException { FileName: { Length: > 0 } f }:
                return $"{Path.GetFileName(f)} isn't there any more.";
            case DirectoryNotFoundException:
                return "The folder isn't there any more.";
            case UnauthorizedAccessException:
                return "Windows doesn't allow it there. Check that the file isn't read-only and that you may write in that folder.";
            case IOException when (e.HResult & 0xFFFF) is 32 or 33:
                return "Another program has the file open. Close it there and try again.";
            case IOException when (e.HResult & 0xFFFF) is 39 or 112:
                return "The drive is full.";
            case JsonException:
                return "It can't be read: it's damaged, or not what ForgeControl expected.";
            case NullReferenceException or IndexOutOfRangeException or ArgumentOutOfRangeException or InvalidCastException
                or KeyNotFoundException or FormatException when e is not FormatException || e.Message.StartsWith("The input string", StringComparison.Ordinal):
                Log.Warn("Something unexpected went wrong", e);   // the details, for a bug report
                return "Something unexpected went wrong in ForgeControl. The details are in its log (Settings → Diagnostics).";
            default:
                return e.Message;
        }
    }
}
