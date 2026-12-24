using System.IO;
using System.Net.Http;
using System.Net.Sockets;
using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

public class PlainErrorTests
{
    [Fact]
    public void Windows_errors_are_put_plainly_and_our_own_stay()
    {
        var refused = new HttpRequestException("No connection could be made because the target machine actively refused it. (10.0.0.5:7125)", new SocketException(10061));
        Assert.StartsWith("No connection.", PlainError.Text(refused));
        Assert.DoesNotContain("10.0.0.5", PlainError.Text(new AggregateException(refused)));
        Assert.Contains("(404)", PlainError.Text(new HttpRequestException("x", null, System.Net.HttpStatusCode.NotFound)));
        Assert.StartsWith("No answer in time.", PlainError.Text(new TaskCanceledException()));
        Assert.Equal("a.gcode isn't there any more.", PlainError.Text(new FileNotFoundException("Could not find file", @"C:\x\a.gcode")));
        Assert.StartsWith("Another program has the file open.", PlainError.Text(new IOException("used by another process", unchecked((int)0x80070020))));
        Assert.StartsWith("Something unexpected", PlainError.Text(new NullReferenceException()));
        // ForgeControl's own words.
        Assert.Equal("T1 has no filament loaded.", PlainError.Text(new InvalidOperationException("T1 has no filament loaded.")));
        Assert.Equal("It's no longer in your Downloads folder.", PlainError.Text(new FileNotFoundException("It's no longer in your Downloads folder.")));
        Assert.Equal("The slicer took over 10 min.", PlainError.Text(new TimeoutException("The slicer took over 10 min.")));
        Assert.Equal("The slicer closed the connection.", PlainError.Text(new IOException("The slicer closed the connection.")));
    }
}
