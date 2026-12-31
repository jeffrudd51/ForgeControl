using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>A failed slice says what the slicer said, not a guess from its exit code.</summary>
public class SlicerReasonTests
{
    [Fact]
    public void The_last_error_line_is_given_without_its_code_location() =>
        Assert.Equal("found slicing or export error for partplate 2",
            ProjectConverter.SlicerReason(new[]
            {
                "Slic3r::CLI::run:2828, can not find system preset file: C:\\x.json",
                "Slic3r::CLI::run:5012, found slicing or export error for partplate 2",
                "Slic3r::PrintObject::~PrintObject: this=0000016E7071E270, m_shared_object 0000000000000000",
                "Slic3r::GUI::PartPlate::update_slice_result_valid_state: plate 2 , update slice result from 0 to 0",
            }));

    [Fact]
    public void Nothing_to_be_sliced_is_reported() =>
        Assert.Equal("Nothing to be sliced, Either the print is empty or no object is fully inside the plate",
            ProjectConverter.SlicerReason(new[] { "Slic3r::CLI::run:3104, Nothing to be sliced, Either the print is empty or no object is fully inside the plate" }));

    [Theory]
    [InlineData("plate 1: Nothing to be sliced, Either the print is empty or no object is fully inside the print volume before apply.", true)]
    [InlineData("plate 2: Found Object hair partly inside, can not be sliced", true)]
    [InlineData("plate 3: found slicing result conflict", true)]
    [InlineData("plate 1 sliced", false)]
    public void A_layout_that_does_not_fit_is_arranged(string line, bool arrange) =>
        Assert.Equal(arrange, ProjectConverter.NeedsArrange(new[] { line }));

    [Fact]
    public void A_prime_tower_conflict_moves_the_tower_instead() =>
        Assert.False(ProjectConverter.NeedsArrange(new[] { "conflicts found between WipeTower and object", "plate 1: found slicing result conflict" }));

    [Theory]
    [InlineData("wipe tower footprint [9.88554,214.886]-[72.1059,277.106] leaves printable [0.5,1]-[270.5,271]\nfound slicing or export error for partplate 2", 2)]
    [InlineData("conflicts found between WipeTower and object\nplate 3: found slicing result conflict", 3)]
    [InlineData("found slicing or export error for partplate 2", null)]
    public void A_prime_tower_on_the_model_or_off_the_bed_gets_another_place(string log, int? plate)
    {
        var work = System.IO.Directory.CreateTempSubdirectory("tower").FullName;
        try
        {
            System.IO.File.WriteAllText(System.IO.Path.Combine(work, "00000.log"), log);
            Assert.Equal(plate, ProjectConverter.TowerConflictPlate(work));
        }
        finally { System.IO.Directory.Delete(work, true); }
    }

    [Fact]
    public void A_log_without_errors_gives_nothing() =>
        Assert.Null(ProjectConverter.SlicerReason(new[] { "cli mode, Forca Slicer 0.1.0-alpha.10", "plate 1 sliced" }));
}
