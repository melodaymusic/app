using MelodayMusic.Core.Cast;

namespace MelodayMusic.Core.Tests;

public class CastMessageTests
{
    [Fact]
    public void A_message_reads_back_as_it_was_written() =>
        Assert.Equal(("urn:test", "{\"type\":\"PING\"}"), CastMessage.Decode(CastMessage.Encode("a", "b", "urn:test", "{\"type\":\"PING\"}")));

    [Theory]
    [InlineData(new byte[] { 0x22, 0x05, 0x61 })]
    [InlineData(new byte[] { 0x22, 0xFF, 0xFF, 0xFF, 0xFF, 0x07, 0x61 })]
    [InlineData(new byte[] { 0x0A, 0xF5, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x01 })]
    public async Task A_length_past_the_end_stops_reading(byte[] body) =>
        Assert.Equal((null, null), await Task.Run(() => CastMessage.Decode(body)).WaitAsync(TimeSpan.FromSeconds(5)));
}
