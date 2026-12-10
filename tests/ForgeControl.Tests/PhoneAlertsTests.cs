using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

public class PhoneAlertsTests
{
    static AppSettings With(bool on, string server = "https://ntfy.sh", string? topic = "forgecontrol-abc", string role = "hub") => new()
    {
        Role = role,
        Notifications = new NotificationSettings { Phone = on, PhoneServer = server, PhoneTopic = topic },
    };

    [Fact]
    public void New_topics_are_long_random_and_valid_for_ntfy()
    {
        var a = PhoneAlerts.NewTopic();
        Assert.NotEqual(a, PhoneAlerts.NewTopic());
        Assert.Matches("^forgecontrol-[a-z0-9]{24}$", a);
        Assert.True(a.Length <= 64);
    }

    [Theory]
    [InlineData("https://ntfy.sh", "https://ntfy.sh/")]
    [InlineData("ntfy.example.com/", "https://ntfy.example.com/")]
    [InlineData("", "https://ntfy.sh/")]
    [InlineData("http://10.0.0.5:8080", "http://10.0.0.5:8080/")]
    public void Server_addresses_are_tidied(string typed, string expected) =>
        Assert.Equal(expected, PhoneAlerts.ServerUri(With(true, typed))!.AbsoluteUri);

    [Fact]
    public void Only_a_server_or_single_PC_with_a_topic_sends()
    {
        Assert.True(PhoneAlerts.Active(With(true)));
        Assert.True(PhoneAlerts.Active(With(true, role: "standalone")));
        Assert.False(PhoneAlerts.Active(With(false)));
        Assert.False(PhoneAlerts.Active(With(true, topic: null)));
    }

    [Fact]
    public void Android_link_names_the_server_and_topic()
    {
        Assert.Equal("ntfy://ntfy.sh/forgecontrol-abc?display=ForgeControl", PhoneAlerts.SubscribeLink(With(true)));
        Assert.Equal("ntfy://10.0.0.5:8080/forgecontrol-abc?display=ForgeControl&secure=false",
            PhoneAlerts.SubscribeLink(With(true, "http://10.0.0.5:8080")));
        Assert.Null(PhoneAlerts.SubscribeLink(With(false)));
    }

    [Fact]
    public void Headers_stay_plain_when_ascii_and_are_encoded_otherwise()
    {
        Assert.Equal("Cube finished", PhoneAlerts.Header("Cube finished"));
        var encoded = PhoneAlerts.Header("Nutcracker · Plate 2 finished");
        Assert.StartsWith("=?UTF-8?B?", encoded);
        Assert.Equal("Nutcracker · Plate 2 finished",
            System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(encoded[10..^2])));
        Assert.Equal("Two lines", PhoneAlerts.Header("Two\nlines").Replace("  ", " "));
    }
}
