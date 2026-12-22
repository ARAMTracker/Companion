namespace AramTrackerCompanion.Tests;

public class LinkProtocolTests
{
    [Theory]
    [InlineData("aramtracker://pair?code=K7PX2MQ9", "K7PX2MQ9")]
    [InlineData("ARAMTRACKER://PAIR/?code=k7px2mq9", "K7PX2MQ9")]
    [InlineData("aramtracker://pair?other=1&code=ABCD1234", "ABCD1234")]
    public void Reads_the_code_from_a_pairing_link(string link, string expected)
    {
        Assert.Equal(expected, LinkProtocol.ReadPairingCode(link));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("--minimized")]
    [InlineData("show")]
    [InlineData("https://aramtracker.com/pair?code=K7PX2MQ9")]
    [InlineData("aramtracker://unpair?code=K7PX2MQ9")]
    [InlineData("aramtracker://pair")]
    [InlineData("aramtracker://pair?code=")]
    [InlineData("aramtracker://pair?code=abc")]
    [InlineData("aramtracker://pair?code=K7PX-2MQ9")]
    [InlineData("aramtracker://pair?code=AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    [InlineData("aramtracker://pair?code=K7PX2MQ9%22%20--flag")]
    public void Ignores_anything_that_is_not_a_pairing_link(string? link)
    {
        Assert.Null(LinkProtocol.ReadPairingCode(link));
    }

    [Fact]
    public async Task A_second_launch_hands_its_link_to_the_running_companion()
    {
        var pipeName = $"ARAMTrackerCompanion.Test.{Guid.NewGuid():N}";
        using var channel = new InstanceChannel(pipeName);
        var received = new TaskCompletionSource<string>();
        channel.Listen(message => received.TrySetResult(message));

        var sent = false;
        for (var attempt = 0; attempt < 20 && !sent; attempt++)
        {
            sent = InstanceChannel.TrySend("aramtracker://pair?code=K7PX2MQ9", pipeName);
        }

        Assert.True(sent);
        Assert.Equal("aramtracker://pair?code=K7PX2MQ9", await received.Task.WaitAsync(TimeSpan.FromSeconds(5)));
    }
}
