using ForgeControl.Services;
using ForgeControl.ViewModels;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>Picking the newest MultiACE firmware image from its download page.</summary>
public class FirmwareImagesTests
{
    // Two buttons as the page has them (2026-12-15), newest first.
    const string Page = """
        <div class="wp-block-button">
        <a  data-e-Disable-Page-Transition="true" class="dlm-download-link dlm-download-button wp-block-button__link wp-element-button" title="" href="https://example.com/download/2803/?tmstv=1797338458" rel="nofollow" id="download-link-2803" data-redirect="false" >
        	Download &ldquo;U1_2.2.0-paxx-rolling-1721d0f_multiACE+ 2.01&rdquo;	<span class="dlm-button-meta">U1_2.2.0-paxx-rolling-1721d0f_multiACE2.01.zip		&ndash; <span
        			class="dlm-download-count-value"
        			data-count-format="times">Downloaded 2 times</span>
        		&ndash; 233.13 MB</span>
        </a>
        </div>
        <a class="elementor-button" href="https://example.com/shop/">Shop</a>
        <div class="wp-block-button">
        <a  data-e-Disable-Page-Transition="true" class="dlm-download-link dlm-download-button wp-block-button__link wp-element-button" title="" href="https://example.com/download/2792/?tmstv=1797338458&amp;x=1" rel="nofollow" id="download-link-2792" data-redirect="false" >
        	Download &ldquo;U1_2.1.2-paxx12-25_multiACE+ 2.00&rdquo;	<span class="dlm-button-meta">U1_2.1.2-paxx12-25_multiACE2.00.zip		&ndash; <span
        			class="dlm-download-count-value">Downloaded 9 times</span></span>
        </a>
        </div>
        """;

    [Fact]
    public void The_download_buttons_are_read_in_page_order()
    {
        var list = FirmwareImages.Parse(Page);
        Assert.Equal(2, list.Count);
        Assert.Equal("U1_2.2.0-paxx-rolling-1721d0f_multiACE+ 2.01", list[0].Name);
        Assert.Equal("U1_2.2.0-paxx-rolling-1721d0f_multiACE2.01.zip", list[0].File);
        Assert.Equal("https://example.com/download/2803/?tmstv=1797338458", list[0].Url);
        Assert.Equal("https://example.com/download/2792/?tmstv=1797338458&x=1", list[1].Url);   // &amp; decoded
        Assert.Equal("2.01", FirmwareImages.AceVersion(list[0]));
        Assert.Equal("2.00", FirmwareImages.AceVersion(list[1]));
        Assert.Empty(FirmwareImages.Parse("<html>no downloads</html>"));
    }

    [Fact]
    public void Versions_compare_as_numbers()
    {
        Assert.True(FirmwareImages.IsNewer("2.01", "1.97"));
        Assert.True(FirmwareImages.IsNewer("1.100", "1.99"));
        Assert.False(FirmwareImages.IsNewer("2.01", "2.01"));
        Assert.False(FirmwareImages.IsNewer("2.00", "v2.01"));
        Assert.True(FirmwareImages.IsNewer("2.01", null));     // installed version not known: offer it
        Assert.False(FirmwareImages.IsNewer(null, "1.97"));
    }

    [Fact]
    public void The_card_offers_the_newest_image_not_multiaces_older_answer()
    {
        var images = FirmwareImages.Parse(Page);
        // The printers still said "latest 2.00" on the day 2.01 came out: the page wins.
        var (latest, image) = PrinterViewModel.AceOffer("1.97", "2.00", true, images);
        Assert.Equal("2.01", latest);
        Assert.Equal("https://example.com/download/2803/?tmstv=1797338458", image!.Url);
        // Already on the newest image: nothing, even if MultiACE's GitHub has a release with no image yet.
        Assert.Equal((null, null), PrinterViewModel.AceOffer("2.01", "2.02", true, images));
        // The page can't be read: MultiACE's own answer, with no link (pasted by hand).
        Assert.Equal(("2.01", null), PrinterViewModel.AceOffer("1.97", "2.01", true, Array.Empty<FirmwareImages.Image>()));
        Assert.Equal((null, null), PrinterViewModel.AceOffer("1.97", "1.97", false, Array.Empty<FirmwareImages.Image>()));
    }
}
