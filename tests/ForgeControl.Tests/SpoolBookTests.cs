using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>The spool list: which slots hold a tracked tag, where a spool is, and when it's running low.</summary>
public class SpoolBookTests
{
    [Fact]
    public void Only_loaded_slots_with_a_tag_code_count()
    {
        var aces = JsonNode.Parse("""
            [{ "gate_status": [1, 1, 0, 1],
               "slots": [ { "sku": "AHPLMP-107", "uid": "537EEDE4020001" }, { "sku": "" }, { "sku": "53AAA" }, { "sku": "53BBB" } ] }]
            """)!.AsArray();
        var codes = SpoolBook.SlotCodes(aces);
        Assert.Equal(2, codes.Count);
        Assert.Equal("537EEDE4020001", codes[(0, 0)]);   // the chip's ID, not the factory product code
        Assert.Equal("53BBB", codes[(0, 3)]);   // slot 3 has a tag but no spool in it
    }

    [Fact]
    public void An_entry_with_only_the_product_code_is_known_by_its_slots_chip()
    {
        // MultiACE made the entry from the tag itself: "AHPEBK-102" alone. The slot reads the chip's own ID.
        var aces = JsonNode.Parse("""
            [{ "gate_status": [1, 1, 0, 1],
               "slots": [ { "sku": "" }, { "sku": "" }, { "sku": "" }, { "sku": "AHPEBK-102", "uid": "531352F8420001" } ] }]
            """)!.AsArray();
        var codes = SpoolBook.SlotCodes(aces);
        Assert.Equal("531352F8420001", SpoolBook.SlotChip("0_3", codes));
        Assert.Null(SpoolBook.SlotChip("0_2", codes));   // empty
        Assert.Null(SpoolBook.SlotChip("h1", codes));    // fed by hand: no chip reader
    }

    [Theory]
    [InlineData("537EEDE4020001", true)]
    [InlineData("AHPEBK-102", false)]   // a factory product code: the same on every spool
    [InlineData("", false)]
    public void Only_a_chip_uid_is_a_spool_of_its_own(string code, bool own) => Assert.Equal(own, SpoolBook.OwnCode(code));

    [Theory]
    [InlineData("0_1", 1, "Slot 2")]
    [InlineData("1_3", 2, "ACE 2 · slot 4")]
    [InlineData("h2", 1, "T2, by hand")]
    public void Where_a_spool_sits(string key, int units, string expected) => Assert.Equal(expected, SpoolBook.WhereIn(key, units));

    [Theory]
    [InlineData(612, 1000, false)]
    [InlineData(90, 1000, true)]     // under 100 g
    [InlineData(120, 1000, true)]    // under 15 %
    [InlineData(120, 250, false)]
    public void Running_low(double grams, int size, bool low) =>
        Assert.Equal(low, new SpoolRecord { Grams = grams, SizeG = size }.Low);

    // Home U1, 3 Dec: T1 ran out, fed by slot 2, whose sensor had gone empty 12 minutes before.
    const string RanOutState = """
        { "spools": { "474": { "sku": "047C1871CE2A81", "weight_g": 299 } },
          "spool_binding": { "0_1": "474" },
          "head_source": { "1": { "ace_index": 0, "slot": 1 } },
          "aces": [ { "gate_status": [1, GATE, 1, 1] } ] }
        """;

    [Fact]
    public void A_runout_with_an_empty_slot_means_the_spool_is_used_up()
    {
        var ace = JsonNode.Parse(RanOutState.Replace("GATE", "0"))!.AsObject();
        Assert.Equal(("474", "047C1871CE2A81"), SpoolBook.EmptiedSpool(ace, 1));
    }

    [Fact]
    public void A_runout_with_filament_still_in_the_slot_is_not_used_up()
    {
        var ace = JsonNode.Parse(RanOutState.Replace("GATE", "1"))!.AsObject();
        Assert.Null(SpoolBook.EmptiedSpool(ace, 1));   // broken or tangled: the spool still has filament
        Assert.Null(SpoolBook.EmptiedSpool(JsonNode.Parse(RanOutState.Replace("GATE", "0"))!.AsObject(), 0));   // T0 isn't fed by a bound slot
    }

    [Fact]
    public void A_spool_list_is_written_so_a_hard_stop_cannot_leave_it_half_written()
    {
        var dir = Directory.CreateTempSubdirectory("fc-spools-");
        try
        {
            var file = Path.Combine(dir.FullName, "spools-used-up.json");
            SpoolBook.WriteSafely(file, "[\"531352F8420001\"]");
            SpoolBook.WriteSafely(file, "[\"531352F8420001\",\"537EEDE4020001\"]");

            Assert.Equal(new[] { "531352F8420001", "537EEDE4020001" },
                         JsonSerializer.Deserialize<List<string>>(File.ReadAllText(file)));
            Assert.False(File.Exists(file + ".tmp"));   // the temp file is gone
        }
        finally { dir.Delete(true); }
    }

    [Theory]
    [InlineData(612, "612 g")]
    [InlineData(1000, "1 kg")]
    [InlineData(2350, "2.35 kg")]
    public void Grams_read_well(double g, string text) => Assert.Equal(text, SpoolBook.Grams(g));
}
