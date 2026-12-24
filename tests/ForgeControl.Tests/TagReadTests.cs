using System.Text.Json.Nodes;
using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

public class TagReadTests
{
    const string Found = "[multiACE] rc522: openspool tag: PLA  (sku -, UID 04A1B2C3D4E5F6)";

    static JsonObject Ace(string uid, int rfid = 2) => (JsonObject)JsonNode.Parse(
        $$"""{"aces":[{"idx":0,"slots":[{"index":1,"rfid":2,"uid":"04FFFFFFFFFFFF"},{"index":2,"rfid":{{rfid}},"uid":"{{uid}}"}]}]}""")!;

    static TagRead Heard(params string[] lines) { var t = new TagRead(); foreach (var l in lines) t.Line(l); return t; }

    [Fact]
    public void Tag_named_and_on_the_slot_counts_as_read() => Assert.True(Heard(Found).IsOn(Ace("04a1b2c3d4e5f6"), 0, 2));

    [Fact]
    public void Factory_tag_counts_too() =>
        Assert.True(Heard("[multiACE] rc522: anycubic tag: PETG  (sku AHPEBW-102, UID 04A1B2C3D4E5F6)").IsOn(Ace("04A1B2C3D4E5F6"), 0, 2));

    [Fact]
    public void Nothing_heard_is_a_failed_read_even_with_an_old_tag_on_the_slot() =>
        Assert.False(Heard("[multiACE] rc522: ... 100 mm, no answer yet",
            "[multiACE] rc522: card 04A1B2C3D4E5F6 left the field with the neighbour lane - it was the neighbour's tag").IsOn(Ace("04A1B2C3D4E5F6"), 0, 2));

    [Fact]
    public void Another_slots_tag_is_not_this_slots()
    {
        Assert.False(Heard(Found).IsOn(Ace("04000000000000"), 0, 2));
        Assert.False(Heard(Found).IsOn(Ace("04A1B2C3D4E5F6"), 0, 1));
        Assert.False(Heard(Found).IsOn(Ace("04A1B2C3D4E5F6"), 1, 2));
        Assert.False(Heard(Found).IsOn(Ace("04A1B2C3D4E5F6", rfid: 0), 0, 2));
        Assert.False(Heard(Found).IsOn(null, 0, 2));
    }
}
